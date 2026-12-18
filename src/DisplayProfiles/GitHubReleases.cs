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

internal sealed record Release(Version Version,string Tag,Uri? Download,int Size,string? Digest,long? AssetId=null);

internal sealed class GitHubReleases
{
    internal static readonly Version Current=Version.Parse(typeof(Shell).Assembly.GetName().Version!.ToString(3));
    internal static string Label(Version version) => version.ToString(version.Build > 0 ? 3 : 2);

    // GitHub may use v1.0 or v1.0.1. Signed manifests always carry all three components.
    internal static Version? ParseTag(string tag)
    {
        string number=tag.StartsWith('v') ? tag[1..] : tag;
        if(!Version.TryParse(number,out var parsed))return null;
        if(parsed.Build < 0 && parsed.ToString(2)==number)number+=".0";
        return Package.ParseVersion(number);
    }

    static readonly HttpClient Network=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        {Timeout=TimeSpan.FromSeconds(30)};
    readonly HttpClient client;
    readonly string repo;
    readonly GitHubCli? cli;
    internal bool PrivateAccess=>cli!=null;
    internal string Project=>"https://github.com/"+repo;
    internal GitHubReleases(string name,HttpClient? testClient=null)
    {
        repo=Repository(name)??throw new ArgumentException(Lang.Tr("Invalid repository."));
        client=testClient??Network;
        if(testClient==null)cli=GitHubCli.ForRepository(repo);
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
                throw new InvalidDataException(Lang.Tr("GitHub returned a download destination that is not allowed."));
            if(response.StatusCode==HttpStatusCode.NotFound)
                throw new InvalidDataException(Lang.Tr("No public releases available. If the repository is private, sign in to GitHub and open the project there."));
            if((int)response.StatusCode is 403 or 429)
                throw new InvalidDataException(Lang.Tr("GitHub rate limit reached. Try again later."));
            if(response.StatusCode!=HttpStatusCode.OK)throw new HttpRequestException(Lang.Tr("GitHub returned an unexpected response."));
            if(response.Content.Headers.ContentLength>limit)throw new InvalidDataException(Lang.Tr("Download too large."));
            using var stream=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            return await ReadBounded(stream,limit,token).ConfigureAwait(false);
        }
        throw new InvalidDataException(Lang.Tr("Could not validate the download destination."));
    }
    internal static async Task<byte[]> ReadBounded(Stream stream,int limit,CancellationToken token)
    {
        using var output=new MemoryStream();
        byte[] buffer=new byte[32768];
        int count;
        while((count=await stream.ReadAsync(buffer,token).ConfigureAwait(false))>0){
            if(output.Length+count>limit)throw new InvalidDataException(Lang.Tr("Download limit exceeded."));
            output.Write(buffer,0,count);
        }
        return output.ToArray();
    }

    internal async Task<Release> Check(CancellationToken token)
    {
        const int limit=1024*1024;
        var data=cli!=null?await cli.Read(null,limit,token).ConfigureAwait(false)
            :await Get(new Uri($"https://api.github.com/repos/{repo}/releases/latest"),limit,false,token).ConfigureAwait(false);
        using var doc=JsonDocument.Parse(data);
        var root=doc.RootElement;
        string tag=root.GetProperty("tag_name").GetString()??"";
        var version=ParseTag(tag);
        if(version==null || root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException(Lang.Tr("No stable release with a vX.Y or vX.Y.Z tag was found."));
        string expected=$"{Project}/releases/download/{tag}/{Package.Asset}";
        foreach(var item in root.GetProperty("assets").EnumerateArray()){
            if(item.GetProperty("name").GetString()!=Package.Asset)continue;
            int size=item.GetProperty("size").GetInt32();
            if(size is <=0 or >Package.MaxBytes || item.GetProperty("browser_download_url").GetString()!=expected)
                throw new InvalidDataException(Lang.Tr("The package does not match the selected repository."));
            string? digest=item.TryGetProperty("digest",out var hash)?hash.GetString():null;
            long? id=cli!=null?item.GetProperty("id").GetInt64():null;
            if(id is <=0)throw new InvalidDataException(Lang.Tr("Invalid download."));
            return new(version,tag,new Uri(expected),size,digest,id);
        }
        return new(version,tag,null,0,null);
    }
    internal async Task<byte[]> Download(Release release,string runtime,CancellationToken token)
    {
        var address=release.Download??throw new InvalidDataException(Lang.Tr("The compact update is missing."));
        if(address.AbsoluteUri!=$"{Project}/releases/download/{release.Tag}/{Package.Asset}" || release.Version<=Current)
            throw new InvalidDataException(Lang.Tr("Invalid download."));
        var data=cli!=null && release.AssetId is >0
            ?await cli.Read(release.AssetId,release.Size,token).ConfigureAwait(false)
            :await Get(address,release.Size,true,token).ConfigureAwait(false);
        if(data.Length!=release.Size || release.Digest!=null &&
            !string.Equals("sha256:"+Convert.ToHexString(SHA256.HashData(data)),release.Digest,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Lang.Tr("The download does not match the GitHub release."));
        Package.Verify(data,Current,release.Version,runtime,Package.PublicKey());
        return data;
    }
}
