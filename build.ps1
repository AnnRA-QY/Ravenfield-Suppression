# SuppressionAI build script (csc.exe from .NET 4.0, no dotnet SDK needed)
# Usage: powershell -ExecutionPolicy Bypass -File build.ps1

$ErrorActionPreference = 'Stop'

$rf      = 'D:\SteamLibrary\steamapps\common\Ravenfield'
$managed = Join-Path $rf 'ravenfield_Data\Managed'
$bepCore = Join-Path $rf 'BepInEx\core'
$src     = Join-Path $PSScriptRoot 'SuppressionAI.cs'
$out     = Join-Path $rf 'BepInEx\plugins\SuppressionAI.dll'
$csc     = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path $csc)) { throw "csc.exe not found: $csc" }
if (-not (Test-Path $src)) { throw "source not found: $src" }

$refs = New-Object System.Collections.ArrayList
[void]$refs.Add("/r:`"$(Join-Path $bepCore 'BepInEx.dll')`"")
[void]$refs.Add("/r:`"$(Join-Path $bepCore '0Harmony.dll')`"")
[void]$refs.Add("/r:`"$(Join-Path $managed 'Assembly-CSharp.dll')`"")

# Assembly-CSharp references netstandard; without it csc complains System.Enum is undefined
$netstd = Join-Path $managed 'netstandard.dll'
if (Test-Path $netstd) { [void]$refs.Add("/r:`"$netstd`"") }

Get-ChildItem $managed -Filter 'UnityEngine*.dll' | ForEach-Object {
    [void]$refs.Add("/r:`"$($_.FullName)`"")
}

$cscArgs = New-Object System.Collections.ArrayList
[void]$cscArgs.Add('/target:library')
[void]$cscArgs.Add('/nologo')
[void]$cscArgs.Add('/optimize+')
[void]$cscArgs.Add('/platform:x64')
[void]$cscArgs.Add("/out:`"$out`"")
foreach ($r in $refs) { [void]$cscArgs.Add($r) }
[void]$cscArgs.Add("`"$src`"")

Write-Host "Compiling..."
& $csc $cscArgs.ToArray()

if ($LASTEXITCODE -eq 0) {
    Write-Host "OK -> $out"
    Get-Item $out | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
} else {
    Write-Host "BUILD FAILED, exit=$LASTEXITCODE"
    exit 1
}
