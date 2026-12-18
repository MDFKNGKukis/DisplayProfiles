using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public partial class Shell
{
    Snapshot? compareA,compareB;
    string comparison="",session="",comparisonResult="";
    void ClearComparison()
    {
        compareA=compareB=null;
        comparison="";session="";
        automation?.Resume();
    }
    async void Scan(bool compare,string setting)
    {
        var monitor=target;
        if(monitor==null)return;
        bool start=compare && compareA==null;
        if(start)automation.Pause();
        await Work(Lang.Tr("Reading display settings…"),async token=>{
            var full=await Task.Run(()=>service.Capture(monitor,true,token),token);
            token.ThrowIfCancellationRequested();
            if(!full.Values.Any(v=>v.Value!=null) && (compare || !monitor.IsInternal && full.Vibrance?.Percent is not (>=0 and <=100)))
                throw new IOException(full.Error??Lang.Tr("The display is not responding."));
            snap=full;
            CheckActiveReading();
            string folder=Path.Combine(captures,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            if(start){session=folder;comparison=setting;comparisonResult="";}
            string dir=compare?session:folder;
            string part=!compare?"captura":start?"A":compareB==null?"B":Lang.Tr("Return");
            Diagnostics.Export(Path.Combine(dir,part),full);
            if(start) compareA=full;
            else if(compare && compareA!=null)
            {
                bool final=compareB!=null;
                var list=Diagnostics.Compare(compareA,compareB??full,final?full:null);
                Files.Save(Path.Combine(dir,"comparacion-"+part+".json"),new{Ajuste=comparison,Diferencias=list});
                comparisonResult=comparison+"   ·   "+(list.Count==0?Lang.Tr("No differences in the controls read."):string.Join("\n",list.Select(x=>
                    $"0x{x.Vcp}    {x.Initial} → {x.Changed}"+(final?$" → {x.Restored}":"")+"    "+x.Confidence)));
                if(final)ClearComparison();else compareB=full;
            }
            SetStatus(compare?Lang.Tr("Snapshot ")+part+Lang.Tr(" saved."):Lang.Tr("Diagnostics saved as JSON, CSV and Markdown."));
        });
        if(start && compareA==null && !closed)automation.Resume();
    }
    void OpenFolder(string directory)
    {
        Directory.CreateDirectory(directory);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(directory){UseShellExecute=true});
    }
    void Diagnose()
    {
        if(target==null){Add(Hint(Lang.Tr("Select a connected display to start diagnostics.")));return;}
        var export=Btn(Lang.Tr("Read and export"),()=>Scan(false,""),true,"\uE896");
        string identity=!target.Unique?Lang.Tr("Read only · ambiguous display identity"):target.IsInternal?Lang.Tr("Built-in display"):Lang.Tr("EDID identification");
        Add(Card(Stack(Text(target.Model+"   ·   "+target.Product,18,White,true,5),
            Hint(target.Mode+"   ·   "+target.Port+"   ·   "+identity),
            Actions(export,Btn(Lang.Tr("View snapshots"),()=>OpenFolder(captures)),Btn(Lang.Tr("View history"),()=>OpenFolder(history))))));
        if(snap!=null){
            Add(Subtitle("GPU · "+target.Gpu));
            if(snap.ColorInfo!="")Add(Hint(snap.ColorInfo));
            foreach(var (key,v) in snap.Colors)Add(Text(Lang.Format($"{ColorLevel.Name(key)}   ·   {v.Value}    ({v.Min} to {v.Max})"),13,Muted,false,5));
        }
        if(target.IsInternal)
        {
            bool writable=PanelReady && !PanelBlocked();
            string status=PanelStatus();
            if(snap?.Panel?.Levels is {Length:>0} levels)
                status+=levels.Length<=16?"   ·   "+string.Join(" · ",levels)+" %":Lang.Format($"   ·   {levels.Min()}% to {levels.Max()}%");
            Add(Card(Stack(Row(Text(Lang.Tr("Windows brightness"),15,White,true,4),
                Text(PanelValue(snap?.Panel?.Percent),15,writable?Green:Muted,true)),
                Text("WMI  ·  "+status,12,writable?Muted:Yellow))));
        }
        if(snap!=null && ShowVibrance)
        {
            bool writable=VibranceReady && !VibranceBlocked();
            Add(Card(Stack(Row(Text(VendorName+" "+ColorName,15,White,true,4),
                Text(VibranceValue(snap.Vibrance?.Percent),15,writable?Green:Muted,true)),
                Text((writable?VendorName+Lang.Tr(" · Control available. "):"")+VibranceStatus(),12,Muted))));
        }
        bool showComparison=!target.IsInternal || Ready || compareA!=null;
        if(showComparison)Add(Subtitle(Lang.Tr("Guided monitor menu comparison")));
        if(!Ready && compareA==null)
        {
            if(showComparison)Add(Hint(Lang.Tr("A DDC/CI reading is required to compare monitor settings.")));
        }
        else if(compareA==null)
        {
            var choice=Choose(new[]{Lang.Tr("Dark boost"),"Overdrive",Lang.Tr("Brightness"),Lang.Tr("Contrast"),Lang.Tr("Saturation"),Lang.Tr("Sharpness"),"Gamma",
                Lang.Tr("Red gain"),Lang.Tr("Green gain"),Lang.Tr("Blue gain"),Lang.Tr("Low blue light"),Lang.Tr("Dynamic contrast"),Lang.Tr("Other picture setting")},205);
            Add(Card(Stack(Hint(Lang.Tr("Choose a setting. The wizard takes three readings and pauses rules and shortcuts during the test.")),
                Actions(choice,Btn(Lang.Tr("Capture initial state"),()=>Scan(true,(string)choice.SelectedItem))))));
        }
        else
        {
            var change=compareB==null;
            Add(Card(Stack(Text(comparison,15,Accent,true,6),Hint(change?
                Lang.Tr("Change only that setting in your monitor menu. Close the menu and confirm."):
                Lang.Tr("Restore the initial value in your monitor menu and close the menu before confirming.")),
                Actions(Btn(change?Lang.Tr("Change made"):Lang.Tr("Value restored"),()=>Scan(true,comparison),true),
                    Btn(Lang.Tr("Cancel test"),()=>{ClearComparison();Draw();SetStatus(Lang.Tr("Comparison canceled. Check the monitor menu."),Yellow);})))));
        }
        if(comparisonResult!="")Add(Card(Text(comparisonResult,13)));
        if(report!=null)
        {
            Add(Subtitle(Lang.Tr("Last profile applied")));
            if(report.Panel is { } panel)
                Add(Text(Lang.Format($"Windows brightness   {PanelValue(panel.Before)} → {PanelValue(panel.Requested)}   ·   Final reading {PanelValue(panel.After)}   ·   {panel.Status}"),
                    13,panel.Ok?Green:Yellow,false,6));
            if(report.Vibrance is { } gpu)
                Add(Text(Lang.Format($"{ColorName}   {VibranceValue(gpu.Before)} → {VibranceValue(gpu.Requested)}   ·   Final reading {VibranceValue(gpu.After)}   ·   {gpu.Status}"),
                    13,gpu.Ok?Green:Yellow,false,6));
            foreach(var item in report.Results)Add(Text($"0x{item.Code:X2}   {item.Before} → {item.Requested}   ·   {item.Status}",13,item.Ok?Green:Yellow,false,6));
        }
        if(snap!=null && (!target.IsInternal || snap.Values.Count>0))
        {
            var visible=snap.Values.Where(f=>Catalog.ProfileControl(target,f.Code)).ToArray();
            Add(Subtitle(Lang.Format($"VCP readings  ·  {visible.Length}")));
            if(snap.Error!=null) Add(Hint(snap.Error));
            var grid=Stack();
            foreach(var f in visible)
            {
                var state=IsBlocked(f.Code)?Lang.Tr("Locked"):Catalog.State(snap,f);
                var values=f.Value==null?"—":$"{f.Value} / {f.Max}";
                var details=Text($"0x{f.Hex}    {Catalog.Label(snap.Monitor,f.Code)}    ·    {values}",13,White,true);
                var row=Row(details,Text(state,12,state==Lang.Tr("Control available")?Green:Muted));
                row.Margin=new(0,5,0,6);grid.Children.Add(row);
                if(f.Error!=null)grid.Children.Add(Text(f.Error,12,Yellow,false,5));
                if(f.Options.Length>0)grid.Children.Add(Text("Descriptor   "+string.Join("   ",f.Options),12,Muted,false,5));
            }
            Add(Card(grid));
            if(!string.IsNullOrWhiteSpace(snap.Capabilities))
                Add(Subtitle(Lang.Tr("DDC/CI capabilities")),Card(Text(snap.Capabilities,12,Muted)));
        }
        else if(snap!=null && target.IsInternal)
            Add(Hint(snap.Error??Lang.Tr("No additional DDC/CI controls detected.")));
        Add(Subtitle(Lang.Tr("Local log")),Btn(Lang.Tr("Open app data"),()=>OpenFolder(dataRoot)));
        string path=Path.Combine(dataRoot,"eventos.log");
        if(File.Exists(path)) Add(Card(Text(string.Join("\n",File.ReadLines(path).TakeLast(8)),12,Muted)));
    }
}
