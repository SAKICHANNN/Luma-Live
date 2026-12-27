#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $Sdk,
    [string] $Native,
    [string] $Archives,
    [string] $Artwork,
    [string] $Output,
    [switch] $SignDebug,
    [string] $DebugStore,
    [switch] $Plan
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if ($SignDebug.IsPresent -ne (-not [string]::IsNullOrWhiteSpace($DebugStore))) {
    throw 'Only use -SignDebug together with -DebugStore pointing to an existing local debug store.'
}
$arguments = @('-3.12', '-I', '-B', '-X', 'utf8', (Join-Path $PSScriptRoot 'native/build_android.py'))
foreach ($name in 'Sdk','Native','Archives','Artwork','Output','DebugStore') {
    if ($PSBoundParameters.ContainsKey($name)) {
        $value = $PSBoundParameters[$name]
        if ([string]::IsNullOrWhiteSpace($value)) { throw "Missing path for $name" }
        $arguments += ('--' + $name.ToLowerInvariant())
        $arguments += $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($value)
    }
}
if ($SignDebug) { $arguments += '--sign-debug' }
if ($Plan) { $arguments += '--plan' }
& py @arguments
if ($LASTEXITCODE -ne 0) { throw "Android build stopped with exit code $LASTEXITCODE. Preserve the working folder for review." }
