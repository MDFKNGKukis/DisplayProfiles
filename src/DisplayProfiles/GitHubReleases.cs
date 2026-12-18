using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DisplayProfiles.Updates;

internal sealed record Release(Version Version,string Tag,Uri? Download,int Size,string? Digest);

internal sealed class GitHubReleases
{
    internal static readonly Version Current=Version.Parse(typeof(Shell).Assembly.GetName().Version!.ToString(3));
    static readonly HttpClient Network=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        {Timeout=TimeSpan.FromSeconds(30)};
    readonly HttpClient client;
    readonly string repo;
    internal string Project=>"https://github.com/"+repo;
    internal GitHubReleases(string name,HttpClient? testClient=null)
    {
        repo=Repository(name)??throw new ArgumentException("Repositorio no válido.");
        client=testClient??Network;
    }
    internal static string? Repository(string? input)
    {
        const string prefix="https://github.com/";
        string name=(input??"").Trim().TrimEnd('/');
        if(name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))name=name[prefix.Length..];
        return name.Length<=140 && Regex.IsMatch(name,@"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_][A-Za-z0-9_.-]{0,99}\z") &&
            !name.EndsWith(".git",StringComparison.OrdinalIgnoreCase)?name:null;
    }
    internal static string? BuiltIn()
    {
        using var file=typeof(Shell).Assembly.GetManifestResourceStream("DisplayProfiles.GitHub")!;
        using var reader=new StreamReader(file);
        return Repository(reader.ReadToEnd());
    }

    async Task<byte[]> Get(Uri address,int limit,bool asset,CancellationToken token)
    {
        for(int hops=0;hops<4;hops++){
            using var request=new HttpRequestMessage(HttpMethod.Get,address);
            request.Headers.UserAgent.ParseAdd("DisplayProfiles/"+Current);
            request.Headers.Accept.ParseAdd(asset?"application/octet-stream":"application/vnd.github+json");
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
            if(asset && (int)response.StatusCode is 301 or 302 or 303 or 307 or 308 &&
               response.Headers.Location is {IsAbsoluteUri:true} target && target.Scheme=="https" &&
               target.UserInfo=="" && target.IsDefaultPort &&
               target.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com"){
                address=target;
                continue;
            }
            if((int)response.StatusCode is >=300 and <400)
                throw new InvalidDataException("GitHub indicó un destino de descarga no permitido.");
            if(response.StatusCode==HttpStatusCode.NotFound)
                throw new InvalidDataException("No hay versiones públicas disponibles. Si el repositorio es privado, ábrelo en GitHub con tu cuenta.");
            if((int)response.StatusCode is 403 or 429)
                throw new InvalidDataException("GitHub ha limitado las consultas. Inténtalo más tarde.");
            if(response.StatusCode!=HttpStatusCode.OK)throw new HttpRequestException("GitHub no respondió correctamente.");
            if(response.Content.Headers.ContentLength>limit)throw new InvalidDataException("Descarga demasiado grande.");
            using var stream=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var output=new MemoryStream();
            byte[] buffer=new byte[32768];
            int count;
            while((count=await stream.ReadAsync(buffer,token).ConfigureAwait(false))>0){
                if(output.Length+count>limit)throw new InvalidDataException("Se excedió el límite de descarga.");
                output.Write(buffer,0,count);
            }
            return output.ToArray();
        }
        throw new InvalidDataException("No se pudo validar el destino de la descarga.");
    }
    internal async Task<Release> Check(CancellationToken token)
    {
        var data=await Get(new Uri($"https://api.github.com/repos/{repo}/releases/latest"),1024*1024,false,token).ConfigureAwait(false);
        using var doc=JsonDocument.Parse(data);
        var root=doc.RootElement;
        string tag=root.GetProperty("tag_name").GetString()??"";
        var version=Package.ParseVersion(tag.StartsWith('v')?tag[1..]:tag);
        if(version==null || root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("No se encontró una versión estable con etiqueta vX.Y.Z.");
        string expected=$"{Project}/releases/download/{tag}/{Package.Asset}";
        foreach(var item in root.GetProperty("assets").EnumerateArray()){
            if(item.GetProperty("name").GetString()!=Package.Asset)continue;
            int size=item.GetProperty("size").GetInt32();
            if(size is <=0 or >Package.MaxBytes || item.GetProperty("browser_download_url").GetString()!=expected)
                throw new InvalidDataException("El paquete no corresponde al repositorio seleccionado.");
            string? digest=item.TryGetProperty("digest",out var hash)?hash.GetString():null;
            return new(version,tag,new Uri(expected),size,digest);
        }
        return new(version,tag,null,0,null);
    }
    internal async Task<byte[]> Download(Release release,string runtime,CancellationToken token)
    {
        var address=release.Download??throw new InvalidDataException("Falta la actualización compacta.");
        if(address.AbsoluteUri!=$"{Project}/releases/download/{release.Tag}/{Package.Asset}" || release.Version<=Current)
            throw new InvalidDataException("Descarga no válida.");
        var data=await Get(address,release.Size,true,token).ConfigureAwait(false);
        if(data.Length!=release.Size || release.Digest!=null &&
            !string.Equals("sha256:"+Convert.ToHexString(SHA256.HashData(data)),release.Digest,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("La descarga no coincide con la publicada en GitHub.");
        Package.Verify(data,Current,release.Version,runtime,Package.PublicKey());
        return data;
    }
}
