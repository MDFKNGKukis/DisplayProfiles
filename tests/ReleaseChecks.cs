using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DisplayProfiles.Updates;

internal static class ReleaseChecks
{
    sealed class Mock(Func<Uri,HttpResponseMessage> reply):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken token)
            =>Task.FromResult(reply(r.RequestUri!));
    }
    static void Check(bool b){if(!b)throw new Exception("Error en el flujo de actualizaciones.");}
    static async Task Reject(Func<Task> job)
    {
        try{await job();}
        catch(InvalidDataException){return;}
        throw new Exception("Se aceptó una actualización no válida.");
    }

    // Explicit, opt-in integration check. Never run as part of the offline tests.
    internal static async Task PrivateRelease()
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        string repo=GitHubReleases.BuiltIn()!;
        var github=new GitHubReleases(repo);
        Check(github.PrivateAccess && !new GitHubReleases("Owner/Other").PrivateAccess);
        var release=await github.Check(timeout.Token);
        Check(release.AssetId is >0);
        var zip=await GitHubCli.ForRepository(repo)!.Read(release.AssetId,release.Size,timeout.Token);
        Check(zip.Length==release.Size);
        var verified=Package.Verify(zip,new Version(0,9,0),release.Version,
            Package.Runtime(Path.Combine("dist","portable")),Package.PublicKey());
        Console.WriteLine($"OK · Private GitHub release {release.Tag} · verified {verified.Files.Count} signed files. No installation.");
    }

    internal static async Task Run()
    {
        const string repo="Owner/DisplayProfiles",tag="v100.0.0";
        string prefix="https://github.com/"+repo+"/releases/download/"+tag+"/";
        Check(GitHubReleases.Repository("https://github.com/"+repo)==repo);
        Check(GitHubReleases.Repository("https://evil.org/"+repo)==null);
        Check(GitHubReleases.Repository("../repo")==null);
        Check(Package.ParseVersion("1.2.3-alpha")==null && Package.ParseVersion("2.0")==null);
        Check(GitHubReleases.ParseTag("v1.0")==new Version(1,0,0));
        Check(GitHubReleases.ParseTag("v1.0.0")==new Version(1,0,0));
        Check(GitHubReleases.ParseTag("v1.0.1")>GitHubReleases.ParseTag("v1.0"));
        Check(GitHubReleases.ParseTag("v1.1")>GitHubReleases.ParseTag("v1.0.9"));
        Check(GitHubReleases.ParseTag("v1.00")==null && GitHubReleases.ParseTag("v1.0-beta")==null);
        Check(GitHubReleases.ParseTag("v1.0.0.0")==null && GitHubReleases.ParseTag("v1.0 ")==null);
        Check(GitHubReleases.Label(new Version(1,0,0))=="1.0");
        Check(GitHubReleases.Label(new Version(1,0,1))=="1.0.1");
        string asset=prefix+Package.Asset;
        string next="https://ejemplo.org/file";
        bool pre=false,missing=false;
        var code=HttpStatusCode.OK;
        using var http=new HttpClient(new Mock(url=>{
            if(url.Host=="api.github.com"){
                Check(url.AbsolutePath=="/repos/"+repo+"/releases/latest");
                var msg=new{tag_name=tag,draft=false,prerelease=pre,assets=new[]{new{
                    name=missing?"Portable.zip":Package.Asset,size=12345,browser_download_url=asset,digest="sha256:0000"}}};
                return new(code){Content=new StringContent(JsonSerializer.Serialize(msg))};
            }
            if(url.Host=="release-assets.githubusercontent.com")return new(HttpStatusCode.OK){Content=new ByteArrayContent(new byte[12345])};
            Check(url.AbsoluteUri==asset);
            return new(HttpStatusCode.Redirect){Headers={Location=new Uri(next)}};
        }));
        var github=new GitHubReleases(repo,http);
        var found=await github.Check(default);
        Check(found.Version==new Version(100,0,0) && found.Size==12345 && found.Download?.AbsoluteUri==asset);
        await Reject(()=>github.Download(found,"runtime",default));
        next="https://release-assets.githubusercontent.com/package";
        await Reject(()=>github.Download(found,"runtime",default));
        asset="https://ejemplo.org/package";
        await Reject(()=>github.Check(default));
        asset=prefix+Package.Asset;pre=true;
        await Reject(()=>github.Check(default));
        pre=false;missing=true;
        Check((await github.Check(default)).Download==null);
        code=HttpStatusCode.NotFound;
        await Reject(()=>github.Check(default));
        code=HttpStatusCode.Forbidden;
        await Reject(()=>github.Check(default));
        Console.WriteLine("OK · GitHub simulado, versión estable, repositorio privado, redirecciones y descarga inválida.");
    }
}
