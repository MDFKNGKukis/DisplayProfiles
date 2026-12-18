#requires -Version 5.1
param([Parameter(Mandatory=$true)][string]$Portable,[Parameter(Mandatory=$true)][string]$Output)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Security
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$project=Split-Path -Parent $PSScriptRoot
$root=(Resolve-Path -LiteralPath $Portable).Path
$private=Join-Path $env:LOCALAPPDATA 'DisplayProfiles-Publisher\DisplayProfiles.key'
$expected=[IO.File]::ReadAllText((Join-Path $project 'UpdateKey.txt')).Trim()
$manifest=[ordered]@{
    Version=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $root 'DisplayProfiles.dll')).Version.ToString(3)
    Runtime=(Get-FileHash -LiteralPath (Join-Path $root 'DisplayProfiles.runtimeconfig.json') -Algorithm SHA256).Hash
    Sha256=[ordered]@{}
}
foreach($name in 'Core.dll','DisplayProfiles.deps.json','DisplayProfiles.dll','DisplayProfiles.exe'){
    $manifest.Sha256[$name]=(Get-FileHash -LiteralPath (Join-Path $root $name) -Algorithm SHA256).Hash
}
$json=[Text.Encoding]::UTF8.GetBytes(($manifest | ConvertTo-Json -Depth 4 -Compress))
if(!(Test-Path -LiteralPath $private)){throw 'Missing local signing key. Use the original Windows account.'}
$secret=[Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($private),$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
try{
    $key=[Security.Cryptography.CngKey]::Import($secret,[Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob)
    $signer=[Security.Cryptography.ECDsaCng]::new($key)
    $pub=[Convert]::ToBase64String($key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob))
    if($pub -cne $expected){throw 'Signing keys do not match.'}
    $sig=$signer.SignData($json,[Security.Cryptography.HashAlgorithmName]::SHA256)
}finally{
    [Array]::Clear($secret,0,$secret.Length)
    if($signer){$signer.Dispose()}
    if($key){$key.Dispose()}
}
$zip=[IO.Compression.ZipFile]::Open([IO.Path]::GetFullPath($Output),[IO.Compression.ZipArchiveMode]::Create)
try{
    foreach($name in $manifest.Sha256.Keys){
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $root $name),$name) | Out-Null
    }
    foreach($entry in @{'manifest.json'=$json;'manifest.sig'=$sig}.GetEnumerator()){
        $stream=$zip.CreateEntry($entry.Key).Open()
        try{$stream.Write($entry.Value,0,$entry.Value.Length)}finally{$stream.Dispose()}
    }
}finally{$zip.Dispose()}
Write-Output "Signed update $($manifest.Version)"
