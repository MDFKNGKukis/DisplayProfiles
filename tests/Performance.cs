using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using DisplayProfiles;

internal static partial class UiTests
{
    public static void TrayStartup()
    {
        System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        var app=new Application();
        using var proc=Process.GetCurrentProcess();
        var data=System.IO.Path.GetFullPath(System.IO.Path.Combine("diagnostics","tray-"+Guid.NewGuid().ToString("N")));
        var display=new Display("LEN66AA-PRUEBA","LEN66AA","Y25-25","DisplayPort","1920 × 1080","SIMULADO","TEST",true,"TEST");
        var bus=new Fake();
        int captures=0;
        win=new Shell(new MonitorService(_=>bus,bus),()=>{captures++;return [display];},data,true)
            {WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,ShowInTaskbar=false,ShowActivated=false};
        Exception? failure=null;
        bool appeared=false;
        win.IsVisibleChanged+=(_,_)=>appeared|=win.IsVisible;
        app.Startup+=async (_,_)=>{
            try{
                await Idle();
                Check(captures==1 && Get<Snapshot>("snap").Find(16)?.Value==80 && !win.IsVisible &&
                    Get<System.Windows.Forms.NotifyIcon>("tray").Visible,"inicio en bandeja y lectura");
                await Task.Delay(3000);
                proc.Refresh();
                Console.WriteLine($"{typeof(Shell).Assembly.GetName().Version} · Bandeja · MiB={proc.WorkingSet64/1048576d:F1}, privados={proc.PrivateMemorySize64/1048576d:F1}, CPUms={proc.TotalProcessorTime.TotalMilliseconds:F1}, visible={appeared}");
                var time=proc.TotalProcessorTime;
                await Task.Delay(3000);
                proc.Refresh();
                Console.WriteLine($"Reposo tras inicio · CPUms en 3s={(proc.TotalProcessorTime-time).TotalMilliseconds:F1}");
                Check(!appeared && Get<System.Windows.Controls.StackPanel>("Body").Children.Count==0,"sin interfaz oculta");
                Call("Open");await Idle();
                Check(win.IsVisible && captures==1 && Get<System.Windows.Controls.StackPanel>("Body").Children.Count>0,"abrir una vez desde la bandeja");
                Check(bus.Written==0 && bus.GpuWrites==0,"sin escrituras al arrancar");
            }
            catch(Exception ex){failure=ex;}
            finally{win.Close();}
        };
        new System.Windows.Interop.WindowInteropHelper(win).EnsureHandle();
        app.Run();
        if(failure!=null)throw failure;
    }

    static async Task Perf(string data)
    {
        using var proc=Process.GetCurrentProcess();
        void Measure(string name,int count,Action work)
        {
            work();
            proc.Refresh();
            var cpu=proc.TotalProcessorTime;
            var watch=Stopwatch.StartNew();
            long start=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<count;i++)work();
            long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
            watch.Stop();proc.Refresh();
            Console.WriteLine($"{name}: n={count}, ms/op={watch.Elapsed.TotalMilliseconds/count:F3}, CPUms={(proc.TotalProcessorTime-cpu).TotalMilliseconds:F1}, bytes/op={bytes/count}");
        }
        Console.WriteLine(typeof(Shell).Assembly.GetName().Version);
        var display=new Display("LEN66AA-PRUEBA","LEN66AA","Y25-25","DisplayPort","1920 × 1080","SIMULADO","TEST",true,"TEST");
        var bus=new Fake();
        var api=new MonitorService(_=>bus,bus);
        win=new Shell(api,()=>[display],data){WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,ShowInTaskbar=false,ShowActivated=false};
        win.Show();await Idle();
        var prefs=Get<Preferences>("prefs");
        prefs.Motion=false;
        var original=prefs.Profiles.Single(p=>p.Name.StartsWith("Original"));
        original.Values.Remove(20);original.Values.Remove(249);
        while(prefs.Profiles.Count<12)prefs.Profiles.Add(original.Copy());
        var snapshot=Get<Snapshot>("snap");
        Call("Navigate",0);await Idle();
        proc.Refresh();
        Console.WriteLine($"Inicio WPF simulado: MiB={proc.WorkingSet64/1048576d:F1}, privados={proc.PrivateMemorySize64/1048576d:F1}");
        var time=proc.TotalProcessorTime;
        await Task.Delay(3000);
        proc.Refresh();
        Console.WriteLine($"CPUms en reposo 3 s={(proc.TotalProcessorTime-time).TotalMilliseconds:F1}");
        Measure("Validar 12 perfiles DDC",500,()=>{foreach(var p in prefs.Profiles)if(p.Conflict(snapshot)!=null)throw new Exception();});
        Measure("Redibujar inicio",20,()=>{Call("Draw");win.UpdateLayout();});
        Measure("Bandeja",40,()=>Call("UpdateTray"));
        win.Hide();await Idle();
        Measure("Cambio oculto",40,()=>{Call("Draw");Call("UpdateTray");});
        win.Close();
        var screen=Displays.List().FirstOrDefault(x=>x.IsInternal && x.Gpu=="AMD");
        if(screen!=null){
            var monitor=new MonitorService();
            var state=monitor.Capture(screen);
            Console.WriteLine($"Solo lectura: {screen.Model} · {screen.Gpu} · SDR={screen.Sdr} · colores={string.Join(",",state.Colors.Keys)} · GPU={state.Vibrance?.Percent} · brillo={state.Panel?.Percent}");
            Measure("Leer pantalla AMD",8,()=>{
                var s=monitor.Capture(screen);
                if(s.Colors.Count!=state.Colors.Count || s.Vibrance?.Percent!=state.Vibrance?.Percent)throw new Exception("Lectura distinta");
            });
        }
    }
}
