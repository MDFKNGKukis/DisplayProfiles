#requires -Version 5.1
[CmdletBinding(SupportsShouldProcess)]
param([ValidateSet('Patch','Minor','Major')][string]$Part='Patch')
$ErrorActionPreference='Stop'
$file=Join-Path (Split-Path -Parent $PSScriptRoot) 'Directory.Build.props'
$raw=[IO.File]::ReadAllText($file)
$old=[version]([xml]$raw).Project.PropertyGroup.Version
if($old.Build -lt 0 -or $old.Revision -ge 0){throw 'Expected a three-component project version.'}
$next=switch($Part){
    'Patch' { [version]::new($old.Major,$old.Minor,$old.Build+1) }
    'Minor' { [version]::new($old.Major,$old.Minor+1,0) }
    'Major' { [version]::new($old.Major+1,0,0) }
}
if($next.Major -gt 65534 -or $next.Minor -gt 65534 -or $next.Build -gt 65534){throw 'Assembly component limit exceeded.'}
$label=if($next.Build -eq 0){$next.ToString(2)}else{$next.ToString(3)}
$updated=$raw.Replace("<Version>$old</Version>","<Version>$next</Version>")
if($updated -ceq $raw){throw 'Could not find the version element.'}
if($PSCmdlet.ShouldProcess($file,"Change $old to $next")){
    [IO.File]::WriteAllText($file,$updated)
}
Write-Output "GitHub release tag v$label"
