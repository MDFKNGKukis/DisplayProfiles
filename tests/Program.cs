using System;
using System.Threading.Tasks;
using DisplayProfiles;
internal static class Runner
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            // Proceso auxiliar de la prueba WPF. Fin explícito, EOF o plazo máximo.
            if(args is ["--automation-child"])
            {
                if(!Console.IsInputRedirected || !Console.IsOutputRedirected)return 2;
                Console.WriteLine("READY");
                Console.Out.Flush();
                string? command=Task.Run(Console.ReadLine).WaitAsync(TimeSpan.FromSeconds(45)).GetAwaiter().GetResult();
                return command=="STOP"?0:2;
            }
            if(args is ["--perf-tray"]){UiTests.TrayStartup();return 0;}
            if(args is ["--perf"]){UiTests.Run(perf:true);return 0;}
            if(args is ["--layouts"]){UiTests.Run(true);return 0;}
            ReleaseChecks.Run().GetAwaiter().GetResult();
            TransitionChecks.Run();
            CoreChecks.Run();
            VibranceChecks.Run();
            PanelChecks.Run();
            AutomationChecks.Run();
            Console.WriteLine("OK · Registro nativo de atajos, conflictos, detección del runner y reglas.");
            if(args.Length>0 && args[0]=="--ui") UiTests.Run();
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
