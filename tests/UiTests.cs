using DisplayProfiles;
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading.Tasks;
using Forms=System.Windows.Forms;

internal static partial class UiTests
{
    // La interfaz WPF, los archivos y la bandeja son reales. El monitor y la GPU son simulados.
    class Fake:IBus,IVibrance
    {
        public readonly Dictionary<byte,uint> Values=new(){{16,80},{18,65},{20,11},{22,95},{24,94},{26,93},{224,1},{249,0},{135,2},{234,0},{239,0}};
        public int Written;
        public int Vibrance=50,GpuWrites;
        public VibranceState Read(Display d)=>new(Vibrance,true);
        public void Set(Display d,int percent,VibranceState expected){GpuWrites++;Vibrance=percent;}
        public bool MissingDdc;
        public string Capabilities()=>MissingDdc ? throw new IOException("DDC no disponible") :
            "(model(SIMULADO)vcp(04(4C 41 33 2E 33) 10 12 14(01 05 06 08 0B 12) 16 18 1A E0(00 01 02) EA(00 01) EF(00 01) F9(00 01 02 03 04 05 06)))";
        public Vcp Read(byte c,uint[] opts)=>Values.TryGetValue(c,out var n)?new(c,n,c switch{224=>2u,249=>6u,135=>4u,_=>100u},opts):new(c,null,null,opts,"Simulado");
        public void Set(byte c,uint n){Written++;Values[c]=n;if(c==249)Values[22]=n>0?94u:95u;}
        public void Dispose(){}
    }
    sealed class FakePanel(Display notebook):IPanelBrightness
    {
        public readonly int[] Levels=[0,10,30,60,80,100];
        public readonly List<int> Writes=[];
        public int Brightness=60;
        public PanelState Read(Display d)
        {
            Check(d==notebook,"la lectura debe apuntar al panel simulado");
            return new PanelState(Brightness,[..Levels],true){InstanceName=d.Instance+"_0"};
        }
        public void Set(Display d,int percent,PanelState expected,Action beforeWrite)
        {
            beforeWrite();
            Check(d==notebook && Levels.Contains(percent) && expected.Percent==Brightness,
                "destino, nivel admitido y valor anterior del panel simulado");
            Writes.Add(percent);
            Brightness=percent;
        }
    }
    static Shell win=null!;
    const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Get<T>(string name)=>(T)typeof(Shell).GetField(name,flags)!.GetValue(win)!;
    static object? Call(string name,params object?[] args)=>typeof(Shell).GetMethod(name,flags)!.Invoke(win,args);
    static void Check(bool b,string msg){if(!b)throw new Exception(msg);}
    static IEnumerable<T> Controls<T>(DependencyObject parent) where T : DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is T match)yield return match;
            foreach(var nested in Controls<T>(child))yield return nested;
        }
    }
    static (CheckBox include,Slider slider) VibranceEditor()
    {
        win.UpdateLayout();
        return (Controls<CheckBox>(win).Single(c=>AutomationProperties.GetName(c)=="Incluir Saturación NVIDIA"),
            Controls<Slider>(win).Single(c=>AutomationProperties.GetName(c)=="Saturación NVIDIA"));
    }
    static async Task Idle()
    {
        await Task.Delay(140);
        for(int i=0;Get<bool>("busy") && i<80;i++)await Task.Delay(100);
        Check(!Get<bool>("busy"),"Ventana ocupada");
        await Task.Delay(200);
    }
    static async Task Render(string path)
    {
        await Idle();
        SaveWindow(win,path);
    }
    static void SaveWindow(Window window,string path)
    {
        window.UpdateLayout();
        var content=(FrameworkElement)window.Content;
        var image=new RenderTargetBitmap((int)content.ActualWidth,(int)content.ActualHeight,96,96,PixelFormats.Pbgra32);
        image.Render(window);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
        using var output=File.Create(path);png.Save(output);
    }
    static async Task WaitFor(Func<bool> ready,string failure)
    {
        var elapsed=Stopwatch.StartNew();
        while(!ready())
        {
            if(elapsed.Elapsed>TimeSpan.FromSeconds(10))throw new TimeoutException(failure);
            await Task.Delay(60);
        }
    }
    static async Task ProcessRule(Fake bus,List<Display> screens,string data)
    {
        // El proceso es una copia de nuestro apphost. El monitor y sus modos son ficticios.
        string exe=$"Display Profiles Test {Guid.NewGuid():N}.exe";
        string childPath=Path.Combine(AppContext.BaseDirectory,exe);
        string config=Path.Combine(data,"preferencias.json");
        var desktop=screens.Single();
        var prefs=Get<Preferences>("prefs");
        Check(prefs.Auto && prefs.Rules.Count==0,"primer inicio con reglas activas sin reglas creadas");
        var original=prefs.Profiles.Single(p=>p.Name.StartsWith("Original"));
        original.Values.Remove(18); // The game changes contrast, but Desktop has no saved contrast.
        original.DigitalVibrance=null; // El escritorio es un perfil anterior a la opción NVIDIA.
        var game=new Profile{Name="Prueba de proceso",MonitorId=desktop.Id,Values={{16,20},{18,11}}};
        int writes=bus.Written,gpuWrites=bus.GpuWrites;
        Call("Edit",game,null);
        var (include,slider)=VibranceEditor();
        Check(include.IsEnabled && include.IsChecked==false && !slider.IsEnabled && slider.Value==50,
            "Digital Vibrance opcional para un perfil sin valor");
        include.IsChecked=true;
        Check(slider.IsEnabled && slider.Minimum==0 && slider.Maximum==100,"escala del control NVIDIA");
        slider.Value=78;
        include.IsChecked=false;
        Check(!slider.IsEnabled,"desmarcar Digital Vibrance desactiva el control");
        include.IsChecked=true;
        Check(slider.IsEnabled && slider.Value==78,"conservar el porcentaje del borrador");
        Controls<Button>(win).Single(b=>b.Content is "Guardar").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Idle();
        game=prefs.Profiles.Single(p=>p.Id==game.Id);
        Check(game.DigitalVibrance==78 && game.Values.Count==2 && bus.Written==writes && bus.GpuWrites==gpuWrites,
            "guardar desde el editor no debe escribir en el monitor ni en la GPU");
        Call("Edit",game,null);
        (include,slider)=VibranceEditor();
        Check(include.IsChecked==true && slider.IsEnabled && slider.Value==78,"reabrir el perfil con Digital Vibrance guardado");
        Call("Navigate",1);
        prefs.DefaultId=original.Id;
        var rule=new AppRule{Exe=exe,ProfileId=game.Id,RestoreDefault=true,Priority=1};
        void Configure(bool enabled,List<AppRule> rules)
        {
            if(Call("ChangeRules",enabled,rules) is string error)throw new Exception(error);
            var stored=Files.Load<Preferences>(config);
            Check(stored.Auto==enabled && stored.Rules.SequenceEqual(rules) && stored.DefaultId==original.Id,
                "persistencia del interruptor y de la regla");
            Check(stored.Profiles.Single(p=>p.Id==game.Id).DigitalVibrance==78 &&
                stored.Profiles.Single(p=>p.Id==original.Id).DigitalVibrance==null,
                "conservar los valores de ambos perfiles en el archivo de preferencias");
        }
        void DisplayChanged()=>Call("Messages",(nint)0,0x7E,(nint)0,(nint)0,false);
        async Task Transition(Display next)
        {
            screens[0]=next;
            DisplayChanged();
            await Task.Delay(120);
            DisplayChanged();
            await WaitFor(()=>!Get<bool>("busy") && Get<Snapshot?>("snap")?.Monitor==next,
                "No se detectó el nuevo modo simulado.");
        }
        bool Applied(Profile p,int percent)=>!Get<bool>("busy") && Get<Profile?>("active")?.Id==p.Id &&
            Get<Snapshot?>("snap") is Snapshot s && s.Monitor==screens[0] &&
            s.Vibrance?.Percent==percent && bus.Vibrance==percent &&
            p.Values.All(pair=>s.Find(pair.Key)?.Value==pair.Value && bus.Values[pair.Key]==pair.Value);
        Configure(false,[rule]);
        var start=new ProcessStartInfo(childPath,"--automation-child")
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
        };
        File.Copy(Path.Combine(AppContext.BaseDirectory,"Tests.exe"),childPath);
        try
        {
            using var child=Process.Start(start)??throw new Exception("No arrancó el proceso de prueba.");
            try
            {
                Check(await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8))=="READY",
                    "Inicio del proceso de prueba");
                await Task.Delay(2750);
                Check(bus.Written==writes && bus.Values[16]==80 && bus.Values[18]==65 && bus.GpuWrites==gpuWrites && bus.Vibrance==50,
                    "Guardar con el interruptor apagado no debe activar la regla");
                Configure(true,[rule]);
                // El segundo muestreo del proceso coincide con el intervalo sin pantalla estable.
                await Task.Delay(1050);
                await Transition(desktop with { Mode="Modo simulado A" });
                await WaitFor(()=>Applied(game,78),"El proceso no activó el perfil con Digital Vibrance al 78 %.");
                Check(!child.HasExited && bus.Written==writes+2 && bus.GpuWrites==gpuWrites+1,
                    "entrada 80/65 → 20/11 y 50 % → 78 % sin duplicar escrituras");
                bus.MissingDdc=true;
                Call("Detect");await Idle();
                Check(Get<Snapshot>("snap").Error!=null && ReferenceEquals(Get<Profile?>("active"),game),
                    "una lectura solo de GPU no debe descartar la regla mixta durante un cambio de modo");
                bus.MissingDdc=false;
                await Transition(desktop with { Mode="Modo simulado B" });
                await WaitFor(()=>Applied(game,78),"Se perdió la sesión automática durante la redetección.");
                Check(bus.Written==writes+2 && bus.GpuWrites==gpuWrites+1,"Redetectar la misma pantalla no debe repetir cambios");
                await child.StandardInput.WriteLineAsync("STOP");
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Check(child.ExitCode==0,"salida controlada del proceso auxiliar");
                await Transition(desktop);
                await WaitFor(()=>Applied(original,50),"No se restauraron el predeterminado y el 50 % previo al salir del proceso.");
                Check(bus.Written==writes+4 && bus.Values[16]==80 && bus.Values[18]==65 &&
                    bus.GpuWrites==gpuWrites+2 && original.DigitalVibrance==null && !original.Values.ContainsKey(18),
                    "retorno 20/11 → 80/65 y 78 % → 50 % sin modificar el perfil de escritorio");
                Configure(false,[]);
                Console.WriteLine("OK · Proceso hijo real, monitor y GPU simulados, restauración 80/65 → 20/11 → 80/65 y Digital Vibrance 50 % → 78 % → 50 %.");
            }
            finally
            {
                if(!child.HasExited)
                {
                    child.StandardInput.Close();
                    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(48));
                }
            }
        }
        finally {File.Delete(childPath);}
    }
    static async Task Notebook(string data)
    {
        string storage=Directory.CreateDirectory(Path.Combine(data,"notebook")).FullName;
        string config=Path.Combine(storage,"preferencias.json");
        var display=new Display("BOE0001-PRUEBA","BOE0001","Panel integrado","eDP","1920 × 1080  ·  60 Hz",
            "SIMULADO",@"DISPLAY\BOE0001\PRUEBA",true,"TEST"){IsInternal=true};
        var panel=new FakePanel(display);
        Shell Create()=>new(new MonitorService(_=>throw new IOException("Sin DDC/CI simulado"),panel:panel),
            ()=>[display],storage)
            {WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,ShowInTaskbar=false,ShowActivated=false};
        void Click(string label)
        {
            win.UpdateLayout();
            var button=Controls<Button>(win).Single(b=>b.Content as string==label ||
                b.Content is StackPanel icon && Controls<TextBlock>(icon).Any(t=>t.Text==label));
            Check(button.IsEnabled,$"botón «{label}» disponible en un notebook sin DDC/CI");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Slider Brightness()
        {
            win.UpdateLayout();
            return Controls<Slider>(win).Single(c=>AutomationProperties.GetName(c)=="Brillo de Windows");
        }
        win=Create();win.Show();
        await Render(Path.Combine(data,"notebook.png"));
        var start=Get<Snapshot>("snap");
        Check(start is {Panel.Percent:60,Values.Count:0,Vibrance:null} && panel.Writes.Count==0,
            "la lectura inicial del panel no requiere DDC/CI ni NVIDIA");
        Click("Nuevo perfil");
        await Idle();
        var slider=Brightness();
        var include=Controls<CheckBox>(win).Single(c=>AutomationProperties.GetName(c)=="Incluir brillo de Windows");
        Check(include.IsEnabled && include.IsChecked==true && slider.IsEnabled && slider.Value==60,
            "la captura incluye el porcentaje leído de Windows");
        Check(slider.IsSnapToTickEnabled && slider.Ticks.SequenceEqual(panel.Levels.Select(n=>(double)n)),
            "el deslizador respeta los niveles discretos del panel");
        include.IsChecked=false;
        Check(!slider.IsEnabled,"desmarcar el brillo desactiva su deslizador");
        include.IsChecked=true;
        const string name="Lectura en notebook";
        Controls<TextBox>(Get<StackPanel>("Body")).Single().Text=name;
        slider.Value=34;
        Check(slider.Value==30,"un valor intermedio se ajusta al nivel admitido más próximo");
        await Render(Path.Combine(data,"notebook-editor.png"));
        Click("Guardar");
        await Idle();
        var profile=Files.Load<Preferences>(config).Profiles.Single(p=>p.Name==name);
        Check(profile.MonitorId==display.Id && profile.PanelBrightness==30 && profile.Values.Count==0 &&
            profile.DigitalVibrance==null && panel.Writes.SequenceEqual([30,60]),"guardar restaura el brillo tras la vista en vivo");
        panel.Writes.Clear();

        win.Close();win=Create();win.Show();await Idle();
        var loaded=Get<Preferences>("prefs").Profiles.Single(p=>p.Id==profile.Id);
        Call("Edit",loaded,null);
        Check(Brightness().Value==30 && panel.Brightness==60,"recuperar el brillo guardado al reabrir");
        var liveToggle=Controls<CheckBox>(win).Single(c=>c.Content as string=="Vista previa en vivo");
        Brightness().Value=0;
        Brightness().Value=80;
        Brightness().Value=100;
        await WaitFor(()=>panel.Brightness==100,"brillo en vivo");
        Check(panel.Writes.SequenceEqual([100]),"agrupar los cambios rápidos del deslizador");
        liveToggle.IsChecked=false;
        await Idle();
        Check(panel.Brightness==60 && panel.Writes.SequenceEqual([100,60]),"desactivar vista en vivo restaura el brillo");
        Brightness().Value=10;
        await Idle();
        Check(panel.Brightness==60,"modo de edición sin vista previa");
        liveToggle.IsChecked=true;
        Brightness().Value=30;
        await WaitFor(()=>panel.Brightness==30,"volver a activar vista en vivo");
        Click("Cancelar");await Idle();
        Check(panel.Brightness==60,"cancelar restaura el brillo");
        panel.Writes.Clear();
        Call("Apply",new Profile{Name="Manual",MonitorId=display.Id,PanelBrightness=80},true);await Idle();
        Check(panel.Writes.SequenceEqual([80]) && Get<Snapshot>("snap").Panel?.Percent==80,
            "aplicar y verificar el brillo de Windows con el motor de perfiles");

        // El propio ejecutable activa la regla. Al desactivarla debe regresar al brillo manual.
        var rule=new AppRule{Exe=Path.GetFileName(Environment.ProcessPath!),ProfileId=loaded.Id,RestoreDefault=false};
        void Enable(bool enabled)
        {
            if(Call("ChangeRules",enabled,new List<AppRule>{rule}) is string error)throw new Exception(error);
        }
        Enable(true);
        await WaitFor(()=>!Get<bool>("busy") && Get<Profile?>("active")?.Id==loaded.Id &&
            panel.Brightness==30 && Get<Snapshot>("snap").Panel?.Percent==30,"la regla no aplicó el brillo del notebook");
        Enable(false);await Idle();
        Check(panel.Writes.SequenceEqual([80,30,80]) && Get<Snapshot>("snap").Panel?.Percent==80 &&
            Files.Load<Preferences>(config).Profiles.Single(p=>p.Id==loaded.Id).PanelBrightness==30,
            "restauración del brillo anterior sin modificar el perfil ni repetir escrituras");
        // Las teclas de brillo no necesitan pasar por la ventana de la aplicación.
        panel.Brightness=10;
        Enable(true);
        await WaitFor(()=>!Get<bool>("busy") && panel.Brightness==30,"regla tras cambiar brillo con el teclado");
        Enable(false);await Idle();
        Check(panel.Writes.SequenceEqual([80,30,80,30,10]),"restaurar el nivel real tras un cambio externo");
        var prefs=Get<Preferences>("prefs");
        var desktop=prefs.Profiles.Single(p=>p.Name.StartsWith("Original"));
        Check(desktop.PanelBrightness==60,"captura de Original al iniciar con solo WMI");
        prefs.DefaultId=desktop.Id;
        rule.RestoreDefault=true;
        Enable(true);
        await WaitFor(()=>!Get<bool>("busy") && panel.Brightness==30,"regla con retorno al perfil predeterminado");
        Enable(false);await Idle();
        Check(panel.Writes.SequenceEqual([80,30,80,30,10,30,60]),"el predeterminado tiene prioridad sobre el nivel anterior");
        Call("Navigate",3);
        Call("Scan",false,"");await Idle();
        Check(Directory.GetFiles(Path.Combine(storage,"diagnosticos"),"captura.json",SearchOption.AllDirectories).Length==1,
            "exportar diagnóstico del panel sin DDC");
        Console.WriteLine("[SIMULADO] OK · Cambio externo 10 % → 30 % → 10 %, predeterminado 60 % y diagnóstico del panel.");
        async Task Trial(int level,string? action)
        {
            var trial=new Profile{Name="Prueba temporal",MonitorId=display.Id,PanelBrightness=level};
            Window? Dialog()=>Application.Current.Windows.Cast<Window>().FirstOrDefault(x=>x.Title=="Vista previa");
            Call("Preview",trial);
            await WaitFor(()=>Dialog()!=null,"No apareció la vista previa");
            var dialog=Dialog()!;
            dialog.Left=-12000;
            dialog.UpdateLayout();
            Check(panel.Brightness==level,"la vista previa aplicó el nivel");
            if(action!=null)Controls<Button>(dialog).Single(x=>x.Content as string==action).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else await Task.Delay(15600);
            await Idle();
            Check(Dialog()==null && panel.Brightness==(action=="Conservar"?level:60),"resultado de la vista previa "+action);
        }
        await Trial(30,"Revertir");
        await Trial(30,null);
        await Trial(80,"Conservar");
        Console.WriteLine("[SIMULADO] OK · Revertir, restauración automática a los 15 s y Conservar.");
        Call("Edit",loaded,null);
        int beforeSave=panel.Writes.Count;
        Brightness().Value=100;
        await WaitFor(()=>panel.Brightness==100,"brillo antes de guardar y aplicar");
        Click("Guardar y aplicar");await Idle();
        Check(panel.Brightness==100 && panel.Writes.Count==beforeSave+1 &&
            Get<Profile?>("active")?.Id==loaded.Id &&
            Files.Load<Preferences>(config).Profiles.Single(p=>p.Id==loaded.Id).PanelBrightness==100,
            "guardar y aplicar sin volver momentáneamente al brillo original");
        Console.WriteLine("[SIMULADO] OK · Brillo en vivo, agrupación, cancelar, guardar y aplicar sin parpadeo.");
        var amd=start with {Monitor=display with {Gpu="AMD"},Vibrance=new(50,true),
            Colors=new(){{1,new(0,-100,100,1,0)},{2,new(100,0,200,1,100)},{8,new(0,-30,30,1,0)},
                {16,new(6500,4000,10000,100,6500)},{101,new(100,80,120,1,100)},{102,new(100,80,120,1,100)},
                {103,new(100,70,100,1,100)},{104,new(100,70,100,1,100)},{105,new(100,70,100,1,100)},{106,new(0,-20,20,1,0)}}};
        void Inject(Snapshot sample){
            typeof(Shell).GetField("snap",flags)!.SetValue(win,sample);
            typeof(Shell).GetField("target",flags)!.SetValue(win,sample.Monitor);
        }
        Slider Color(string name){
            win.UpdateLayout();
            return Controls<Slider>(win).Single(c=>AutomationProperties.GetName(c)==name);
        }
        Inject(amd);
        Call("Edit",loaded,null);
        foreach(int k in amd.Colors.Keys)Check(Color(ColorLevel.Name(k)).IsEnabled,"control de color "+k);
        foreach(int k in amd.Colors.Keys)Color(ColorLevel.Name(k)).Value=amd.Colors[k].Min;
        Check(Color("Saturación AMD").Maximum==100,"saturación AMD");
        Click("Guardar");await Idle();
        var saved=Files.Load<Preferences>(config).Profiles.Single(p=>p.Id==loaded.Id);
        Check(saved.Colors.Count==10 && saved.Conflict(amd)==null,"guardar diez controles");
        Call("Edit",saved,null);
        foreach(int k in amd.Colors.Keys)Check(Color(ColorLevel.Name(k)).Value==amd.Colors[k].Min,"recuperar color "+k);
        Call("Navigate",0);
        var nv=amd with {Monitor=display with {Gpu="NVIDIA"},Colors=amd.Colors.Where(x=>x.Key>=100).ToDictionary()};
        Inject(nv);
        Check(saved.Conflict(nv)!=null,"bloquear ajustes AMD en NVIDIA");
        Call("Edit",new Profile{Name="NVIDIA",MonitorId=display.Id,DigitalVibrance=50},null);
        Check(Color("Saturación NVIDIA").IsEnabled && Color("Gamma (×100)").IsEnabled,"NVAPI y SDR");
        Call("Navigate",0);
        Inject(nv with {Vibrance=new(45,false,"Solo lectura")});
        Call("Edit",new Profile{Name="NVIDIA",MonitorId=display.Id,DigitalVibrance=50},null);
        win.UpdateLayout();
        Check(!Controls<Slider>(win).Any(x=>AutomationProperties.GetName(x)=="Saturación NVIDIA")
            && !Controls<Button>(win).Any(x=>x.Content is "Neutro · 50 %"),"NVIDIA de solo lectura");
        Inject(nv with {Monitor=display with {Gpu="Intel"},Vibrance=null});
        Call("Navigate",0);Call("Edit",loaded,null);
        Check(Color("Calidez").IsEnabled && !Controls<Slider>(win).Any(x=>AutomationProperties.GetName(x)=="Saturación NVIDIA"),"salida híbrida");
        Console.WriteLine("[SIMULADO] OK · Editor AMD, diez controles persistentes, NVIDIA y panel híbrido.");
        Call("Navigate",0);
        Inject(start);
        Call("Edit",loaded,null);
        Brightness().Value=10;
        await WaitFor(()=>panel.Brightness==10,"vista previa antes de cerrar");
        win.Close();
        await WaitFor(()=>Get<bool>("closed"),"cerrar mientras se edita");
        Check(panel.Brightness==100,"restaurar el brillo real al cerrar el editor");
        Console.WriteLine("[SIMULADO] OK · Notebook sin DDC/CI ni NVIDIA, captura, reapertura, niveles y regla 80 % → 30 % → 80 %.");
    }
    static async Task Layouts(string data)
    {
        Console.WriteLine(data);
        var display=new Display("DEMO-PANEL","CMN1618","CMN1618","eDP","1920 × 1200  ·  60 Hz","DISPLAY1","DEMO",true,"TEST"){IsInternal=true};
        var panel=new FakePanel(display);
        var bus=new Fake();
        win=new Shell(new MonitorService(_=>throw new IOException("Sin DDC"),bus,panel),()=>[display],data)
            {WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,ShowInTaskbar=false,ShowActivated=false};
        win.Show();await Idle();
        var prefs=Get<Preferences>("prefs");
        Profile Plan(string name,int level,int saturation,bool fav=false)=>new(){MonitorId=display.Id,Name=name,
            PanelBrightness=level,DigitalVibrance=saturation,Favorite=fav,Colors=new(){{16,6500},{2,100}}};
        var work=Plan(Lang.Tr("Desktop"),60,50,true);
        prefs.Profiles=[work,Plan("Counter-Strike 2",80,70,true),Plan("VALORANT",80,65),Plan("Forza Horizon 5",60,55)];
        prefs.DefaultId=work.Id;
        var screen=display with {Gpu="AMD"};
        var demo=Get<Snapshot>("snap") with {Monitor=screen,Colors=new(){
            {2,new(100,0,200,1,100)},{8,new(0,-30,30,1,0)},{16,new(6500,4000,10000,100,6500)},{1,new(0,-100,100,1,0)},
            {101,new(100,80,120,1,100)},{102,new(100,80,120,1,100)},{103,new(100,70,100,1,100)},
            {104,new(100,70,100,1,100)},{105,new(100,70,100,1,100)},{106,new(0,-20,20,1,0)}}};
        typeof(Shell).GetField("snap",flags)!.SetValue(win,demo);
        typeof(Shell).GetField("target",flags)!.SetValue(win,screen);
        typeof(Shell).GetField("active",flags)!.SetValue(win,work);
        Check(!Controls<Border>(win).Any(c=>AutomationProperties.GetName(c)=="Ayuda RGB de pantallas externas"),"sin aviso en notebook sin monitor");
        Check(Get<string[]>("titles").Length==6 && !Get<string[]>("titles").Contains("Monitor"),"navegación");
        Check(Get<string[]>("titles")[5]==(Lang.Spanish?"Actualizar":"Update"),"Update tab");
        if(!Lang.Spanish)
        {
            Get<AutomationService>("automation").ReadBattery=()=>new(true,75,false);
            var starter=new Preferences();
            Check(Presets.AddTo(starter,demo with {Monitor=screen with {Sdr=true}},work,_=>false,false,false),
                "starter profiles on a simulated laptop");
            var library=prefs.Profiles;
            prefs.Profiles=[work,..starter.Profiles];
            win.Height=890;
            Call("Navigate",0);
            await Render(Path.Combine(data,"starters.png"));
            Check(Controls<TextBlock>(win).Any(t=>t.Text=="Reading") && Controls<TextBlock>(win).Any(t=>t.Text=="Neutral"),
                "English starter profiles");
            prefs.Profiles=library;
            win.Height=734;
            prefs.Rules=[
                new AppRule{Exe="cs2.exe",ProfileId=prefs.Profiles[1].Id,RestoreDefault=true,Priority=10},
                new AppRule{Exe="VALORANT-Win64-Shipping.exe",ProfileId=prefs.Profiles[2].Id,RestoreDefault=true,Priority=5}];
            prefs.Auto=true;
            Call("SelectTheme",3,0);
            Call("SetStatus","Active profile  ·  Desktop","Good");
            foreach(var (page,name) in new[]{(0,"home"),(1,"profiles"),(2,"rules"),(3,"diagnostics"),(4,"preferences"),(5,"update")})
            {
                Call("Navigate",page);
                await Render(Path.Combine(data,name+".png"));
                var labels=Controls<TextBlock>(win).Select(c=>c.Text).ToArray();
                Check(labels.Contains("Update") && !labels.Contains("Actualizar"),"English navigation");
                if(page==2)Check(labels.Any(t=>t.Contains("Return to Desktop")),"Default desktop on exit");
                if(page==5)Check(Controls<Button>(win).Any(c=>AutomationProperties.GetName(c)=="Donate with PayPal"),"PayPal link");
            }
            Call("Edit",prefs.Profiles[1],null);
            await Render(Path.Combine(data,"editor.png"));
            Call("Navigate",0);
            return;
        }
        for(int i=0;i<4;i++){
            Call("SelectTheme",i,0);
            Call("SetStatus","Perfil activo  ·  Escritorio","Good");
            await Render(Path.Combine(data,$"tema-{i}.png"));
        }
        Check(((SolidColorBrush)win.Resources["Base"]).Color==Colors.Black &&
            ((SolidColorBrush)win.Resources["Accent"]).Color==Color.FromRgb(0,255,102),"OLED negro y verde intenso");
        Call("Navigate",4);
        await Render(Path.Combine(data,"preferencias.png"));
        var hex=Controls<TextBox>(win).Single(c=>AutomationProperties.GetName(c)=="Color personalizado HEX");
        hex.Text="#010101";
        Controls<Button>(win).Single(c=>c.Content as string=="Usar color").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(((SolidColorBrush)win.Resources["Accent"]).Color==Color.FromRgb(0,255,102),"rechazar acento ilegible");
        hex.Text="00D9FF";
        Controls<Button>(win).Single(c=>c.Content as string=="Usar color").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Idle();
        Check(Files.Load<Preferences>(Path.Combine(data,"preferencias.json")).CustomAccent=="#00D9FF" &&
            ((SolidColorBrush)win.Resources["Accent"]).Color==Color.FromRgb(0,217,255),"acento HEX");
        await Render(Path.Combine(data,"personalizado.png"));
        await AppearanceChecks(data);
        Call("SelectTheme",1,4);
        Check(Files.Load<Preferences>(Path.Combine(data,"preferencias.json")).AccentIndex==4,"persistencia del acento");
        Call("SelectTheme",3,0);Call("Navigate",1);
        await Render(Path.Combine(data,"perfiles.png"));
        var filter=Controls<TextBox>(win).Single(c=>AutomationProperties.GetName(c)=="Buscar perfiles");
        filter.Text="Valorant";
        win.UpdateLayout();
        Check(Controls<Button>(win).Count(c=>c.Content as string=="Probar")==1,"filtrar perfiles por nombre");
        Call("Edit",work,null);
        await Render(Path.Combine(data,"editor.png"));
        Check(Controls<Slider>(win).Any(c=>AutomationProperties.GetName(c)=="Temperatura AMD (K)"),"temperatura de notebook");
        var scroll=Get<ScrollViewer>("Scroll");
        var slider=Controls<Slider>(win).First();
        double original=slider.Value;
        for(int i=0;i<10;i++)
            slider.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,1,-12)
                {RoutedEvent=System.Windows.Input.Mouse.PreviewMouseWheelEvent});
        await Task.Delay(440);
        Check(scroll.VerticalOffset>0 && scroll.VerticalOffset<35 && slider.Value==original,"deltas de trackpad proporcionales sin editar el control");
        for(int i=0;i<40;i++)Call("QueueScroll",-120);
        await Task.Delay(400);
        Check(scroll.VerticalOffset<90,"límite de rueda");
        var links=Get<StackPanel>("EditorLinks");
        Controls<Button>(links).First(c=>c.Content as string=="Color SDR").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Idle();
        Check(scroll.VerticalOffset>150,"saltar al color SDR");
        Controls<Button>(links).First(c=>c.Content as string=="General").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Idle();
        Check(scroll.VerticalOffset==0,"volver al principio del editor");
        Controls<CheckBox>(win).Single(c=>c.Content as string=="Vista previa en vivo").IsChecked=false;
        await Idle();
        Controls<Button>(win).Single(c=>AutomationProperties.GetName(c)=="Aumentar Brillo de Windows").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(slider.Value==80,"avance de un solo nivel admitido");
        Controls<Button>(win).Single(c=>AutomationProperties.GetName(c)=="Reducir Brillo de Windows").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(slider.Value==60,"retroceso de un nivel");
        win.Width=880;win.Height=600;
        scroll.ScrollToEnd();
        await Render(Path.Combine(data,"compacto.png"));
        Call("Navigate",0);
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
        timer.Tick+=(_,_)=>{
            var dialog=Application.Current.Windows.Cast<Window>().Single(w=>w.Title=="Vista previa");
            timer.Stop();
            SaveWindow(dialog,Path.Combine(data,"dialogo.png"));
            dialog.Close();
        };
        timer.Start();
        Call("KeepPreview","VALORANT",System.Threading.CancellationToken.None);
        Check(bus.GpuWrites==0 && panel.Writes.Count==0,"presentación sin escrituras");
        win.Close();
        await ExternalScreens(data);
        Console.WriteLine("OK · Apariencia y desplazamiento");
    }
    public static void Run(bool layouts=false,bool perf=false,bool updates=false,bool rules=false)
    {
        if(perf)System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Exception? error=null;
        app.DispatcherUnhandledException+=(_,e)=>{error=e.Exception;e.Handled=true;app.Shutdown();};
        app.Startup+=async (_,_)=>{
            try
            {
                var data=Path.GetFullPath(Path.Combine("diagnostics","ui-"+DateTime.Now.ToString("HHmmssfff")));
                Directory.CreateDirectory(data);
                if(updates){await UpdateChecks(data);return;}
                if(rules){await QuitChecks(data);await BatteryRules(data);return;}
                if(perf){await Perf(data);return;}
                if(layouts){await Layouts(data);return;}
                var bus=new Fake();
                var display=new Display("LEN66AA-PRUEBA","LEN66AA","Y25-25","DisplayPort","1920 × 1080  ·  239,96 Hz","SIMULADO","TEST",true,"TEST"){Gpu="NVIDIA"};
                var screens=new List<Display>{display};
                Shell Create()=>new(new MonitorService(_=>bus,bus),()=>screens.ToList(),data)
                    {WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,ShowInTaskbar=false,ShowActivated=false};
                win=Create();win.Show();await Idle();
                Check(Get<Snapshot>("snap")?.Find(16)?.Value==80,"lectura de interfaz");
                Check(Get<Snapshot>("snap").Vibrance?.Percent==50 && bus.GpuWrites==0,"lectura inicial de GPU sin escrituras");
                Check(Get<Forms.NotifyIcon>("tray").Visible,"bandeja");
                Check(Controls<TextBlock>(win).Any(t=>t.Text=="3 canales disponibles"),"aviso RGB listo en monitor externo");
                var body=Get<StackPanel>("Body");
                Check(win.UseLayoutRounding && win.FontFamily.Source=="Segoe UI" &&
                    TextOptions.GetTextRenderingMode(body)==TextRenderingMode.ClearType &&
                    TextOptions.GetTextFormattingMode(body)==TextFormattingMode.Display,"texto alineado a píxeles");
                Get<Preferences>("prefs").Compact=true;
                Call("Navigate",4);win.UpdateLayout();
                Check(body.LayoutTransform.Value.IsIdentity && Controls<Border>(body).Any(b=>b.Margin.Bottom==7),
                    "vista compacta sin escalar el texto");
                Get<Preferences>("prefs").Compact=false;
                for(int i=0;i<6;i++)
                {
                    Call("Navigate",i);
                    await Render(Path.Combine(data,$"{i}.png"));
                }
                Call("Edit",null,"Prueba simulada");await Render(Path.Combine(data,"editor.png"));
                var draft=VibranceEditor();
                Check(draft.include.IsChecked==false && !draft.slider.IsEnabled && draft.slider.Value==50,
                    "la captura de un perfil nuevo muestra el valor actual sin seleccionarlo");
                Check(!Controls<CheckBox>(win).Any(c=>c.Content as string is "Modo de juego" or "Temperatura de color") &&
                    Controls<Slider>(win).Single(c=>AutomationProperties.GetName(c)=="Ganancia roja").IsEnabled,"escritorio solo con RGB editable");
                Check(!Get<Preferences>("prefs").Profiles.Any(p=>p.Values.Keys.Any(k=>k is 20 or 249)),"captura sin preajustes de hardware");
                Check(Get<Preferences>("prefs").Profiles.Count==6 && bus.Written==0 && bus.GpuWrites==0,
                    "cinco perfiles y el original sin escrituras");
                var profile=new Profile{Name="Simulado",MonitorId=display.Id,Favorite=true,Values={{16,79},{249,1},{20,6}},Colors={{16,6500}}};
                Call("SaveProfile",profile);await Idle();
                Check(Get<Preferences>("prefs").Profiles.Count==7,"crear perfil y conservar el original y los cinco perfiles iniciales");
                win.WindowState=WindowState.Minimized;await Idle();Check(!win.IsVisible,"minimizar");
                Call("Open");await Idle();Check(win.IsVisible,"restaurar bandeja");
                win.Close();win=Create();win.Show();await Idle();
                var loaded=Get<Preferences>("prefs").Profiles.Single(p=>p.Name=="Simulado");
                Check(loaded.Name=="Simulado" && loaded.Favorite,"persistencia en segunda apertura");
                Get<Forms.NotifyIcon>("tray").ContextMenuStrip!.Items.Cast<Forms.ToolStripItem>().First(i=>i.Text!.Contains("Simulado")).PerformClick();
                await Idle();
                Check(bus.Values[16]==79 && bus.Values[249]==0 && bus.Values[20]==11 && Get<Profile>("active")?.Id==profile.Id,"aplicar desde la bandeja");
                Call("Apply",new Profile{Name="Regreso",MonitorId=display.Id,Values={{249,0},{22,95},{16,80}}},true);
                await Idle();Check(bus.Values[16]==80 && bus.Values[22]==95 && bus.Values[249]==0,"restauración combinada");
                Call("Apply",new Profile{Name="Normal",MonitorId=display.Id,Values={{20,6}}},true);
                await Idle();Check(bus.Values[20]==11,"un perfil antiguo no cambia la temperatura");
                int count=bus.Written;
                var gain=new Profile{Name="Rojo",MonitorId=display.Id,Values={{22,90}}};
                bus.Values[249]=1;
                Call("Apply",gain,true);await Idle();
                Check(bus.Written==count && bus.Values[22]==95,"un cambio de modo físico de juego bloquea la escritura RGB");
                bus.Values[249]=0;
                bus.Values[20]=6;Call("Detect");await Idle();
                Call("Navigate",0);
                await Render(Path.Combine(data,"rgb-bloqueado.png"));
                Check(Controls<TextBlock>(win).Any(t=>t.Text=="RGB bloqueado") &&
                    Controls<TextBlock>(win).Any(t=>t.Text.Contains("modo de juego") && t.Text.Contains("Usuario")),"aviso de requisitos RGB");
                bus.Values[20]=11;
                Controls<Button>(win).Single(b=>Controls<TextBlock>(b).Any(t=>t.Text=="Actualizar lectura")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Idle();win.UpdateLayout();
                Check(Controls<TextBlock>(win).Any(t=>t.Text=="3 canales disponibles"),"recuperar RGB desde el aviso");
                bus.Values[20]=6;
                Call("Edit",null,"Sin RGB");await Idle();win.UpdateLayout();
                Check(Controls<Border>(win).Any(c=>AutomationProperties.GetName(c)=="Ayuda RGB de pantallas externas"),"aviso en editor");
                Check(!Controls<Slider>(win).Any(c=>AutomationProperties.GetName(c)=="Ganancia roja" && c.IsEnabled),"RGB bloqueado fuera de Usuario");
                Call("Navigate",1);await Idle();
                bus.Values[20]=11;Call("Detect");await Idle();
                Call("Apply",Get<Preferences>("prefs").Profiles.First(p=>p.Name.StartsWith("Original")),false);
                await Idle();Check(bus.Values[20]==11 && bus.Values[22]==95,"regreso a Usuario con RGB");
                Call("Navigate",3);
                Call("Scan",true,"Brillo");await Idle();
                bus.Values[16]=79;Call("Scan",true,"Brillo");await Idle();
                bus.Values[16]=80;Call("Scan",true,"Brillo");await Idle();
                Check(Get<string>("comparisonResult").Contains("Alta") && Get<Snapshot?>("compareA")==null,"comparación asistida completada");
                Call("Edit",loaded,null);
                var liveGpu=VibranceEditor();
                liveGpu.include.IsChecked=true;
                liveGpu.slider.Value=82;
                Controls<Slider>(win).Single(c=>AutomationProperties.GetName(c)=="Brillo").Value=31;
                await WaitFor(()=>bus.Vibrance==82 && bus.Values[16]==31,"vista en vivo GPU y DDC");
                var neutral=Controls<Button>(win).Single(x=>x.Content is "Neutro · 50 %");
                Check(neutral.IsEnabled,"botón neutro de saturación NVIDIA");
                neutral.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitFor(()=>bus.Vibrance==50,"restablecer saturación NVIDIA en vivo");
                Check(!neutral.IsEnabled && liveGpu.slider.Value==50 && liveGpu.include.IsChecked==true &&
                    bus.Values[16]==31,"restablecer solo la saturación NVIDIA y conservarla seleccionada");
                liveGpu.slider.Value=76;
                await WaitFor(()=>bus.Vibrance==76,"reajustar después de volver a neutro");
                liveGpu.include.IsChecked=false;
                await WaitFor(()=>bus.Vibrance==50,"desmarcar la GPU restaura el porcentaje");
                Call("Navigate",1);await Idle();
                Check(bus.Values[16]==80 && bus.Vibrance==50,"salir restaura la vista previa");
                Console.WriteLine("[SIMULADO] OK · Vista en vivo GPU y DDC con restauración.");
                await ProcessRule(bus,screens,data);
                var prefs=Get<Preferences>("prefs");prefs.Auto=true;
                var desktop=prefs.Profiles.Single(p=>p.Id==prefs.DefaultId);
                var solo=new Profile{Name="Solo GPU",MonitorId=display.Id,DigitalVibrance=88};
                var soloRule=new AppRule{ProfileId=solo.Id,Exe="solo.exe",RestoreDefault=true};
                prefs.Profiles.Add(solo);prefs.Rules.Add(soloRule);
                bus.Vibrance=57; // Cambio externo después de la última lectura.
                Call("RuleChanged",soloRule);await Idle();
                Check(bus.Vibrance==88,"inicio de regla desde un porcentaje externo");
                var edited=new Profile{Id=solo.Id,Name=solo.Name,MonitorId=display.Id,DigitalVibrance=92};
                Call("SaveProfile",edited);
                Check(bus.Vibrance==88,"editar durante la sesión no reemplaza el valor ya aplicado");
                Call("RuleChanged",new object?[]{null});await Idle();
                Check(bus.Vibrance==57 && desktop.DigitalVibrance==null,"recuperar el valor real anterior al juego");
                desktop.DigitalVibrance=50;
                Call("RuleChanged",soloRule);await Idle();
                Check(bus.Vibrance==92,"segunda aplicación automática con el nuevo valor guardado");
                Call("RuleChanged",new object?[]{null});await Idle();
                Check(bus.Vibrance==50,"la configuración explícita del escritorio tiene prioridad");
                desktop.DigitalVibrance=null;
                prefs.Rules.Remove(soloRule);prefs.Profiles.Remove(edited);
                Console.WriteLine("[SIMULADO] OK · Regla solo GPU. Valor previo actualizado y prioridad del escritorio.");
                var rule=new AppRule{ProfileId=loaded.Id,Exe="prueba.exe"};
                prefs.Rules.Add(rule);Call("RuleChanged",rule);await Idle();
                Check(bus.Values[16]==79 && bus.Values[249]==0 && bus.Values[20]==11,"regla antigua sin preajustes");
                Call("RuleChanged",new object?[]{null});await Idle();Check(bus.Values[249]==0 && bus.Values[16]==80,"fin de aplicación");
                int writes=bus.Written;
                screens.Clear();Call("Detect");await Idle();Call("Apply",profile,false);await Idle();
                Check(Get<Snapshot?>("snap")==null && bus.Written==writes,"sin monitor");
                Check(File.ReadAllLines(Path.Combine(data,"eventos.log")).All(line=>line.Contains("[SIMULADO]")),"registro de pruebas aislado");
                Console.WriteLine("OK · WPF, seis páginas, edición, reapertura, bandeja, aplicación simulada, reglas, desconexión. "+data);
                win.Close();
                await BackAndTheme(data);
                await QuitChecks(data);
                await Notebook(data);
                await BatteryRules(data);
            }
            catch(Exception ex){error=ex;}
            finally {app.Shutdown();}
        };
        app.Run();
        if(error!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
    }
}
