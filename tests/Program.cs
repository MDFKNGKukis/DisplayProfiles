using System;
using System.Globalization;
using System.Threading.Tasks;
using DisplayProfiles;
internal static class Runner
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            // Force the test UI language independently of the test machine's Windows settings.
            foreach(var id in new[]{"en-US","es-CL","es-ES","de-DE"})
            {
                CultureInfo.CurrentUICulture=new CultureInfo(id);
                bool es=id.StartsWith("es");
                if(Lang.Tr("Update")!=(es?"Actualizar":"Update") ||
                   Lang.Format($"Return to {"Mi perfil"}")!=(es?"Volver a Mi perfil":"Return to Mi perfil"))
                    throw new Exception("Display language selection failed.");
            }
            CultureInfo.DefaultThreadCurrentUICulture=CultureInfo.CurrentUICulture=
                new CultureInfo(args is ["--english"] ? "en-US" : "es-CL");
            if(args is ["--updates"]){UiTests.Run(updates:true);return 0;}
            if(args is ["--rules-ui"]){UiTests.Run(rules:true);return 0;}
            if(args is ["--private-release"]){ReleaseChecks.PrivateRelease().GetAwaiter().GetResult();return 0;}
            if(args is ["--english"]){UiTests.Run(true);return 0;}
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
            PresetsChecks.Run();
            AutomationChecks.Run();
            Console.WriteLine("OK · Registro nativo de atajos, conflictos, detección del runner y reglas.");
            if(args.Length>0 && args[0]=="--ui") UiTests.Run();
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
