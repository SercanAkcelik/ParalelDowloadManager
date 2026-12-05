<#
.SYNOPSIS
  BoltFetch yayin betigi: CLI (Native AOT) + Desktop (self-contained tek dosya) + tarayici native host'u (Native AOT, Desktop'un yanina) -> publish\cli, publish\desktop.
.NOTES
  Windows PowerShell 5.1 uyumlu. Yalniz publish\cli ve publish\desktop temizlenir (publish\ altindaki diger icerige dokunulmaz).
  Uyarilar hata sayilir (-warnaserror). Native AOT icin Visual Studio C++ araclari gerekir.
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publishRoot = Join-Path $root 'publish'
$cliOut = Join-Path $publishRoot 'cli'
$desktopOut = Join-Path $publishRoot 'desktop'

# Native AOT (ILCompiler) vswhere'i PATH'te arar.
$installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if ((Test-Path $installer) -and ($env:PATH -notlike "*$installer*")) {
    $env:PATH = "$env:PATH;$installer"
}

foreach ($dir in @($cliOut, $desktopOut)) {
    if (Test-Path $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
}

function Invoke-DotNet {
    param([string[]]$Arguments)
    Write-Host "dotnet $($Arguments -join ' ')" -ForegroundColor DarkGray
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet basarisiz oldu (cikis kodu $LASTEXITCODE): $($Arguments -join ' ')" }
}

Write-Host '== CLI (Native AOT) ==' -ForegroundColor Cyan
Invoke-DotNet @('publish', (Join-Path $root 'src\BoltFetch.Cli\BoltFetch.Cli.csproj'),
    '-c', $Configuration, '-r', 'win-x64', '-o', $cliOut, '-warnaserror', '--nologo')

Write-Host '== Desktop (tek dosya, self-contained) ==' -ForegroundColor Cyan
Invoke-DotNet @('publish', (Join-Path $root 'src\BoltFetch.Desktop\BoltFetch.Desktop.csproj'),
    '-c', $Configuration, '-p:PublishProfile=win-x64', "-p:PublishDir=$desktopOut\", '-warnaserror', '--nologo')

Write-Host '== Tarayici native host (Native AOT, desktop klasorune) ==' -ForegroundColor Cyan
Invoke-DotNet @('publish', (Join-Path $root 'src\BoltFetch.NativeHost\BoltFetch.NativeHost.csproj'),
    '-c', $Configuration, '-r', 'win-x64', '-o', $desktopOut, '-warnaserror', '--nologo')
# Desktop yayiniyla tutarli: host .pdb'si dagitima girmez.
Remove-Item -LiteralPath (Join-Path $desktopOut 'BoltFetch.NativeHost.pdb') -Force -ErrorAction SilentlyContinue

Write-Host ''
Write-Host '== Cikti ==' -ForegroundColor Cyan
$results = foreach ($dir in @($cliOut, $desktopOut)) {
    Get-ChildItem -LiteralPath $dir -File | ForEach-Object {
        [pscustomobject]@{
            Dosya   = $_.FullName.Substring($root.Length + 1)
            'MB'    = [math]::Round($_.Length / 1MB, 2)
            Surum   = if ($_.Extension -eq '.exe') { $_.VersionInfo.ProductVersion } else { '' }
            SHA256  = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
        }
    }
}
$results | Format-Table -AutoSize | Out-String -Width 250 | Write-Host
