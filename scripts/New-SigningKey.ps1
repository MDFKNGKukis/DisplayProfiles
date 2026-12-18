#requires -Version 5.1
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Security
$project=Split-Path -Parent $PSScriptRoot
$public=Join-Path $project 'UpdateKey.txt'
$folder=Join-Path $env:LOCALAPPDATA 'DisplayProfiles-Publisher'
$private=Join-Path $folder 'DisplayProfiles.key'
if((Test-Path -LiteralPath $public) -or (Test-Path -LiteralPath $private)){
    throw 'Key already exists. No files were changed.'
}
[IO.Directory]::CreateDirectory($folder) | Out-Null
$signer=[Security.Cryptography.ECDsaCng]::new(256)
try{
    $secret=$signer.Key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob)
    $sealed=[Security.Cryptography.ProtectedData]::Protect($secret,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
    [IO.File]::WriteAllBytes($private,$sealed)
    $published=$signer.Key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)
    [IO.File]::WriteAllText($public,[Convert]::ToBase64String($published))
}finally{
    if($secret){[Array]::Clear($secret,0,$secret.Length)}
    $signer.Dispose()
}
Write-Output 'Created a protected local key. Only UpdateKey.txt goes in the repository.'
