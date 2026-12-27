#requires -Version 7.2
# Compiles isolated test DEX files only. No device or network operations.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
      [string]$Sdk=(Join-Path $PSScriptRoot '../.build/android-sdk'))
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$root=Split-Path -Parent $PSScriptRoot
$outputPath=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if((Test-Path -LiteralPath $outputPath) -or !(Test-Path -LiteralPath (Split-Path -Parent $outputPath) -PathType Container)){throw 'Choose an absent directory under an existing local folder'}
foreach($name in 'desktop','catalog','tests','android','native','.git') {
    $sourcePath=Join-Path $root $name
    if($outputPath -eq $sourcePath -or $outputPath.StartsWith(($sourcePath+'\'),[StringComparison]::OrdinalIgnoreCase)){throw 'Output overlaps sources'}
}
$tools=Join-Path $Sdk 'android-15'
if(!(Test-Path -LiteralPath "$tools/aapt2.exe")){$tools=Join-Path $Sdk 'build-tools/35.0.0'}
$jar=Join-Path $Sdk 'android-35/android.jar'
if(!(Test-Path -LiteralPath $jar)){$jar=Join-Path $Sdk 'platforms/android-35/android.jar'}
$null=New-Item -ItemType Directory -Path $outputPath
$prod=Join-Path $outputPath 'app'
$null=New-Item -ItemType Directory -Path $prod,"$outputPath/tmp"
$boot="$jar;$tools/core-lambda-stubs.jar"
$src='Live','PhotoSize','Codec','Recipe','SizeRule','Allocation','BatchPlan','Imaging' | ForEach-Object { Join-Path $root ("android/"+$_+".java") }
$javacOptions=@('-J-XX:-UsePerfData',"-J-Djava.io.tmpdir=$outputPath/tmp",'-proc:none','-encoding','UTF-8','-source','8','-target','8','-bootclasspath',$boot)
& javac @javacOptions -d $prod @src
foreach($group in 'platform','playback','rules') {
    $classes=Join-Path $outputPath "$group/classes"
    $dex=Join-Path $outputPath "$group/dex"
    $file=Join-Path $outputPath "$group/test.jar"
    $null=New-Item -ItemType Directory -Path $classes,$dex
    $names=switch($group){'platform'{'PlatformProbe'} 'playback'{'PlatformProbe','PlaybackProbe'} 'rules'{'Probe','RuleProbe','PolishProbe'}}
    $tests=@($names | ForEach-Object { Join-Path $PSScriptRoot ($_+'.java') })
    & javac @javacOptions -cp $prod -d $classes @tests
    & jar '-J-XX:-UsePerfData' cf $file -C $classes .
    $api=if($group -eq 'rules'){29}else{34}
    & java '-XX:-UsePerfData' "-Djava.io.tmpdir=$outputPath/tmp" '-Xmx512m' -cp "$tools/lib/d8.jar" com.android.tools.r8.D8 --min-api $api --lib $jar --classpath $prod --output $dex $file
    if(@(Get-ChildItem -LiteralPath $dex -File).Count -ne 1){throw 'Unexpected DEX inventory'}
    $hash=(Get-FileHash -LiteralPath "$dex/classes.dex").Hash
    Write-Output "$group $hash"
}
