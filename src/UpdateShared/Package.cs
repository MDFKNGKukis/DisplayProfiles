using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace DisplayProfiles.Updates;

internal static class Package
{
    internal const int MaxBytes=8*1024*1024;
    internal const string Staged=".DisplayProfiles-update.zip";
    internal const string Asset="DisplayProfiles-Update-win-x64.zip";
    internal const string Helper="DisplayProfiles.Updater.exe";
    internal static readonly string[] Files=["Core.dll","DisplayProfiles.deps.json","DisplayProfiles.dll","DisplayProfiles.exe"];
    internal sealed record Manifest(string Version,string Runtime,Dictionary<string,string> Sha256);
    internal sealed record Verified(Version Version,Dictionary<string,byte[]> Files);

    internal static string PublicKey()
    {
        using var file=typeof(Package).Assembly.GetManifestResourceStream("DisplayProfiles.UpdateKey")!;
        using var reader=new StreamReader(file);
        return reader.ReadToEnd().Trim();
    }

    internal static Version? ParseVersion(string text)
    {
        if(!Version.TryParse(text,out var v) || v.Build<0 || v.Revision>=0 || v.ToString(3)!=text)return null;
        return v;
    }
    internal static string Runtime(string folder)=>Convert.ToHexString(SHA256.HashData(
        File.ReadAllBytes(Path.Combine(folder,"DisplayProfiles.runtimeconfig.json"))));

    // No paths from ZIP entries or the network are ever used for filesystem writes.
    static byte[] Read(ZipArchive zip,string name,int limit)
    {
        var entry=zip.GetEntry(name)??throw new InvalidDataException(Lang.Tr("Incomplete package."));
        if(entry.Length<1 || entry.Length>limit)throw new InvalidDataException(Lang.Tr("Invalid file size."));
        using var stream=entry.Open();
        var data=new byte[(int)entry.Length];
        stream.ReadExactly(data);
        if(stream.ReadByte()!=-1)throw new InvalidDataException(Lang.Tr("Unexpected file size."));
        return data;
    }
    internal static Verified Verify(byte[] data,Version current,Version expected,string runtime,string publicKey)
    {
        if(data.Length>MaxBytes)throw new InvalidDataException(Lang.Tr("Update too large."));
        using var zip=new ZipArchive(new MemoryStream(data),ZipArchiveMode.Read);
        if(zip.Entries.Count!=Files.Length+2)throw new InvalidDataException(Lang.Tr("Unexpected content."));
        var json=Read(zip,"manifest.json",8192);
        using var key=CngKey.Import(Convert.FromBase64String(publicKey),CngKeyBlobFormat.EccPublicBlob);
        using var signer=new ECDsaCng(key);
        if(!signer.VerifyData(json,Read(zip,"manifest.sig",128),HashAlgorithmName.SHA256))
            throw new InvalidDataException(Lang.Tr("Invalid package signature."));
        var manifest=JsonSerializer.Deserialize<Manifest>(json)??throw new InvalidDataException();
        if(ParseVersion(manifest.Version)!=expected || expected<=current)
            throw new InvalidDataException(Lang.Tr("The signed version does not match or is already installed."));
        if(runtime!=manifest.Runtime)
            throw new InvalidDataException(Lang.Tr("This version needs a different .NET runtime. Use the full portable download."));
        var contents=new Dictionary<string,byte[]>();
        foreach(string name in Files){
            var bytes=Read(zip,name,MaxBytes);
            if(manifest.Sha256==null || !manifest.Sha256.TryGetValue(name,out var hash) ||
                Convert.ToHexString(SHA256.HashData(bytes))!=hash)
                throw new InvalidDataException(Lang.Tr("A file does not match the release signature."));
            contents.Add(name,bytes);
        }
        return new(expected,contents);
    }

    internal static Version Installed(string root)=>Version.Parse(AssemblyName.GetAssemblyName(
        Path.Combine(root,"DisplayProfiles.dll")).Version!.ToString(3));
}
