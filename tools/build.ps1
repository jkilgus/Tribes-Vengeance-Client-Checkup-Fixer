# Builds a .NET Framework 4.8 Windows .exe from C# sources, with pwsh 7's Roslyn.
#   pwsh build.ps1 -Sources a.cs,b.cs -Out My.exe -RefDir <net48 ref dir> [-Manifest app.manifest] [-Icon app.ico] [-Console]
param([string[]]$Sources, [string]$Out, [string]$RefDir, [string]$Manifest, [string]$Icon, [switch]$Console)
$ErrorActionPreference = 'Stop'
$pwshDir = Split-Path ([Diagnostics.Process]::GetCurrentProcess().MainModule.FileName)
$ca = Join-Path $pwshDir 'Microsoft.CodeAnalysis.dll'; $cs = Join-Path $pwshDir 'Microsoft.CodeAnalysis.CSharp.dll'
Add-Type -Path $ca, $cs
if (-not ('ExeBuilder' -as [type])) {
    $refs = @($ca, $cs, 'System.Runtime', 'System.Collections', 'System.Linq', 'System.IO', 'System.Collections.Immutable', 'netstandard')
    Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $PSScriptRoot 'ExeBuilder.cs')) -ReferencedAssemblies $refs -IgnoreWarnings -WarningAction SilentlyContinue
}
$m = $null; if ($Manifest) { $m = (Resolve-Path $Manifest).Path }
$i = $null; if ($Icon) { $i = (Resolve-Path $Icon).Path }
$src = @($Sources | ForEach-Object { $_ -split "," } | Where-Object { $_ } | ForEach-Object { (Resolve-Path $_.Trim()).Path })
$outFull = [IO.Path]::GetFullPath($Out)
$d = [ExeBuilder]::Build($src, $outFull, (Resolve-Path $RefDir).Path, $m, $i, (-not $Console))
$d | ForEach-Object { Write-Host $_ }
if ($d.Count -gt 0 -and $d[0] -eq 'BUILD FAILED') { exit 1 }
Write-Host "Built $outFull ($((Get-Item $outFull).Length) bytes)"
