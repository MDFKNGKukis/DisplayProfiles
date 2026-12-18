#requires -Version 5.1
[CmdletBinding()]
param([switch]$Stage,[switch]$SignUpdate)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne 'Win32NT' -or ![Environment]::Is64BitOperatingSystem) {
    throw 'Se necesita Windows de 64 bits para compilar y probar la interfaz WPF.'
}

$root = Split-Path -Parent $PSScriptRoot
$tools = Join-Path $root 'tools'
$sdkRoot = Join-Path $tools 'dotnet'
if($env:DISPLAYPROFILES_LOCAL_SDK){$sdkRoot=$env:DISPLAYPROFILES_LOCAL_SDK}
$dotnet = Join-Path $sdkRoot 'dotnet.exe'
$output = if ($Stage) { Join-Path $tools 'staged-portable' } else { Join-Path $root 'dist/portable' }
$sdkVersion = '10.0.405'
$runtimeVersion = '10.0.16'
$sdkHash = '0f6f74b00a3a610520f722ae54ef00fdd5039df797eae23f42ed705a0d7d156759ca4aedbf888f5039d60d75e9a547e330e03e3f73a567a06c519fb09237c282'
$feed = 'https://api.nuget.org/v3/index.json'

function Save-DisplayProfilesDownload([string]$Uri, [string]$Target, [string]$ExpectedHash) {
    # Solo se reemplaza un archivo ausente y nunca se reutiliza una descarga parcial.
    $temp = "$Target.$([Guid]::NewGuid().ToString('N')).tmp"
    try {
        & curl.exe --fail --location --silent --show-error --retry 2 --proto '=https' --proto-redir '=https' --output $temp $Uri
        if ($LASTEXITCODE -ne 0) { throw "No se pudo descargar $Uri" }
        if ($ExpectedHash -and (Get-FileHash -LiteralPath $temp -Algorithm SHA512).Hash -ne $ExpectedHash) {
            throw 'La descarga del SDK no coincide con el SHA-512 fijado.'
        }
        [IO.File]::Move($temp, $Target)
    }
    finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    }
}

function Initialize-DisplayProfilesSdk {
    $metadata = Join-Path $tools 'dotnet10.json'
    $archive = Join-Path $tools 'sdk.zip'
    $uri = "https://builds.dotnet.microsoft.com/dotnet/Sdk/$sdkVersion/dotnet-sdk-$sdkVersion-win-x64.zip"
    if (!(Test-Path -LiteralPath $metadata)) {
        Save-DisplayProfilesDownload 'https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json' $metadata ''
    }
    $index = Get-Content -LiteralPath $metadata -Raw -Encoding UTF8 | ConvertFrom-Json
    $release = $index.releases | Where-Object { $_.'release-version' -eq $runtimeVersion } | Select-Object -First 1
    $sdk = $release.sdks | Where-Object { $_.version -eq $sdkVersion } | Select-Object -First 1
    $file = $sdk.files | Where-Object { $_.url -eq $uri } | Select-Object -First 1
    if (!$file -or $file.hash -ne $sdkHash) {
        throw "tools/dotnet10.json no coincide con los datos oficiales fijados para $sdkVersion."
    }
    if (!(Test-Path -LiteralPath $archive) -and !(Test-Path -LiteralPath $dotnet)) {
        Save-DisplayProfilesDownload $uri $archive $sdkHash
    }
    if ((Test-Path -LiteralPath $archive) -and (Get-FileHash -LiteralPath $archive -Algorithm SHA512).Hash -ne $sdkHash) {
        throw 'El SHA-512 del SDK local es incorrecto. Se conserva tools/sdk.zip para comprobarlo.'
    }
    if (!(Test-Path -LiteralPath $dotnet)) {
        if ((Test-Path -LiteralPath $sdkRoot) -and (Get-ChildItem -LiteralPath $sdkRoot -Force)) {
            throw 'tools/dotnet ya contiene archivos. Se conserva la copia incompleta.'
        }
        [IO.Directory]::CreateDirectory($sdkRoot) | Out-Null
        & tar.exe -xf $archive -C $sdkRoot
        if ($LASTEXITCODE -ne 0) { throw 'No se pudo extraer el SDK portable.' }
    }
    $actual = & $dotnet --version
    if ($LASTEXITCODE -ne 0 -or $actual -ne $sdkVersion) {
        throw "Se esperaba el SDK $sdkVersion en tools/dotnet."
    }
}

function Invoke-DisplayProfilesDotnet([string[]]$Parameters) {
    & $dotnet @Parameters
    if ($LASTEXITCODE -ne 0) { throw "Error de dotnet $($Parameters[0]) (salida $LASTEXITCODE)." }
}

