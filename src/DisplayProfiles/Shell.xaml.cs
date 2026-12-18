using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Forms=System.Windows.Forms;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public partial class Shell:Window
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd,int attr,ref int value,int size);
    readonly MonitorService service;
    readonly Func<List<Display>> enumerate;
    readonly string config,history,captures,dataRoot;
    readonly Forms.NotifyIcon tray=new();
    AutomationService automation=null!;
    Preferences prefs=new();
    Snapshot? snap;
    Display? target;
    Profile? active;
    Report? report;
    bool busy,writing,selecting,closed,suspended;
    bool editing,trayDirty=true,drawPending;
    int page;
    readonly List<Button> nav=[];
    readonly DispatcherTimer topology=new(){Interval=TimeSpan.FromMilliseconds(1800)};
    CancellationTokenSource? operation;
    readonly string[] titles=[Lang.Tr("Home"),Lang.Tr("My profiles"),Lang.Tr("Rules & shortcuts"),Lang.Tr("Diagnostics"),Lang.Tr("Preferences"),Lang.Tr("Update")];
    readonly string[] glyphs=["\uE80F","\uE8B7","\uE945","\uE9D9","\uE713","\uEB51"];
    string? configWarning;
    public Shell(bool startHidden=false) : this(new MonitorService(),Displays.List,Program.Root,startHidden,checkOnStartup:true){}
    public Shell(MonitorService api,Func<List<Display>> detect,string storage,bool startHidden=false,bool checkOnStartup=false)
    {
        service=api;enumerate=detect;dataRoot=storage;
        config=Path.Combine(storage,"preferencias.json");
        history=Path.Combine(storage,"historial");
        captures=Path.Combine(storage,"diagnosticos");
        InitializeComponent();
        Refresh.ToolTip=Lang.Tr("Detect displays and refresh readings");
        VersionText.Text="Display Profiles   /   "+Updates.GitHubReleases.Label(Updates.GitHubReleases.Current);
        LoadRepository();
        if(File.Exists(config))
        {
            try {prefs=Files.Load<Preferences>(config);prefs.Validate();}
            catch(Exception ex)
            {
                Program.Log(ex.Message,dataRoot);
                File.Move(config,config+"."+DateTime.Now.Ticks+".invalido");
                try {prefs=Files.Load<Preferences>(config+".bak");prefs.Validate();}
                catch {prefs=new();}
                prefs.Auto=false;
                configWarning=Lang.Tr("Damaged preferences. The original file was kept and rules were disabled.");
            }
        }
        ApplyTheme();
        ConfigureScrolling();
        for(int i=0;i<titles.Length;i++)
        {
            int idx=i;
            var btn=Btn(titles[i],()=>Navigate(idx));
            btn.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            btn.Padding=new(12,11,6,11);btn.Margin=new(0,0,0,4);
            (i>=3?BottomNav:Nav).Children.Add(btn);nav.Add(btn);
        }
        IsVisibleChanged+=(_,_)=>{
            if(closed)return;
            if(IsVisible && drawPending)Draw();
            else if(!IsVisible && !editing){
                StopScroll();
                Body.Children.Clear();
                drawPending=true;
            }
        };
        Navigate(0);
        Picker.SelectionChanged+=async (_,_)=>{
            if(selecting || busy || Picker.SelectedItem is not Display d) return;
            if(d.Id!=target?.Id)
            {
                active=null;report=null;EndRuleSession();pendingRule=false;
                ClearComparison();prefs.Monitor=d.Id;Save();
                await Detect();
            }
        };
        Refresh.Click+=async (_,_)=>await Detect();
        SourceInitialized+=(_,_)=>{
            var handle=new WindowInteropHelper(this).Handle;
            SetTitleBar(this);
            HwndSource.FromHwnd(handle)!.AddHook(Messages);
            automation=new(this,Hotkey,RuleChanged,Warn);
            automation.SetDisplayReady(false);
            var resource=Application.GetResourceStream(new Uri("pack://application:,,,/DisplayProfiles;component/Monitor.ico"));
            using var stream=resource.Stream;
            using var icon=new System.Drawing.Icon(stream);
            tray.Icon=new System.Drawing.Icon(icon,32,32);
            tray.DoubleClick+=(_,_)=>Open();
            UpdateTray();
            tray.Visible=true;
            if(startHidden)Dispatcher.BeginInvoke(StartSession);
            // The HWND is created once, including when starting directly in the tray.
            // Restoring the window, reconnecting a monitor and navigating do not poll GitHub.
            if(checkOnStartup)Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(CheckUpdatesOnce));
        };
        topology.Tick+=async (_,_)=>{
            topology.Stop();
            if(busy) {topology.Start();return;}
            if(!suspended) await Detect();
        };
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized && prefs.Tray) Hide();};
        if(!startHidden)Loaded+=(_,_)=>StartSession();
        async void StartSession()
        {
            if(closed)return;
            await Detect();
            if(closed) return;
            if(automation.SetHotkeys(prefs.Keys) is string warning) Warn(warning);
            if(automation.SetRules(prefs.Auto,prefs.Rules) is string issue) Warn(issue);
            else if(prefs.Rules.Count!=0) LogRules();
            if(configWarning!=null) Warn(configWarning);
        }
        Closing+=async (_,e)=>{
            if(live!=null && !writing){
                e.Cancel=true;
                await Task.Yield();
                await FinishLive();
                if(!closed)Close();
                return;
            }
            if(writing) {e.Cancel=true;Warn(Lang.Tr("Wait for verification to finish before quitting."));return;}
            closed=true;updateRequest?.Cancel();operation?.Cancel();topology.Stop();
            automation?.Dispose();tray.Visible=false;tray.ContextMenuStrip?.Dispose();tray.Icon?.Dispose();tray.Dispose();
        };
    }

    nint Messages(nint hwnd,int msg,nint wp,nint lp,ref bool handled)
    {
        if(msg!=0 && msg==Program.ActivateMessage)
        {
            handled=true;Dispatcher.BeginInvoke(Open);return 0;
        }
        if(msg==0x7E || (msg==0x218 && (int)wp is 4 or 6 or 7 or 18))
        {
            if(closed)return 0;
            if(msg==0x218) suspended=(int)wp==4;
            automation?.SetDisplayReady(false);
            liveStop?.Cancel();
            operation?.Cancel();
            // Preserve ownership of an already applied rule until Detect verifies the
            // same physical display and values. A mode switch is not a manual override.
            snap=null;report=null;
            topology.Stop();
            if(!suspended)topology.Start();
            Warn(Lang.Tr("The connection changed. The display identity will be checked."));
        }
        return 0;
    }
    void Open(){Show();WindowState=WindowState.Normal;Activate();}
    void Save()
    {
        prefs.Validate();Files.Save(config,prefs);trayDirty=true;UpdateTray();
        if(!busy)automation?.SetDisplayReady(RulesReady);
    }
    void SetStatus(string message,string color=Green)
    {
        Status.Text=message;Light.Fill=Paint(color);
        TimeLabel.Text=snap==null?"":Lang.Format($"Last read  {snap.Time:HH:mm:ss}");
    }
    void Warn(string message)
    {
        SetStatus(message,Yellow);Program.Log(message,dataRoot);
        if(!IsVisible && prefs.Notifications && tray.Visible) tray.ShowBalloonTip(2500,"Display Profiles",message,Forms.ToolTipIcon.Warning);
    }
    async void Navigate(int idx)
    {
        if(finishingLive)return;
        if(editing){
            await FinishLive();
            EditorBar.Visibility=Visibility.Collapsed;
            EditorBar.Child=null;
            EditorLinks.Children.Clear();
            if(compareA==null)automation.Resume();
        }
        editing=false;
        StopScroll();
        page=idx;Heading.Text=titles[idx];Scroll.ScrollToTop();
        RefreshNav();
        Draw();
        if(IsVisible)Reveal(Body,prefs.Motion);
    }
    void RefreshNav()
    {
        for(int i=0;i<nav.Count;i++)
        {
            bool highlight=i==UpdatePage && available!=null;
            string color=highlight?"OnAccent":i==page?Accent:Muted;
            nav[i].Content=Line(Glyph(glyphs[i],color),Text(titles[i],14,color,highlight || i==page));
            nav[i].Background=Paint(highlight?Accent:i==page?"Selected":"Sidebar");
            nav[i].BorderBrush=Paint(highlight?"OnAccent":Accent);
            nav[i].BorderThickness=new(i==page?3:0,0,0,0);
            if(i==UpdatePage){
                string hint=available==null?"":Lang.Format($"Version {Updates.GitHubReleases.Label(available.Version)} available");
                nav[i].ToolTip=highlight?hint:null;
                System.Windows.Automation.AutomationProperties.SetName(nav[i],highlight?titles[i]+" · "+hint:titles[i]);
            }
        }
    }
    void Draw()
    {
        if(!IsVisible){drawPending=true;return;}
        drawPending=false;
        StopScroll();
        Body.LayoutTransform=prefs.Compact ? new System.Windows.Media.ScaleTransform(.92,.92) : null;
        Body.Children.Clear();
        switch(page)
        {
            case 0: Home();break;
            case 1: Profiles();break;
            case 2: AutomationPage();break;
            case 3: Diagnose();break;
            case 4: Settings();break;
            case 5: Support();break;
        }
    }
    void Add(params UIElement[] children){foreach(var c in children)Body.Children.Add(c);}
    async Task Work(string message,Func<CancellationToken,Task> action,bool writes=false,int seconds=30)
    {
        if(busy || closed || suspended) return;
        busy=true;writing=writes;Body.IsEnabled=Picker.IsEnabled=Refresh.IsEnabled=false;
        using var timeout=operation=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        SetStatus(message,Accent);
        try {await action(timeout.Token).WaitAsync(timeout.Token);}
        catch(Exception e)
        {
            timeout.Cancel();snap=null;
            if(writes || (!topology.IsEnabled && !suspended))active=null;
            Warn(e is OperationCanceledException?Lang.Tr("Operation interrupted or timed out. Refresh before continuing."):e.Message);
        }
        finally
        {
            operation=null;busy=false;writing=false;
            if(!closed)
            {
                Body.IsEnabled=Picker.IsEnabled=Refresh.IsEnabled=true;
                automation.SetDisplayReady(RulesReady);
                Draw();UpdateTray();
                if(pendingRule && compareA==null && RulesReady) {pendingRule=false;RuleChanged(pendingWinner);}
            }
        }
    }
    async Task Detect()
    {
        if(editing){
            if(finishingLive)return;
            await FinishLive();
            Navigate(1);
        }
        await Work(Lang.Tr("Reading display settings…"),async token=>{
            var list=await Task.Run(enumerate,token);
            token.ThrowIfCancellationRequested();
            var d=prefs.Monitor=="" ? list.FirstOrDefault() : list.FirstOrDefault(m=>m.Id==prefs.Monitor);
            selecting=true;Picker.ItemsSource=list;Picker.SelectedItem=d;selecting=false;
            target=d;snap=null;
            if(d==null) {active=null;Warn(Lang.Tr("Display disconnected. Choose a display or detect displays again."));return;}
            if(prefs.Monitor=="") {prefs.Monitor=d.Id;Save();}
            if(PanelBlocked() && await Task.Run(()=>service.RecoverLegacyPanel(d,history,token),token))
                Program.Log(Lang.Tr("Brightness recovered after three stable readings at the requested level."),dataRoot);
            var current=await Task.Run(()=>service.Capture(d,false,token),token);
            token.ThrowIfCancellationRequested();
            snap=current;
            if(current.Monitor.Unique && (PanelReady || current.Error==null && Ready))
            {
                string original=Path.Combine(dataRoot,"inicial-"+d.Id+".json");
                if(!File.Exists(original))
                {
                    var usable=current.Values.Where(f=>Catalog.ProfileControl(d,f.Code) && f.Value.HasValue && Catalog.Accepts(current,f.Code,f.Value.Value)
                        && (!Catalog.Rgb(f.Code) || !Catalog.RgbLocked(current)));
                    var first=new Profile{Name="Original · "+d.Model[..Math.Min(50,d.Model.Length)],MonitorId=d.Id,Favorite=true,
                        Colors=current.Colors.ToDictionary(x=>x.Key,x=>x.Value.Value),
                        DigitalVibrance=d.IsInternal && VibranceReady?current.Vibrance!.Percent:null,
                        PanelBrightness=PanelReady?current.Panel!.Percent:null,
                        Values=usable.ToDictionary(f=>f.Code,f=>f.Value!.Value)};
                    if((first.Values.Count>0 || first.PanelBrightness.HasValue) && first.Conflict(current)==null)
                    {
                        Files.Save(original,first);
                        if(!prefs.Profiles.Any(p=>p.MonitorId==d.Id))
                        {
                            prefs.Profiles.Add(first);
                            Save();
                        }
                    }
                }
            }
            CheckActiveReading();
            if(d.IsInternal && !d.Unique)Warn(Lang.Tr("Duplicate or unidentified built-in display. Read only."));
            else if(PanelReady && !PanelBlocked()) SetStatus(Lang.Tr("Built-in display  ·  Windows brightness ")+PanelValue(current.Panel!.Percent));
            else if(d.IsInternal && !CanCaptureProfile)Warn(PanelStatus());
            else if(!Ready && VibranceReady) SetStatus(Lang.Tr("GPU color available  ·  No DDC/CI reading"),Yellow);
            else if(!Ready) Warn(current.Error??Lang.Tr("No DDC/CI response. Check the monitor menu."));
            else if(!d.Unique) Warn(Lang.Tr("No unique serial number. Read only."));
            else if(current.Error!=null) Warn(current.Error);
            else SetStatus(Lang.Tr("DDC/CI connected  ·  ")+d.Model);
        });
    }
    bool Usable(Profile p)=>p.Conflict(snap)==null && !p.ForDisplay(snap!.Monitor).Values.Keys.Any(IsBlocked)
        && (!p.PanelBrightness.HasValue || !PanelBlocked())
        && (!p.DigitalVibrance.HasValue || !VibranceBlocked());
    bool PanelBlocked()=>target!=null && File.Exists(MonitorService.PanelMarker(history,target));
    bool PanelReady=>snap is {Monitor:{Unique:true,IsInternal:true},Panel:{ } windows} && windows.Supports(windows.Percent);
    bool VibranceBlocked()=>target!=null && File.Exists(MonitorService.VibranceMarker(history,target));
    bool VibranceReady=>snap is {Monitor.Unique:true,Vibrance:{CanWrite:true,Percent:>=0 and <=100,Error:null}};
    bool IsBlocked(byte c)=>target!=null && File.Exists(Path.Combine(history,$"blocked-{target.Product}-{target.EdidHash}-{c:X2}.txt"));
    bool Ready=>snap!=null && snap.Values.Any(v=>v.Value!=null);
    bool MissingRuleReading(Profile? p)
    {
        if(p==null || snap==null || p.MonitorId!=snap.Monitor.Id)return false;
        var display=snap;
        p=p.ForDisplay(display.Monitor);
        return p.Colors.Keys.Any(k=>!display.Colors.ContainsKey(k))
            || p.Values.Count>0 && (!Ready || display.Error!=null || p.Values.Keys.Any(c=>display.Find(c)?.Value==null))
            || p.PanelBrightness.HasValue && !PanelReady
            || p.DigitalVibrance.HasValue && ruleVibrance.HasValue && !VibranceReady;
    }
    void CheckActiveReading()
    {
        if(active==null || snap==null)return;
        // A missing channel during a mode change is not evidence of a manual override.
        if(snap.Monitor.Unique && ReferenceEquals(active,lastAutomatic) && MissingRuleReading(active))return;
        if(!snap.Monitor.Unique || !active.Matches(snap))active=null;
    }
    bool RulesReady=>!suspended && !topology.IsEnabled && snap!=null &&
        !MissingRuleReading(lastAutomatic) &&
        (Ready && snap.Error==null || prefs.Rules.Any(r=>ByProfileId(r.ProfileId) is { } p && p.ForDisplay(snap.Monitor).Values.Count==0 && Usable(p))) &&
        snap.Monitor.Unique && snap.Monitor.Id==target?.Id;
    async void Apply(Profile profile,bool direct=false)
    {
        if(editing){Warn(Lang.Tr("Save the profile or cancel editing before applying."));return;}
        if(busy || suspended || compareA!=null) {Warn(Lang.Tr("Wait for diagnostics or the current operation to finish."));return;}
        if(snap==null || !Usable(profile)) {Warn(profile.Conflict(snap)??Lang.Tr("Control locked."));return;}
        var start=snap;
        report=null;
        await Work(Lang.Tr("Applying and verifying ")+profile.Name+"…",async token=>{
            // Read the value at game launch, even if the last refresh was hours ago.
            if(profile.PanelBrightness.HasValue && !direct)
            {
                var before=await Task.Run(()=>service.ReadPanel(start.Monitor,token),token);
                token.ThrowIfCancellationRequested();
                start=start with {Panel=before};
                if(profile.Conflict(start) is string reason)throw new IOException(reason);
                if(ReferenceEquals(profile,lastAutomatic))rulePanel??=before!.Percent;
            }
            if(ReferenceEquals(profile,lastAutomatic) && profile.DigitalVibrance.HasValue && ruleVibrance==null)
            {
                var before=await Task.Run(()=>service.ReadVibrance(start.Monitor,token),token);
                token.ThrowIfCancellationRequested();
                start=start with {Vibrance=before};
                if(profile.Conflict(start) is string problem)throw new IOException(problem);
                ruleVibrance=before!.Percent;
            }
            var outcome=await Task.Run(()=>{
                var effective=profile.ForDisplay(start.Monitor);
                var result=service.Apply(start,effective,history,token,prefs.Smooth && !direct);
                var after=effective.Colors.Count==0 && effective.Values.Count==0
                    ? start with {
                        Panel=start.Monitor.IsInternal?service.ReadPanel(start.Monitor,token):null,
                        Vibrance=profile.DigitalVibrance.HasValue?service.ReadVibrance(start.Monitor,token):start.Vibrance,
                        Time=DateTimeOffset.Now}
                    : service.Capture(start.Monitor,false,token);
                if(result.Panel is {Ok:true} changed && start.Panel is { } expected &&
                    !expected.SameReading(after.Panel,changed.Requested)){
                    var settled=service.ConfirmPanel(start.Monitor,expected,changed.Requested,after.Panel,token);
                    if(settled!=null)after=after with {Panel=settled};
                    else result=result with {Panel=changed with {Ok=false,After=after.Panel?.Percent,
                        Status=Lang.Format($"Brightness changed after verifying {changed.Requested}%. Refresh the display.")}};
                }
                return (result,after);
            },token);
            token.ThrowIfCancellationRequested();
            (report,snap)=outcome;
            for(int i=0;i<report.Results.Count;i++)
            {
                var item=report.Results[i];
                if(!item.Ok || snap.Find(item.Code)?.Value==item.Requested)continue;
                string reason=Lang.Tr("The final reading no longer matches.");
                report.Results[i]=item with {Ok=false,After=snap.Find(item.Code)?.Value,Status=reason};
                File.WriteAllText(Path.Combine(history,$"blocked-{start.Monitor.Product}-{start.Monitor.EdidHash}-{item.Code:X2}.txt"),reason);
            }
            if(report.Vibrance is {Ok:true} change && snap.Vibrance?.Percent!=change.Requested)
            {
                string reason=Lang.Tr("The final GPU color reading no longer matches.");
                report=report with {Vibrance=change with {Ok=false,After=snap.Vibrance?.Percent,Status=reason}};
                File.WriteAllText(MonitorService.VibranceMarker(history,start.Monitor),reason);
            }
            bool verified=report.Success && profile.Matches(snap);
            active=verified && !direct?profile:null;
            var messages=report.Results.Select(r=>$"{Catalog.Label(start.Monitor,r.Code)} {r.After} {r.Status.ToLowerInvariant()}");
            if(report.ColorResult is string color)messages=messages.Prepend("Color · "+color);
            if(report.Vibrance is { } nv)
                messages=messages.Prepend(Lang.Format($"GPU color {VibranceValue(nv.After)} · {nv.Status}"));
            if(report.Panel is { } windows)
                messages=messages.Prepend(Lang.Format($"Windows brightness {PanelValue(windows.After)} · {windows.Status}"));
            string msg=string.Join("  ·  ",messages);
            if(!verified) Warn(Lang.Tr("Some changes were not applied. ")+msg);
            else
            {
                SetStatus(msg);Program.Log(msg,dataRoot);
                if(prefs.Notifications && !IsVisible) tray.ShowBalloonTip(1800,Lang.Tr("Profile applied"),profile.Name,Forms.ToolTipIcon.Info);
            }
        },true);
    }
    void UpdateTray()
    {
        if(tray.Icon==null || closed) return;
        string label=active?.Name??Lang.Tr("No active profile");
        string caption="Display Profiles · "+label;
        if(caption.Length>62)caption=caption[..62];
        if(tray.Text!=caption)tray.Text=caption;
        if(!trayDirty && tray.ContextMenuStrip is { } existing){
            if(existing.Items[0].Text!=label)existing.Items[0].Text=label;
            return;
        }
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add(label).Enabled=false;
        menu.Items.Add(Lang.Tr("Open Display Profiles"),null,(_,_)=>Open());
        menu.Items.Add(new Forms.ToolStripSeparator());
        foreach(var p in prefs.Profiles.OrderByDescending(p=>p.Favorite))
        {
            var item=menu.Items.Add((p.Favorite?"★  ":"")+p.Name.Replace("&","&&"),null,(_,_)=>Apply(p));
            item.Tag=p;
        }
        menu.Opening+=(_,_)=>{
            foreach(Forms.ToolStripItem item in menu.Items)
                if(item.Tag is Profile p)item.Enabled=!busy && !editing && Usable(p);
        };
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Lang.Tr("Exit"),null,(_,_)=>Close());
        var old=tray.ContextMenuStrip;tray.ContextMenuStrip=menu;trayDirty=false;old?.Dispose();
    }
}
