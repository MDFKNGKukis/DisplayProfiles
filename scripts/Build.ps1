#requires -Version 5.1
[CmdletBinding()]
param([switch]$Stage,[switch]$SignUpdate)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne 'Win32NT' -or ![Environment]::Is64BitOperatingSystem) {
    throw 'Building and testing the WPF interface requires 64-bit Windows.'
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
    # Only download missing files. Never reuse a partial download.
    $temp = "$Target.$([Guid]::NewGuid().ToString('N')).tmp"
    try {
        & curl.exe --fail --location --silent --show-error --retry 2 --proto '=https' --proto-redir '=https' --output $temp $Uri
        if ($LASTEXITCODE -ne 0) { throw "Could not download $Uri" }
        if ($ExpectedHash -and (Get-FileHash -LiteralPath $temp -Algorithm SHA512).Hash -ne $ExpectedHash) {
            throw 'The SDK download failed the pinned SHA-512 check.'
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
        throw "tools/dotnet10.json does not match the pinned SDK $sdkVersion metadata."
    }
    if (!(Test-Path -LiteralPath $archive) -and !(Test-Path -LiteralPath $dotnet)) {
        Save-DisplayProfilesDownload $uri $archive $sdkHash
    }
    if ((Test-Path -LiteralPath $archive) -and (Get-FileHash -LiteralPath $archive -Algorithm SHA512).Hash -ne $sdkHash) {
        throw 'Invalid local SDK checksum. Inspect tools/sdk.zip.'
    }
    if (!(Test-Path -LiteralPath $dotnet)) {
        if ((Test-Path -LiteralPath $sdkRoot) -and (Get-ChildItem -LiteralPath $sdkRoot -Force)) {
            throw 'tools/dotnet already contains files. The incomplete copy has been preserved.'
        }
        [IO.Directory]::CreateDirectory($sdkRoot) | Out-Null
        & tar.exe -xf $archive -C $sdkRoot
        if ($LASTEXITCODE -ne 0) { throw 'Could not extract the portable SDK.' }
    }
    $actual = & $dotnet --version
    if ($LASTEXITCODE -ne 0 -or $actual -ne $sdkVersion) {
        throw "Expected SDK $sdkVersion in tools/dotnet."
    }
}

function Invoke-DisplayProfilesDotnet([string[]]$Parameters) {
    & $dotnet @Parameters
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Parameters[0]) failed with exit code $LASTEXITCODE." }
}

function Copy-DisplayProfilesLicenses {
    $dest = Join-Path $output 'licenses'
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
        'Third-party.md' = Join-Path $root 'docs/Third-party.md'
    }
    foreach ($item in $files.GetEnumerator()) {
        Copy-Item -LiteralPath $item.Value -Destination (Join-Path $dest $item.Key) -Force
    }
}

# Restore process-local environment variables even when a test fails.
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
    Copy-Item -LiteralPath (Join-Path $root 'docs/Portable.txt') -Destination (Join-Path $output 'README.txt') -Force
    Copy-Item -LiteralPath (Join-Path $root 'docs/Support.md') -Destination $output -Force
    if($SignUpdate){
        $version=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $output 'DisplayProfiles.dll')).Version
        $ver=if($version.Build -eq 0){$version.ToString(2)}else{$version.ToString(3)}
        foreach($name in 'Core.dll','DisplayProfiles.Updater.dll'){
            $component=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $output $name))
            if($component.Version -ne $version){throw "Version mismatch in $name"}
        }
        $release=Join-Path $root "dist/v$ver"
        if(Test-Path -LiteralPath $release){throw "$release already exists. Check the release version."}
        [IO.Directory]::CreateDirectory($release)|Out-Null
        & (Join-Path $PSScriptRoot 'Sign-Update.ps1') -Portable $output -Output (Join-Path $release 'DisplayProfiles-Update-win-x64.zip')
        $full=Join-Path $release "DisplayProfiles-$ver-Portable.zip"
        tar.exe -a -cf $full -C (Split-Path -Parent $output) (Split-Path -Leaf $output)
        if($LASTEXITCODE){throw 'Could not create the portable ZIP.'}
        Write-Host "Ready for review in $release"
    }
    Write-Host "Portable build available in $output"
}
finally {
    foreach ($pair in $previous.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($pair.Key, $pair.Value, 'Process')
    }
    Pop-Location
}
