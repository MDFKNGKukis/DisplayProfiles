using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DisplayProfiles.Updates;

// Optional per-PC access for the private review. The app never reads a GitHub token.
internal sealed class GitHubCli
{
    readonly string executable, repo;
    readonly string? configuration;
    GitHubCli(string path,string name,string? config) => (executable,repo,configuration)=(path,name,config);

    internal static GitHubCli? ForRepository(string name)
    {
        if(name!=GitHubReleases.BuiltIn())return null;
        string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DisplayProfiles-Publisher");
        string exe=Path.Combine(folder,"cli","bin","gh.exe");
        var marker=new FileInfo(Path.Combine(folder,"private-updates.txt"));
        try{
            if(File.Exists(exe) && marker.Exists && marker.Length<=160 && File.ReadAllText(marker.FullName).Trim()==name)
            {
                // A packaged Windows app can keep the authorized CLI configuration
                // in its own data folder. Only the directory path is configured here.
                var setting=new FileInfo(Path.Combine(folder,"gh-config-dir.txt"));
                string? config=null;
                if(setting.Exists && setting.Length<=1024){
                    var local=File.ReadAllText(setting.FullName).Trim();
                    if(Path.IsPathFullyQualified(local) && !local.StartsWith(@"\\",StringComparison.Ordinal)
                        && Directory.Exists(local))config=local;
                }
                return new(exe,name,config);
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        return null;
    }

    internal Task<byte[]> Read(long? assetId,int limit,CancellationToken token)
    {
        if(assetId is <=0)throw new InvalidDataException(Lang.Tr("Invalid download."));
        return Task.Run(async ()=>{
            token.ThrowIfCancellationRequested();
            string path=assetId.HasValue?"assets/"+assetId.Value.ToString(CultureInfo.InvariantCulture):"latest";
            string accept=assetId.HasValue?"application/octet-stream":"application/vnd.github+json";
            var start=new ProcessStartInfo(executable){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(executable)!,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                ArgumentList={"api","--hostname","github.com","--method","GET","--header","Accept: "+accept,
                    $"repos/{repo}/releases/{path}"}
            };
            if(configuration!=null)start.Environment["GH_CONFIG_DIR"]=configuration;
            start.Environment["GH_PROMPT_DISABLED"]="1";
            start.Environment["GH_NO_UPDATE_NOTIFIER"]="1";
            start.Environment["GH_NO_EXTENSION_UPDATE_NOTIFIER"]="1";
            start.Environment.Remove("GH_TOKEN");
            start.Environment.Remove("GITHUB_TOKEN");
            start.Environment.Remove("GH_DEBUG");
            using var process=Process.Start(start)??throw new IOException();
            void Stop()
            {
                try{if(!process.HasExited)process.Kill();}
                catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
            }
            using var stopOnCancel=token.Register(Stop);
            try{
                process.StandardInput.Close();
                var errors=process.StandardError.BaseStream.CopyToAsync(Stream.Null,token);
                var data=await GitHubReleases.ReadBounded(process.StandardOutput.BaseStream,limit,token).ConfigureAwait(false);
                await process.WaitForExitAsync(token).ConfigureAwait(false);
                await errors.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(process.ExitCode!=0)throw new InvalidDataException(
                    Lang.Tr("GitHub CLI could not access this release. Check your connection and sign-in."));
                return data;
            }
            finally{Stop();}
        },token);
    }
}
