using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public partial class Shell
{
    static Profile PreviousSettings(Snapshot before,Profile p)
    {
        if(p.Conflict(before) is string issue)throw new IOException(issue);
        var previous=new Profile{
            MonitorId=before.Monitor.Id,Name=Lang.Tr("Before preview"),
            Values=p.Values.Keys.ToDictionary(k=>k,k=>before.Find(k)!.Value!.Value),
            Colors=p.Colors.Keys.ToDictionary(k=>k,k=>before.Colors[k].Value),
            PanelBrightness=p.PanelBrightness.HasValue?before.Panel!.Percent:null,
            DigitalVibrance=p.DigitalVibrance.HasValue?before.Vibrance!.Percent:null
        };
        if(p.DigitalVibrance.HasValue && before.Vibrance is {Raw:int raw,Min:int min,Max:int max,Percent:int pc}
            && raw!=min+pc*((max-min)/100))
            throw new IOException(Lang.Tr("The current color cannot be restored precisely. Adjust the GPU percentage first."));
        previous.Validate();
        if(previous.Conflict(before)!=null)throw new IOException(Lang.Tr("Cannot restore the initial settings."));
        return previous;
    }

    bool KeepPreview(string name,CancellationToken token)
    {
        var dialog=new Window{Owner=this,Title=Lang.Tr("Profile preview"),WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=464,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,
            WindowStyle=WindowStyle.None,Background=Paint("Surface"),Foreground=Paint(White),
            Topmost=true};
        ApplyTypography(dialog);
        dialog.Resources.MergedDictionaries.Add(Resources);
        var countdown=Text("15 s",19,Accent,true);
        countdown.MinWidth=54;countdown.TextAlignment=TextAlignment.Right;
        var bar=new Border{Height=4,Background=Paint(Accent),CornerRadius=new(2),RenderTransform=new System.Windows.Media.ScaleTransform(1,1)};
        var track=new Border{Background=Paint("Track"),Child=bar,Margin=new(0,12,0,20),CornerRadius=new(2)};
        var revert=Btn(Lang.Tr("Revert"),()=>dialog.DialogResult=false);
        revert.IsCancel=true;
        revert.BorderBrush=Paint("Outline");revert.BorderThickness=new(1);
        var keep=Btn(Lang.Tr("Keep"),()=>dialog.DialogResult=true,true);
        keep.IsDefault=true;
        foreach(var b in new[]{revert,keep}){
            b.Height=44;b.FontSize=15;
            b.Margin=b==keep?new(6,0,0,0):new(0,0,6,0);
        }
        var buttons=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Children={revert,keep}};
        var note=Text(Lang.Tr("Previous settings will be restored unless you confirm."),13,Muted);
        note.VerticalAlignment=VerticalAlignment.Center;
        var content=Stack(Text(Lang.Tr("PREVIEW"),11,Accent,true,10),Text(Lang.Tr("Keep these changes?"),23,White,true,5),
            Text(name,15,White,false,20),Row(note,countdown),track,buttons);
        var frame=Card(content,25);
        frame.Margin=new(0);frame.CornerRadius=new(0);frame.BorderBrush=Paint("Outline");
        dialog.Content=frame;
        var clock=System.Diagnostics.Stopwatch.StartNew();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
        timer.Tick+=(_,_)=>{
            double left=15-clock.Elapsed.TotalSeconds;
            if(left<=0 || token.IsCancellationRequested){dialog.Close();return;}
            ((System.Windows.Media.ScaleTransform)bar.RenderTransform).ScaleX=left/15;
            countdown.Text=$"{Math.Ceiling(left)} s";
        };
        timer.Start();
        try{return dialog.ShowDialog()==true && clock.Elapsed.TotalSeconds<15 && !token.IsCancellationRequested;}
        finally{timer.Stop();}
    }

    async void Preview(Profile p)
    {
        if(busy || editing || suspended || compareA!=null || snap==null || !Usable(p))return;
        var d=snap.Monitor;
        p=p.ForDisplay(d);
        var oldActive=active;
        await Work(Lang.Tr("Preparing preview…"),async token=>{
            var before=await Task.Run(()=>service.Capture(d,false,token),token);
            var previous=PreviousSettings(before,p);
            if(p.Matches(before)){snap=before;CheckActiveReading();SetStatus(Lang.Tr("The display already matches the profile."));return;}
            var file=Path.Combine(history,"previa-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-antes.json");
            Files.Save(file,previous);
            bool keep=false;
            try{
                report=await Task.Run(()=>service.Apply(before,p,history,token,prefs.Smooth),token);
                var applied=await Task.Run(()=>service.Capture(d,false,token),token);
                token.ThrowIfCancellationRequested();
                if(!report.Success || !p.Matches(applied))throw new IOException(Lang.Tr("Preview incomplete. Check the history."));
                snap=applied;
                keep=KeepPreview(p.Name,token);
                if(keep){active=p;SetStatus(Lang.Tr("Profile kept · ")+p.Name);}
            }
            finally{
                if(!keep){
                    if(token.IsCancellationRequested || suspended)
                        Warn(Lang.Tr("Preview interrupted. Restore the backup from history · ")+Path.GetFileName(file));
                    else{
                        SetStatus(Lang.Tr("Restoring previous settings…"),Accent);
                        var current=await Task.Run(()=>service.Capture(d,false,token),token);
                        if(!previous.Matches(current)){
                            report=await Task.Run(()=>service.Apply(current,previous,history,token),token);
                            current=await Task.Run(()=>service.Capture(d,false,token),token);
                        }
                        if(!previous.Matches(current))throw new IOException(Lang.Tr("Incomplete restoration. Backup in history · ")+Path.GetFileName(file));
                        snap=current;
                        active=oldActive?.Matches(current)==true?oldActive:null;
                        SetStatus(Lang.Tr("Previous settings restored."));
                    }
                }
            }
        },true,90);
    }
}
