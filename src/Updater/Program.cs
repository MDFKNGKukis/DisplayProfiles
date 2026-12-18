using DisplayProfiles;
using System.Diagnostics;
using DisplayProfiles.Updates;

internal static class Installer
{
    static readonly string Root=AppContext.BaseDirectory;
    static readonly string App=Path.Combine(Root,"DisplayProfiles.exe");

    static bool VerifyStart(Version version)
    {
        using var probe=Process.Start(new ProcessStartInfo(App){
            UseShellExecute=false,WorkingDirectory=Root,ArgumentList={"--verify-build",version.ToString(3)}});
        return probe!=null && probe.WaitForExit(15000) && probe.ExitCode==0;
    }

    static void Replace(Package.Verified package)
    {
        string backup=Path.Combine(Root,".previous-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(backup);
        var installed=new Stack<string>();
        try{
            foreach(var name in Package.Files){
                var destination=Path.Combine(Root,name);
                if((File.GetAttributes(destination)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException(Lang.Tr("The installation contains file links."));
                File.WriteAllBytes(Path.Combine(backup,name+".new"),package.Files[name]);
            }
            foreach(var name in Package.Files){
                File.Replace(Path.Combine(backup,name+".new"),Path.Combine(Root,name),Path.Combine(backup,name));
                installed.Push(name);
            }
            if(Package.Installed(Root)!=package.Version || !VerifyStart(package.Version))
                throw new IOException(Lang.Tr("Startup check failed."));
        }
        catch{
            bool restored=true;
            foreach(var name in installed){
                try{File.Replace(Path.Combine(backup,name),Path.Combine(Root,name),null);}
                catch{restored=false;}
            }
            if(!restored)throw new IOException(Lang.Tr("Could not recover the entire installation. Check ")+backup);
            throw new IOException(Lang.Tr("The update could not be installed. Your previous version was kept."));
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if(args.Length!=3 || args[0] is not ("--install" or "--test-install") ||
           !int.TryParse(args[1],out int pid) || Package.ParseVersion(args[2]) is not Version next)return 2;
        bool test=args[0]=="--test-install";
        string staged=Path.Combine(Root,Package.Staged);
        try{
            if(!test){
                try{
                    using var parent=Process.GetProcessById(pid);
                    if(!parent.WaitForExit(45000))throw new IOException(Lang.Tr("Close Display Profiles and try again."));
                }
                catch(ArgumentException){} // The parent already exited.
            }
            using(var gate=new Mutex(false,test?@"Local\DisplayProfiles.TestInstaller.v1":@"Local\DisplayProfiles.UI.v1")){
                try{if(!gate.WaitOne(3000))throw new IOException(Lang.Tr("Another instance of Display Profiles is running."));}
                catch(AbandonedMutexException){}
                try{
                    var info=new FileInfo(staged);
                    if(!info.Exists || info.Length>Package.MaxBytes || (info.Attributes&FileAttributes.ReparsePoint)!=0)
                        throw new InvalidDataException(Lang.Tr("Invalid package."));
                    var bundle=Package.Verify(File.ReadAllBytes(staged),Package.Installed(Root),next,Package.Runtime(Root),Package.PublicKey());
                    Replace(bundle);
                    try{File.Delete(staged);}catch(IOException){}
                }
                finally{gate.ReleaseMutex();}
            }
            if(!test)Process.Start(new ProcessStartInfo(App){UseShellExecute=false,WorkingDirectory=Root});
            return 0;
        }
        catch(Exception ex){
            if(!test)MessageBox.Show(ex.Message,Lang.Tr("Display Profiles update"),MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 1;
        }
    }
}
