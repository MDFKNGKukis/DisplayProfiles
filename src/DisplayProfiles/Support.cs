using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DisplayProfiles.Updates;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public partial class Shell
{
    const int UpdatePage=5;
    bool checkedOnStartup;
    GitHubReleases? releases;
    Release? available;
    CancellationTokenSource? updateRequest;
    string updateResult=Lang.Tr("Updates are checked once at startup. Installation requires your confirmation.");
    string updateColor=Muted;

    void LoadRepository()
    {
        if(GitHubReleases.BuiltIn() is string repo)releases=new GitHubReleases(repo);
        else updateResult=Lang.Tr("This build has no repository configured.");
    }

    void OpenProject()
    {
        if(releases==null)return;
        try{using var browser=Process.Start(new ProcessStartInfo(releases.Project){UseShellExecute=true});}
        catch(Exception ex) when(ex is Win32Exception or InvalidOperationException or IOException){
            Warn(Lang.Tr("Could not open the browser. ")+releases.Project);
        }
    }

    void Support()
    {
        bool loading=updateRequest!=null;
        var check=Btn(Lang.Tr("Check for updates"),()=>StartUpdate(false));
        check.IsEnabled=!loading && releases!=null;
        var current=Stack(Text("Display Profiles",18,White,true,3),
            Text(Lang.Format($"Version {GitHubReleases.Label(GitHubReleases.Current)}   ·   Windows x64"),13,Muted));
        var box=Stack(Row(current,check),Divider(),Text(updateResult,13,updateColor));
        if(available is {Download:not null} next && !loading){
            var install=Btn(Lang.Tr("Update and restart"),()=>StartUpdate(true),true);
            install.HorizontalAlignment=HorizontalAlignment.Left;
            install.Margin=new(0,12,0,0);
            box.Children.Add(install);
        }
        if(releases?.PrivateAccess==true)
            box.Children.Add(Text(Lang.Tr("Private releases via GitHub CLI on this PC"),12,Muted));
        Add(Subtitle(Lang.Tr("Updates")),Card(box));
        var project=Btn(Lang.Tr("Open on GitHub"),OpenProject,false,"\uE8A7");
        project.IsEnabled=releases!=null;
        project.ToolTip=releases?.Project;
        AutomationProperties.SetName(project,Lang.Tr("Open on GitHub"));
        Add(Subtitle(Lang.Tr("GitHub project")),Card(Row(Stack(
            Text(releases?.Project["https://github.com/".Length..]??Lang.Tr("Repository pending"),15,White,true,4),
            Text(Lang.Tr("Browse the source code, release notes and reported issues."),13,Muted)),project)));
        Donations();
    }

    void UpdateStatus(string message,string color=Muted)
    {
        updateResult=message;updateColor=color;
        if(page==UpdatePage && !editing && !closed)Draw();
    }
    void CheckUpdatesOnce()
    {
        if(checkedOnStartup || closed)return;
        checkedOnStartup=true;
        StartUpdate(false);
    }

    async void StartUpdate(bool install)
    {
        if(updateRequest!=null || releases==null || closed)return;
        if(install && (busy || editing || suspended))return;
        var release=available;
        if(install){
            if(release?.Download==null)return;
            if(lastAutomatic!=null || compareA!=null){
                Warn(Lang.Tr("Wait for the active rule or diagnostics to finish before updating."));return;
            }
            if(MessageBox.Show(this,Lang.Format($"Download version {GitHubReleases.Label(release.Version)} from {releases.Project}?\n\nThe app will verify the signature and restart. Your profiles will be kept."),
                Lang.Tr("Update Display Profiles"),MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        }
        using var token=updateRequest=new CancellationTokenSource(TimeSpan.FromSeconds(install?60:12));
        try{
            if(!install){
                UpdateStatus(Lang.Tr("Checking GitHub for a stable release…"));
                var latest=await releases.Check(token.Token);
                if(closed)return;
                token.Token.ThrowIfCancellationRequested();
                // Keep the last confirmed result through network errors. Full-only releases
                // also light up the navigation, but cannot use the compact installer.
                available=latest.Version>GitHubReleases.Current?latest:null;
                RefreshNav();
                if(available==null)
                    UpdateStatus(Lang.Tr("You're up to date."),Green);
                else if(latest.Download==null)
                    UpdateStatus(Lang.Format($"Version {GitHubReleases.Label(latest.Version)} is available only as a full portable download on GitHub."),Yellow);
                else{
                    UpdateStatus(Lang.Format($"Version {GitHubReleases.Label(latest.Version)} available   ·   {Math.Ceiling(latest.Size/1024d):N0} KB. Your installed .NET runtime will be reused."),Green);
                }
                return;
            }
            string root=AppContext.BaseDirectory;
            string helper=Path.Combine(root,Package.Helper);
            if(!File.Exists(helper))throw new InvalidDataException(Lang.Tr("Updater missing. Extract the entire portable build to a folder."));
            UpdateStatus(Lang.Tr("Downloading and verifying the signature…"));
            byte[] bytes=await releases.Download(release!,Package.Runtime(root),token.Token);
            token.Token.ThrowIfCancellationRequested();
            if(closed || exitPending || page!=UpdatePage || editing || busy || suspended || lastAutomatic!=null || compareA!=null || !IsVisible){
                UpdateStatus(Lang.Tr("Restart canceled. You can try again here."),Yellow);return;
            }
            string path=Path.Combine(root,Package.Staged);
            string temp=path+"."+Guid.NewGuid().ToString("N");
            try{File.WriteAllBytes(temp,bytes);File.Move(temp,path,true);}
            finally{if(File.Exists(temp))File.Delete(temp);}
            using var installer=Process.Start(new ProcessStartInfo(helper){UseShellExecute=false,WorkingDirectory=root,
                ArgumentList={"--install",Environment.ProcessId.ToString(),release!.Version.ToString(3)}});
            if(installer==null)throw new IOException(Lang.Tr("Could not start the updater."));
            CloseConfirmed();
        }
        catch(OperationCanceledException){UpdateStatus(Lang.Tr("The request was canceled or timed out."),Yellow);}
        catch(InvalidDataException e){UpdateStatus(e.Message,Yellow);}
        catch(UnauthorizedAccessException){UpdateStatus(Lang.Tr("This folder is read only. Move the portable app to a writable folder in your user account."),Yellow);}
        catch(Exception){UpdateStatus(Lang.Tr("Could not complete the operation. Check your connection and try again."),Yellow);}
        finally{
            updateRequest=null;
            if(page==UpdatePage && !closed && !editing)Draw();
        }
    }
}