function Copy-DisplayProfilesLicenses {
    $dest = Join-Path $output 'licencias'
    [IO.Directory]::CreateDirectory($dest) | Out-Null
    $core = Join-Path $env:NUGET_PACKAGES "microsoft.netcore.app.runtime.win-x64/$runtimeVersion"
    $desktop = Join-Path $env:NUGET_PACKAGES "microsoft.windowsdesktop.app.runtime.win-x64/$runtimeVersion"
    $files = [ordered]@{
        'Microsoft.NET-Library.txt' = Join-Path $sdkRoot 'LICENSE.txt'
        'Microsoft.NET-ThirdPartyNotices.txt' = Join-Path $sdkRoot 'ThirdPartyNotices.txt'
        'NETCore-LICENSE.txt' = Join-Path $core 'LICENSE.TXT'
        'NETCore-ThirdPartyNotices.txt' = Join-Path $core 'THIRD-PARTY-NOTICES.TXT'
        'WindowsDesktop-LICENSE.txt' = Join-Path $desktop 'LICENSE'
        'System.Management-ThirdPartyNotices.txt' = Join-Path $env:NUGET_PACKAGES "system.management/$runtimeVersion/THIRD-PARTY-NOTICES.TXT"
        'System.CodeDom-ThirdPartyNotices.txt' = Join-Path $env:NUGET_PACKAGES "system.codedom/$runtimeVersion/THIRD-PARTY-NOTICES.TXT"
        'Licencias.md' = Join-Path $root 'docs/Licencias.md'
    }
    foreach ($item in $files.GetEnumerator()) {
        Copy-Item -LiteralPath $item.Value -Destination (Join-Path $dest $item.Key) -Force
    }
}

# Las variables son locales al proceso y se restauran incluso si falla una prueba.
$settings = @{
    DOTNET_ROOT = $sdkRoot
    DOTNET_ROOT_X64 = $sdkRoot
    DOTNET_CLI_HOME = Join-Path $tools 'home'
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
    DOTNET_NOLOGO = '1'
    NUGET_PACKAGES = if($env:DISPLAYPROFILES_LOCAL_SDK -and $env:NUGET_PACKAGES){$env:NUGET_PACKAGES}else{Join-Path $tools 'nuget'}
    NUGET_HTTP_CACHE_PATH = Join-Path $tools 'nuget-http'
}
$previous = @{}
Push-Location -LiteralPath $root
try {
    [IO.Directory]::CreateDirectory($tools) | Out-Null
    foreach ($pair in $settings.GetEnumerator()) {
        $previous[$pair.Key] = [Environment]::GetEnvironmentVariable($pair.Key, 'Process')
        [Environment]::SetEnvironmentVariable($pair.Key, $pair.Value, 'Process')
    }
    if(!$env:DISPLAYPROFILES_LOCAL_SDK){Initialize-DisplayProfilesSdk}
    Invoke-DisplayProfilesDotnet @('build', 'DisplayProfiles.sln', '-c', 'Release', '--disable-build-servers', "-p:RestoreSources=$feed")
    Invoke-DisplayProfilesDotnet @('run', '--project', 'tests/Tests.csproj', '-c', 'Release', '--no-build')
    Invoke-DisplayProfilesDotnet @(
        'publish', 'src/DisplayProfiles/DisplayProfiles.csproj', '-c', 'Release',
        '-r', 'win-x64', '--self-contained', 'true', '--disable-build-servers', '-o', $output,
        "-p:RestoreSources=$feed", "-p:RuntimeFrameworkVersion=$runtimeVersion",
        '-p:PublishSingleFile=false',
        '-p:EnableCompressionInSingleFile=false', '-p:PublishTrimmed=false',
        '-p:DebugType=None', '-p:DebugSymbols=false'
    )
    $helper=Join-Path $tools 'updater'
    Invoke-DisplayProfilesDotnet @(
        'publish', 'src/Updater/Updater.csproj', '-c', 'Release', '-r', 'win-x64',
        '--self-contained','true','--disable-build-servers','-o',$helper,
        "-p:RestoreSources=$feed", "-p:RuntimeFrameworkVersion=$runtimeVersion",
        '-p:DebugType=None','-p:DebugSymbols=false'
    )
    Copy-Item -Path (Join-Path $helper 'DisplayProfiles.Updater.*') -Destination $output -Force
    Copy-DisplayProfilesLicenses
    Copy-Item -LiteralPath (Join-Path $root 'docs/LEEME-portable.txt') -Destination (Join-Path $output 'LEEME.txt') -Force
    Copy-Item -LiteralPath (Join-Path $root 'docs/Donaciones.md') -Destination $output -Force
    if($SignUpdate){
        $ver=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $output 'DisplayProfiles.dll')).Version.ToString(3)
        $release=Join-Path $root "dist/v$ver"
        if(Test-Path -LiteralPath $release){throw "Ya existe $release. Revisa el numero de version."}
        [IO.Directory]::CreateDirectory($release)|Out-Null
        & (Join-Path $PSScriptRoot 'Firmar.ps1') -Portable $output -Output (Join-Path $release 'DisplayProfiles-Update-win-x64.zip')
        $full=Join-Path $release "DisplayProfiles-$ver-Portable.zip"
        tar.exe -a -cf $full -C (Split-Path -Parent $output) (Split-Path -Leaf $output)
        if($LASTEXITCODE){throw 'No se pudo crear el portable.'}
        Write-Host "Listo para revisar en $release"
    }
    Write-Host "Archivos portables disponibles en $output"
}
finally {
    foreach ($pair in $previous.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($pair.Key, $pair.Value, 'Process')
    }
    Pop-Location
}
