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
    GitHubReleases? releases;
    Release? available;
    CancellationTokenSource? updateRequest;
    string updateResult="Se consultan las versiones estables solo cuando lo solicitas.";
    string updateColor=Muted;

    void LoadRepository()
    {
        if(GitHubReleases.BuiltIn() is string repo)releases=new GitHubReleases(repo);
        else updateResult="La distribución aún no tiene un repositorio configurado.";
    }

    void OpenProject()
    {
        if(releases==null)return;
        try{using var browser=Process.Start(new ProcessStartInfo(releases.Project){UseShellExecute=true});}
        catch(Exception ex) when(ex is Win32Exception or InvalidOperationException or IOException){
            Warn("No se pudo abrir el navegador. "+releases.Project);
        }
    }

    void Support()
    {
        bool loading=updateRequest!=null;
        var check=Btn("Buscar actualizaciones",()=>StartUpdate(false));
        check.IsEnabled=!loading && releases!=null;
        var current=Stack(Text("Display Profiles",18,White,true,3),
            Text($"Versión {GitHubReleases.Current}   ·   Windows x64",13,Muted));
        var box=Stack(Row(current,check),Divider(),Text(updateResult,13,updateColor));
        if(available is {Download:not null} next && !loading){
            var install=Btn("Actualizar y reiniciar",()=>StartUpdate(true),true);
            install.HorizontalAlignment=HorizontalAlignment.Left;
            install.Margin=new(0,12,0,0);
            box.Children.Add(install);
        }
        Add(Subtitle("Actualizaciones"),Card(box));
        var project=Btn("Abrir en GitHub",OpenProject,false,"\uE8A7");
        project.IsEnabled=releases!=null;
        project.ToolTip=releases?.Project;
        AutomationProperties.SetName(project,"Abrir en GitHub");
        Add(Subtitle("Proyecto en GitHub"),Card(Row(Stack(
            Text(releases?.Project["https://github.com/".Length..]??"Repositorio pendiente",15,White,true,4),
            Text("Consulta el código, las novedades y los errores reportados.",13,Muted)),project)));
        Donations();
    }

    void UpdateStatus(string message,string color=Muted)
    {
        updateResult=message;updateColor=color;
        if(page==5 && !editing && !closed)Draw();
    }
    async void StartUpdate(bool install)
    {
        if(updateRequest!=null || releases==null || busy || editing || suspended || closed)return;
        var release=available;
        if(install){
            if(release?.Download==null)return;
            if(lastAutomatic!=null || compareA!=null){
                Warn("Finaliza la regla activa o el diagnóstico antes de actualizar.");return;
            }
            if(MessageBox.Show(this,$"Se descargará la versión {release.Version} de {releases.Project}.\n\nLa app comprobará la firma, se cerrará y volverá a abrirse. Se conservarán tus perfiles. ¿Continuar?",
                "Actualizar Display Profiles",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        }
        using var token=updateRequest=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try{
            if(!install){
                available=null;
                UpdateStatus("Buscando una versión estable en GitHub…");
                var latest=await releases.Check(token.Token);
                if(latest.Version<=GitHubReleases.Current)
                    UpdateStatus("Tienes la versión más reciente.",Green);
                else if(latest.Download==null)
                    UpdateStatus($"La versión {latest.Version} solo está disponible como portable completo en GitHub.",Yellow);
                else{
                    available=latest;
                    UpdateStatus($"Versión {latest.Version} disponible   ·   {Math.Ceiling(latest.Size/1024d):N0} KB. Se reutilizará el entorno .NET instalado.",Green);
                }
                return;
            }
            string root=AppContext.BaseDirectory;
            string helper=Path.Combine(root,Package.Helper);
            if(!File.Exists(helper))throw new InvalidDataException("Falta el actualizador. Extrae el portable completo en una carpeta.");
            UpdateStatus("Descargando y comprobando la firma…");
            byte[] bytes=await releases.Download(release!,Package.Runtime(root),token.Token);
            token.Token.ThrowIfCancellationRequested();
            if(closed || page!=5 || editing || busy || suspended || lastAutomatic!=null || compareA!=null || !IsVisible){
                UpdateStatus("Se canceló el reinicio. Puedes volver a intentarlo desde esta sección.",Yellow);return;
            }
            string path=Path.Combine(root,Package.Staged);
            string temp=path+"."+Guid.NewGuid().ToString("N");
            try{File.WriteAllBytes(temp,bytes);File.Move(temp,path,true);}
            finally{if(File.Exists(temp))File.Delete(temp);}
            using var installer=Process.Start(new ProcessStartInfo(helper){UseShellExecute=false,WorkingDirectory=root,
                ArgumentList={"--install",Environment.ProcessId.ToString(),release!.Version.ToString(3)}});
            if(installer==null)throw new IOException("No se pudo abrir el actualizador.");
            Close();
        }
        catch(OperationCanceledException){UpdateStatus("La consulta se canceló o agotó el tiempo de espera.",Yellow);}
        catch(InvalidDataException e){UpdateStatus(e.Message,Yellow);}
        catch(UnauthorizedAccessException){UpdateStatus("La carpeta no permite escribir. Mueve el portable a una carpeta de tu usuario.",Yellow);}
        catch(Exception){UpdateStatus("No se pudo completar la operación. Comprueba la conexión y vuelve a intentarlo.",Yellow);}
        finally{
            updateRequest=null;
            if(page==5 && !closed && !editing)Draw();
        }
    }
}
