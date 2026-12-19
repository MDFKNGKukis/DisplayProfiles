using System;
using System.Windows;
using System.Threading;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DisplayProfiles;

public class Preferences
{
    public string Monitor {get;set;}="";
    public string DefaultId {get;set;}="";
    public bool Auto {get;set;}=true;
    public bool Tray {get;set;}=true;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool SkipExitWarning {get;set;}
    public bool Notifications {get;set;}
    public bool Smooth {get;set;}=true;
    public int ThemeIndex {get;set;}=Ui.DefaultThemeIndex;
    public int AccentIndex {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomAccent {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomBackground {get;set;}
    public int ScrollSpeed {get;set;}=1;
    public bool Motion {get;set;}=true;
    public bool Compact {get;set;}
    public List<Profile> Profiles {get;set;}=[];
    public List<string> PresetDisplays {get;set;}=[];
    public List<AppRule> Rules {get;set;}=[];
    public List<HotkeyBinding> Keys {get;set;}=[];
    public void Validate()
    {
        foreach(var p in Profiles) p.Validate();
        if(Profiles.Select(p=>p.Id).Distinct().Count()!=Profiles.Count || Keys.Any(k=>k==null) || Rules.Any(r=>r==null))
            throw new InvalidDataException(Lang.Tr("Incomplete preferences."));
    }
}

public static class Program
{
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern nint FindWindow(string? cls,string name);
    [DllImport("user32")] static extern bool PostMessage(nint hwnd,int msg,nint w,nint l);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string message);
    internal static readonly int ActivateMessage=RegisterWindowMessage("DisplayProfiles.UI.Reopen.v1");
    public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DisplayProfiles");
    public static void Log(string message,string? storage=null)
    {
        try
        {
            var path=Path.Combine(storage??Root,"eventos.log");
            if(storage!=null && !string.Equals(storage,Root,StringComparison.OrdinalIgnoreCase)) message=Lang.Tr("[SIMULATED] ")+message;
            if(File.Exists(path) && new FileInfo(path).Length>400_000) File.Move(path,path+".1",true);
            File.AppendAllText(path,$"{DateTimeOffset.Now:o}  {message}\r\n");
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
    [STAThread]
    public static void Main(string[] args)
    {
        if(args is ["--verify-build",var expected]){
            // Smoke test the new assemblies without starting a session or touching hardware.
            var core=typeof(MonitorService).Assembly.GetName().Version!;
            Environment.ExitCode=Updates.GitHubReleases.Current.ToString()==expected &&
                core.ToString(3)==expected && Updates.Package.PublicKey().Length>0 ? 0:1;
            return;
        }
        using var mutex=new Mutex(true,@"Local\DisplayProfiles.UI.v1",out var first);
        if(!first)
        {
            var h=FindWindow(null,"Display Profiles");
            if(h!=0 && ActivateMessage!=0) PostMessage(h,ActivateMessage,0,0);
            return;
        }
        try
        {
            Directory.CreateDirectory(Root);
            // Interfaz estática. Evita reservar un contexto 3D de la GPU del juego.
            System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
            var app=new Application();
            app.DispatcherUnhandledException+=(_,e)=>{
                Log(e.Exception.ToString());
                MessageBox.Show(e.Exception.Message,"Display Profiles",MessageBoxButton.OK,MessageBoxImage.Warning);
                e.Handled=true;
            };
            var hidden=args.Contains("--tray");
            var window=new Shell(hidden);
            if(hidden)
            {
                // Register hotkeys and the tray icon without showing or laying out a window.
                new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
                app.Run();
            }
            else app.Run(window);
        }
        catch(Exception ex)
        {
            Log(ex.ToString());
            MessageBox.Show(ex.Message,"Display Profiles",MessageBoxButton.OK,MessageBoxImage.Error);
        }
    }
}
