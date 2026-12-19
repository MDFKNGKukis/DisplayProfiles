using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public partial class Shell
{
    static readonly string[] Suggestions=[Lang.Tr("Desktop"),"Valorant","Counter-Strike 2","League of Legends",Lang.Tr("Single-player games"),Lang.Tr("Multimedia"),Lang.Tr("Competitive FPS")];
    void Profiles()
    {
        var capture=NewProfile();
        var filter=Field("",205,64);
        filter.ToolTip=Lang.Tr("Search by name");
        System.Windows.Automation.AutomationProperties.SetName(filter,Lang.Tr("Search profiles"));
        filter.Margin=new(0,0,12,0);
        var toolbar=Actions(capture,Btn(Lang.Tr("Import JSON"),()=>Import(false)),Btn(Lang.Tr("Restore backup"),()=>Import(true)));
        Add(toolbar);
        if(!capture.IsEnabled && target?.IsInternal==true)Add(Hint(PanelStatus()));
        var list=Stack();
        var label=Text(Lang.Tr("Search"),13,Muted,true);label.VerticalAlignment=VerticalAlignment.Center;
        label.Margin=new(0,0,8,0);
        var search=Line(label,filter);
        search.Margin=new(0,13,0,12);
        Add(search,list);
        void ShowResults(){
            list.Children.Clear();
            var result=prefs.Profiles.Where(p=>p.Name.Contains(filter.Text.Trim(),StringComparison.CurrentCultureIgnoreCase))
                .OrderByDescending(p=>p.MonitorId==target?.Id).ThenByDescending(p=>p.Favorite).ToList();
            list.Children.Add(result.Count==0?Hint(prefs.Profiles.Count==0?Lang.Tr("Create your first profile or import a JSON file."):Lang.Tr("No matches.")):ProfileTable(result));
        }
        filter.TextChanged+=(_,_)=>ShowResults();
        ShowResults();
        Add(Subtitle(Lang.Tr("Start with a suggested name")));
        Add(Actions(Suggestions.Select(name=>{
            var b=Btn(name,()=>Edit(null,name));b.IsEnabled=capture.IsEnabled;return b;
        }).ToArray()));
    }
    void Import(bool backup)
    {
        var dlg=new OpenFileDialog{Filter=backup?Lang.Tr("Profile backups|*-antes.json"):Lang.Tr("JSON profiles|*.json"),Title=backup?Lang.Tr("Restore an earlier profile"):Lang.Tr("Import profile")};
        if(backup)
        {
            if(!Directory.Exists(history)) {Warn(Lang.Tr("No backups have been saved yet."));return;}
            dlg.InitialDirectory=history;
        }
        if(dlg.ShowDialog(this)!=true)return;
        var p=Files.Load<Profile>(dlg.FileName);
        p.Validate();p.Id=Guid.NewGuid().ToString("N");p.Favorite=false;
        SaveProfile(p);
        SetStatus(Lang.Tr("Profile imported. Review the settings before applying."));
    }
    void Export(Profile p)
    {
        var dlg=new SaveFileDialog{FileName=string.Concat(p.Name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c))+".json",
            Filter=Lang.Tr("JSON profile|*.json"),Title=Lang.Tr("Export profile")};
        if(dlg.ShowDialog(this)==true){Files.Save(dlg.FileName,p);SetStatus(Lang.Tr("Profile exported."));}
    }
    void SaveProfile(Profile p)
    {
        PersistProfile(p);
        Navigate(1);UpdateTray();
    }
    void PersistProfile(Profile p)
    {
        p.Validate();
        var i=prefs.Profiles.FindIndex(x=>x.Id==p.Id);
        var old=i<0?null:prefs.Profiles[i];
        if(i<0) prefs.Profiles.Add(p); else prefs.Profiles[i]=p;
        try {Save();}
        catch {if(old==null)prefs.Profiles.Remove(p);else prefs.Profiles[i]=old;throw;}
        // Editing a saved game preset does not replace the settings applied for this session.
        if(active?.Id==p.Id && !ReferenceEquals(active,lastAutomatic)) active=p.Matches(snap)?p:null;
    }
    void Remove(Profile p)
    {
        if(MessageBox.Show(this,Lang.Format($"Delete “{p.Name}” and its rules and shortcuts?"),Lang.Tr("Delete profile"),MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        prefs.Profiles.Remove(p);
        if(prefs.DefaultId==p.Id)
        {
            prefs.DefaultId="";
            prefs.Keys.RemoveAll(k=>k.Action=="default");
            foreach(var rule in prefs.Rules)rule.RestoreDefault=false;
        }
        prefs.Rules.RemoveAll(r=>r.ProfileId==p.Id);
        prefs.Keys.RemoveAll(k=>k.Action=="profile"&&k.ProfileId==p.Id);
        if(active?.Id==p.Id) active=null;
        Save();automation.SetHotkeys(prefs.Keys);automation.SetRules(prefs.Auto,prefs.Rules);
        Navigate(1);
    }
    int editorOrigin;
    void GoBackFromEditor(object sender,RoutedEventArgs e)
    {
        // Navigate finishes the temporary preview before drawing the previous tab.
        if(editing && !busy)Navigate(editorOrigin);
    }

    async void Edit(Profile? source,string? suggestion=null)
    {
        if(editing || finishingLive || busy || closed)return;
        int origin=page;
        if(source==null)
        {
            await Detect();
            if(closed || page!=origin || editing || finishingLive || busy)return;
            if(!CanCaptureProfile) {Warn(target?.IsInternal==true?PanelStatus():Lang.Tr("A reading from an identifiable display is required."));return;}
        }
        editorOrigin=origin;
        var backLabel=Lang.Format($"Return to {titles[origin]}");
        EditorBack.ToolTip=backLabel;
        System.Windows.Automation.AutomationProperties.SetName(EditorBack,backLabel);
        editing=true;
        page=1;
        StopScroll();
        RefreshNav();
        var jumpTitle=Text(Lang.Tr("IN THIS PROFILE"),11,Accent,true);
        jumpTitle.Margin=new(15,5,0,5);
        EditorLinks.Children.Add(jumpTitle);
        EditorLink("General");
        automation.Pause();
        Heading.Text=source==null?Lang.Tr("New profile"):Lang.Tr("Edit profile");
        Body.Children.Clear();Scroll.ScrollToTop();
        if(source!=null && source.MonitorId==snap?.Monitor.Id)source=source.ForDisplay(snap.Monitor);
        var name=Field(source?.Name??suggestion??Lang.Tr("My profile"),290);
        var favorite=Check(Lang.Tr("Favorite"),source?.Favorite??false);
        var selected=new Dictionary<byte,uint>(source?.Values??[]);
        var colors=new Dictionary<int,int>(source?.Colors??[]);
        int? vibrance=source?.DigitalVibrance;
        bool compatible=source==null || source.MonitorId==snap?.Monitor.Id;
        bool canSetVibrance=compatible && VibranceReady && !VibranceBlocked();
        bool canSetPanel=compatible && PanelReady && !PanelBlocked();
        int? panel=source==null && canSetPanel?snap!.Panel!.Percent:source?.PanelBrightness;
        async void Commit(bool apply)
        {
            if(colors.Count==0 && selected.Count==0 && !vibrance.HasValue && !panel.HasValue){Warn(Lang.Tr("Select at least one setting."));return;}
            if(panel.HasValue && selected.ContainsKey(0x10)){Warn(Lang.Tr("Choose one brightness control. Clear either Windows or DDC/CI brightness."));return;}
            var next=new Profile{Name=name.Text.Trim(),Favorite=favorite.IsChecked==true,MonitorId=source?.MonitorId??snap!.Monitor.Id,
                Colors=new(colors),Values=new(selected),DigitalVibrance=vibrance,PanelBrightness=panel};
            if(source!=null)next.Id=source.Id;
            // Keep saved settings if a driver is temporarily unavailable.
            var check=new Profile{MonitorId=next.MonitorId,Values=next.Values,
                DigitalVibrance=canSetVibrance || vibrance!=source?.DigitalVibrance?vibrance:null,
                PanelBrightness=canSetPanel || panel!=source?.PanelBrightness?panel:null};
            if(compatible && (check.Values.Count>0 || check.DigitalVibrance.HasValue || check.PanelBrightness.HasValue)
                && check.Conflict(snap) is string reason)
            {Warn(reason);return;}
            if(apply && !Usable(next)){Warn(next.Conflict(snap)??Lang.Tr("Control locked."));return;}
            try{PersistProfile(next);}
            catch(Exception ex){Warn(ex.Message);return;}
            bool ok=await FinishLive(apply?next:null);
            Navigate(1);
            if(ok && apply)Apply(next);
            else if(ok)SetStatus(Lang.Tr("Profile saved. The previous display settings are preserved."));
        }
        var toggle=Check(Lang.Tr("Live preview"),compatible && snap?.Monitor.Unique==true);
        toggle.IsEnabled=toggle.IsChecked==true;
        if(toggle.IsEnabled)StartLive();
        toggle.Unchecked+=async (_,_)=>await FinishLive();
        toggle.Checked+=(_,_)=>StartLive();
        var applyButton=Btn(Lang.Tr("Save and apply"),()=>Commit(true),true);
        applyButton.IsEnabled=compatible;
        EditorBar.Child=Row(toggle,Actions(Btn(Lang.Tr("Cancel"),()=>Navigate(1)),Btn(Lang.Tr("Save"),()=>Commit(false)),applyButton));
        EditorBar.Visibility=Visibility.Visible;
        Add(Card(Stack(Text(Lang.Tr("Profile name"),13,Muted,true,7),Actions(name,favorite),
            Text(Lang.Tr("Move the sliders to try changes. Save and Cancel restore the display. Save and apply activates the entire profile."),12,Muted))));
        if(source!=null)
        {
            var saved=ByProfileId(source.Id)??source;
            var duplicate=Btn(Lang.Tr("Duplicate"),()=>SaveProfile(source.Copy()));
            var export=Btn(Lang.Tr("Export JSON"),()=>Export(source));
            duplicate.IsEnabled=export.IsEnabled=source.HasSettings();
            Add(Actions(duplicate,export,Btn(Lang.Tr("Delete"),()=>Remove(saved))));
            if(!source.HasSettings())Add(Hint(Lang.Tr("This profile only used retired options. Select at least one setting before saving.")));
        }
        if((compatible && (snap?.Monitor.IsInternal==true || ShowVibrance)) || panel.HasValue || vibrance.HasValue)
            Add(EditorSection(Lang.Tr("Brightness & color"),Lang.Tr("Brightness & color")));
        if((compatible && snap?.Monitor.IsInternal==true) || panel.HasValue)
            Add(PercentProfileCard(Lang.Tr("Windows brightness"),Lang.Tr("Include Windows brightness"),
                canSetPanel,panel,snap?.Panel?.Percent,n=>panel=n,compatible?PanelStatus():Lang.Tr("This value belongs to another display."),snap?.Panel?.Levels));
        if((compatible && ShowVibrance) || vibrance.HasValue)
        {
            var label=compatible?ColorName:Lang.Tr("GPU saturation");
            Add(PercentProfileCard(label,Lang.Tr("Include ")+label,
                canSetVibrance,vibrance,snap?.Vibrance?.Percent,n=>vibrance=n,compatible?VibranceStatus():Lang.Tr("This value belongs to another display.")));
        }
        if(!compatible || snap==null)
        {
            Add(Subtitle(Lang.Tr("Profile for another display")),Hint(Lang.Tr("Connect the original monitor to edit its settings.")),Text(string.Join("   ",selected.Select(x=>$"0x{x.Key:X2} = {x.Value}"))));
            return;
        }
        var s=snap;
        ColorControls(s,colors);
        var toShow=s.Values.Where(f=>Catalog.ProfileControl(s.Monitor,f.Code) && f.Value.HasValue && Catalog.Accepts(s,f.Code,f.Value.Value) && !IsBlocked(f.Code))
            .OrderBy(f=>Catalog.Order(f.Code)).ToArray();
        var missing=selected.Where(x=>toShow.All(f=>f.Code!=x.Key)).ToArray();
        if(missing.Length>0)
        {
            Add(Subtitle(Lang.Tr("Unavailable saved settings")),Hint(Lang.Tr("Clear any settings you want to remove. This profile cannot be applied while unavailable settings are selected.")));
            foreach(var (code,value) in missing)
            {
                var use=Check(Catalog.Label(s.Monitor,code)+" · DDC/CI",true,enabled=>{
                    if(enabled)selected[code]=value;else selected.Remove(code);
                });
                string cause=IsBlocked(code)?Lang.Tr("Locked"):Lang.Tr("Unavailable");
                Add(Card(Row(use,Text($"{cause}   ·   {Catalog.Option(s.Monitor,code,value)}",13,Yellow)),13));
            }
        }
        if(toShow.Length>0 || !s.Monitor.IsInternal)Add(EditorSection(Lang.Tr("DDC/CI controls"),Lang.Tr("DDC/CI controls")));
        if(!Ready && !s.Monitor.IsInternal)Add(Hint(canSetVibrance?Lang.Tr("No DDC/CI reading. You can still save GPU color."):Lang.Tr("No DDC/CI reading.")));
        bool rgbLocked=Catalog.RgbLocked(s);
        ExternalRgb(editor:true);
        foreach(var f in toShow)
        {
            bool locked=rgbLocked && Catalog.Rgb(f.Code);
            if(locked && !selected.ContainsKey(f.Code))continue;
            bool enabled=source==null || selected.ContainsKey(f.Code);
            uint planned=selected.GetValueOrDefault(f.Code,f.Value!.Value);
            if(enabled) selected[f.Code]=planned;
            var use=Check(Catalog.Label(target!,f.Code),enabled);
            var editor=ValueEditor(f,planned,n=>{
                planned=n;
                if(use.IsChecked==true){
                    selected[f.Code]=n;
                    if(f.Options.Length==0)QueueLive(MonitorService.LiveEdit.Ddc(f.Code),(int)n);
                }

            });
            editor.IsEnabled=enabled && !locked;
            use.IsEnabled=!locked || enabled;
            void Toggle(object sender,RoutedEventArgs args){
                editor.IsEnabled=use.IsChecked==true;
                if(editor.IsEnabled)selected[f.Code]=planned;else selected.Remove(f.Code);
                if(f.Options.Length==0)QueueLive(MonitorService.LiveEdit.Ddc(f.Code),editor.IsEnabled?(int)planned:null);
                if(locked)use.IsEnabled=false;
            }
            use.Checked+=Toggle;use.Unchecked+=Toggle;
            use.VerticalAlignment=VerticalAlignment.Center;
            Add(Card(Row(use,editor),11));
        }

        
    }
    bool CanCaptureProfile=>target?.Unique==true && snap!=null && snap.Monitor.Id==target.Id &&
        (PanelReady && !PanelBlocked() || VibranceReady && !VibranceBlocked() ||
        snap.Colors.Count>0 || snap.Values.Any(f=>Catalog.ProfileControl(snap.Monitor,f.Code) && f.Value.HasValue && Catalog.Accepts(snap,f.Code,f.Value.Value) && !IsBlocked(f.Code)));
    bool ShowVibrance=>snap?.Monitor.Gpu is "NVIDIA" or "AMD" || snap?.Vibrance?.Percent is >=0 and <=100;
    string ColorName=>snap?.Monitor.Gpu switch {
        "NVIDIA"=>Lang.Tr("NVIDIA saturation"),
        "AMD"=>Lang.Tr("AMD Saturation"),
        _=>Lang.Tr("GPU saturation")
    };
    string PanelStatus()
    {
        if(target?.Unique!=true)return Lang.Tr("Windows cannot uniquely identify the built-in display. Read only.");
        if(PanelBlocked())return Lang.Tr("Brightness locked after a verification error. Check Diagnostics.");
        if(snap?.Panel is not { } state)return Lang.Tr("No Windows brightness reading. Refresh the display or check Diagnostics.");
        if(!string.IsNullOrWhiteSpace(state.Error))return state.Error;
        if(!PanelReady)return Lang.Tr("The built-in display driver allows read-only access to brightness.");
        return Lang.Format($"Windows supports {state.Levels.Length} brightness levels on this display.");
    }
    string VibranceStatus()
    {
        if(snap?.Vibrance is not { } state)return ColorName+Lang.Tr(" is unavailable for this display.");
        if(!snap.Monitor.Unique)return Lang.Tr("Read only due to ambiguous display identity.");
        if(VibranceBlocked())return Lang.Tr("Locked after a verification error. Check Diagnostics.");
        if(!string.IsNullOrWhiteSpace(state.Error))return state.Error;
        if(!VibranceReady)return Lang.Tr("Read only.");
        return snap.Monitor.Gpu=="NVIDIA"?Lang.Tr("Digital Vibrance adjusts color intensity for this display.")
            :Lang.Tr("AMD saturation · 0 to 100% of the driver range.");
    }
    static string PercentValue(int? n)=>n is >=0 and <=100?$"{n} %":Lang.Tr("No reading");
    static string PanelValue(int? n)=>PercentValue(n);
    static string VibranceValue(int? n)=>PercentValue(n);
    Border PercentProfileCard(string label,string accessibleName,bool canSet,int? original,int? current,
        Action<int?> assign,string status,int[]? levels=null)
    {
        var include=Check(label,original.HasValue);
        System.Windows.Automation.AutomationProperties.SetName(include,accessibleName);
        include.IsEnabled=canSet || original.HasValue;
        FrameworkElement value;
        var help=Text(status,12,canSet || !original.HasValue?Muted:Yellow);
        FrameworkElement detail=help;
        if(canSet && current.HasValue)
        {
            bool nvidia=levels==null && snap?.Monitor.Gpu=="NVIDIA";
            bool outdated=original.HasValue && levels!=null && !levels.Contains(original.Value);
            int planned=outdated?current.Value:original??current.Value;
            string prompt=Lang.Format($"Initial · {current}%   ·   ")+(nvidia?status:levels==null
                ?Lang.Tr("Leave this unchecked to keep GPU color unchanged.")
                :Lang.Tr("The slider uses the levels supported by Windows."));
            help.Text=outdated?Lang.Format($"The saved level of {original}% is no longer available. Choose a new level or clear the setting."):prompt;
            void Select(int? n){assign(n);help.Text=prompt;QueueLive(levels==null?MonitorService.LiveEdit.Saturation:MonitorService.LiveEdit.Panel,n);}
            var (slider,input)=PercentSlider(label,planned,n=>{planned=n;if(include.IsChecked==true)Select(n);},levels);
            slider.IsEnabled=original.HasValue;
            include.Checked+=(_,_)=>{slider.IsEnabled=true;Select(planned);};
            include.Unchecked+=(_,_)=>{slider.IsEnabled=false;Select(null);};
            if(nvidia)
            {
                // NVAPI is writable only on a reversible scale with a verified midpoint.
                var neutral=Btn(Lang.Tr("Neutral · 50%"),()=>input.Value=50);
                neutral.Padding=new(10,5,10,5);
                neutral.Margin=new(12,4,0,0);
                neutral.ToolTip=Lang.Tr("Reset NVIDIA saturation to 50%");
                System.Windows.Automation.AutomationProperties.SetName(neutral,(string)neutral.ToolTip);
                void SyncReset()
                {
                    bool selected=include.IsChecked==true;
                    neutral.IsEnabled=selected && input.Value!=50;
                    help.Text=selected?prompt:Lang.Format($"Initial · {current}%   ·   ")+Lang.Tr("Check the box to adjust Digital Vibrance.");
                }
                include.Checked+=(_,_)=>SyncReset();
                include.Unchecked+=(_,_)=>SyncReset();
                input.ValueChanged+=(_,_)=>SyncReset();
                SyncReset();
                detail=Row(help,neutral);
            }
            value=slider;
        }
        else
        {
            value=Text(original.HasValue?Lang.Format($"Saved · {original}%"):PercentValue(current),14,Muted);
            include.Checked+=(_,_)=>assign(original);
            include.Unchecked+=(_,_)=>assign(null);
            if(original.HasValue)help.Text+=Lang.Tr(" Clear the checkbox to remove it from the profile.");
        }
        help.Margin=new(0,3,0,0);
        include.VerticalAlignment=VerticalAlignment.Center;
        return Card(Stack(Row(include,value),detail),12);
    }
    (FrameworkElement Editor,Slider Input) PercentSlider(string label,int initial,Action<int> assign,int[]? levels=null)
    {
        var readout=Text(PercentValue(initial),15,Accent,true);
        readout.Width=64;readout.TextAlignment=TextAlignment.Right;
        var slider=new Slider{Minimum=levels?.Min()??0,Maximum=levels?.Max()??100,Width=215,Value=initial,IsSnapToTickEnabled=true,
            IsMoveToPointEnabled=true,TickFrequency=1,SmallChange=1,LargeChange=5,VerticalAlignment=VerticalAlignment.Center};
        if(levels!=null)slider.Ticks=new DoubleCollection(levels.Select(n=>(double)n));
        System.Windows.Automation.AutomationProperties.SetName(slider,label);
        slider.ValueChanged+=(_,_)=>{
            int v=levels==null?(int)Math.Round(slider.Value):levels.MinBy(n=>Math.Abs(slider.Value-n));
            if(slider.Value!=v){slider.Value=v;return;}
            readout.Text=PercentValue(v);assign(v);
        };
        return (FineSlider(slider,readout),slider);
    }
    FrameworkElement ValueEditor(Vcp f,uint initial,Action<uint> assign)
    {
        if(f.Options.Length>0)
        {
            var opts=f.Options.Where(n=>Catalog.Accepts(snap!,f.Code,n)).Distinct().ToList();
            var choose=Choose(opts.Select(n=>Catalog.Option(target!,f.Code,n)),190,opts.IndexOf(initial));
            choose.SelectionChanged+=(_,_)=>{if(choose.SelectedIndex>=0)assign(opts[choose.SelectedIndex]);};
            return choose;
        }
        var readout=Text(initial.ToString(),15,Accent,true);
        readout.Width=52;readout.TextAlignment=TextAlignment.Right;
        var slider=new Slider{Minimum=0,Maximum=f.Max!.Value,Width=215,Value=initial,IsSnapToTickEnabled=true,
            IsMoveToPointEnabled=true,TickFrequency=1,SmallChange=1,LargeChange=5,VerticalAlignment=VerticalAlignment.Center};
        System.Windows.Automation.AutomationProperties.SetName(slider,Catalog.Label(target!,f.Code));
        slider.ValueChanged+=(_,_)=>{
            var v=(uint)Math.Round(slider.Value);
            readout.Text=v.ToString();assign(v);
        };
        return FineSlider(slider,readout);
    }
}
