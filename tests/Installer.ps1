#requires -Version 5.1
param([Parameter(Mandatory=$true)][string]$Old,[Parameter(Mandatory=$true)][string]$New,[Parameter(Mandatory=$true)][string]$Package)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$oldRoot=(Resolve-Path -LiteralPath $Old).Path
$newRoot=(Resolve-Path -LiteralPath $New).Path
$bundle=(Resolve-Path -LiteralPath $Package).Path
$version=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $newRoot 'DisplayProfiles.dll')).Version.ToString(3)
$work=Join-Path (Split-Path -Parent $PSScriptRoot) ('diagnostics\install-'+[Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($work)|Out-Null
Copy-Item -Path "$newRoot\*" -Destination $work -Recurse
$files=@('Core.dll','DisplayProfiles.deps.json','DisplayProfiles.dll','DisplayProfiles.exe')
foreach($name in $files){Copy-Item -LiteralPath (Join-Path $oldRoot $name) -Destination $work -Force}
$staged=Join-Path $work '.DisplayProfiles-update.zip'
function Test-DisplayProfilesFiles([string]$Reference){
    foreach($name in $files){
        if((Get-FileHash (Join-Path $Reference $name)).Hash -ne (Get-FileHash (Join-Path $work $name)).Hash){throw "Different $name"}
    }
}
function Invoke-DisplayProfilesTest([int]$Expected){
    $p=Start-Process -FilePath (Join-Path $work 'DisplayProfiles.Updater.exe') -ArgumentList @('--test-install','0',$version) -Wait -PassThru -WindowStyle Hidden
    if($p.ExitCode -ne $Expected){throw "Unexpected installer result $($p.ExitCode), expected $Expected"}
}
Copy-Item -LiteralPath $bundle -Destination $staged
$z=[IO.Compression.ZipFile]::Open($staged,'Update')
try{
    $z.GetEntry('manifest.sig').Delete()
    $s=$z.CreateEntry('manifest.sig').Open()
    try{$s.Write((New-Object byte[] 64),0,64)}finally{$s.Dispose()}
}finally{$z.Dispose()}
Invoke-DisplayProfilesTest 1
Test-DisplayProfilesFiles $oldRoot
Write-Output 'OK - Invalid signature rejected'
Copy-Item -LiteralPath $bundle -Destination $staged -Force
$lock=[IO.File]::Open((Join-Path $work 'DisplayProfiles.dll'),'Open','Read','Read')
try{Invoke-DisplayProfilesTest 1}finally{$lock.Dispose()}
Test-DisplayProfilesFiles $oldRoot
Write-Output 'OK - Rollback after locked DLL'
Invoke-DisplayProfilesTest 0
Test-DisplayProfilesFiles $newRoot
Write-Output "OK - Installed and verified $version"
Copy-Item -LiteralPath $bundle -Destination $staged
Invoke-DisplayProfilesTest 1
Test-DisplayProfilesFiles $newRoot
Write-Output 'OK - Same version rejected'
