#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName="Build")]
param(
    [string]$Target="",
    [string]$WorkRoot="",
    [switch]$SelfContained=$true,
    [string]$Native=".build/native045a",
    [string]$NativeSha256="",
    [string]$Media=".build/native/media",
    [string]$Archives=".build/v03",
    [string]$Packages=$env:NUGET_PACKAGES,
    [string]$Preview="",
    [string]$MediaManifest="",
    [string]$MediaManifestSha256="",
    [string]$Python=".build/win/Scripts/python.exe",
    [Parameter(ParameterSetName="Source")][switch]$SourceOnly,
    [Parameter(ParameterSetName="Check")][switch]$CheckOnly,
    [Parameter(ParameterSetName="Verify")][switch]$Verify
)
$ErrorActionPreference="Stop"
$helper=Join-Path $PSScriptRoot "tests/windows_build.py"
$parameters=@("-I","-B","-X","utf8",$helper,"--native=$Native","--media=$Media","--archives=$Archives")
if($WorkRoot){$parameters+="--work-root=$WorkRoot"}
if($Target){$parameters+="--target=$Target"}
if($Packages){$parameters+="--packages=$Packages"}
if($Preview){$parameters+="--preview=$Preview"}
if($MediaManifest){$parameters+="--media-manifest=$MediaManifest"}
if($MediaManifestSha256){$parameters+="--media-manifest-sha256=$MediaManifestSha256"}
if($NativeSha256){$parameters+="--native-sha256=$NativeSha256"}
if(!$SelfContained){$parameters+="--framework-dependent"}
if($Verify){$parameters+="--verify"}
if($CheckOnly){$parameters+="--check-only"}
if($SourceOnly){$parameters+="--source-only"}
if($SourceOnly -and !$PSBoundParameters.ContainsKey("Python")){
    & py.exe -3.12 @parameters
}else{
    $interpreter=[IO.Path]::GetFullPath($Python,$PSScriptRoot)
    if(!(Test-Path -LiteralPath $interpreter -PathType Leaf)){throw "Supply an existing Python 3.12 build environment with -Python."}
    & $interpreter @parameters
}
if($LASTEXITCODE -ne 0){throw "Windows build or verification failed (exit $LASTEXITCODE)."}
