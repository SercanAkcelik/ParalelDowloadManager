# Package the Firefox extension from local files only.
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$source = Join-Path $repoRoot 'extension'
$publish = Join-Path $repoRoot 'publish'
$destination = Join-Path $publish 'extension-firefox'
$archive = Join-Path $publish 'boltfetch-firefox.zip'
$firefoxManifest = Join-Path $source 'manifest.firefox.json'

# Firefox loads a classic event page script. Prepend the shared scripts so
# listeners can register synchronously when the event page starts.
$settings = [IO.File]::ReadAllText((Join-Path $source 'settings.js'))
$media = [IO.File]::ReadAllText((Join-Path $source 'media.js'))
$background = [IO.File]::ReadAllText((Join-Path $source 'background.js'))
if (-not (Test-Path -LiteralPath $firefoxManifest -PathType Leaf)) {
    throw "Firefox manifest not found: $firefoxManifest"
}

foreach ($path in @($publish, $destination, $archive)) {
    $existing = Get-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
    if ($existing -and ($existing.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Refusing to replace or write through a reparse point: $path"
    }
}
if (Test-Path -LiteralPath $destination) {
    $resolved = (Resolve-Path -LiteralPath $destination).Path
    if ($resolved -ne $destination) {
        throw "Unexpected package directory: $resolved"
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
New-Item -Path $destination -ItemType Directory -Force | Out-Null
Get-ChildItem -LiteralPath $source -Force | Where-Object {
    $_.Name -notin @('manifest.json', 'manifest.firefox.json', 'background.js')
} | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $destination -Recurse -Force
}
Copy-Item -LiteralPath $firefoxManifest -Destination (Join-Path $destination 'manifest.json')
[IO.File]::WriteAllText((Join-Path $destination 'background.js'), ($settings, $media, $background -join "`n"))
Compress-Archive -Path (Join-Path $destination '*') -DestinationPath $archive -Force

# Windows PowerShell can store backslashes in nested entry names. Firefox uses
# slash-separated paths to find the resources referenced by the manifest.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::Open($archive, [IO.Compression.ZipArchiveMode]::Update)
try {
    foreach ($entry in @($zip.Entries | Where-Object { $_.FullName.Contains('\') })) {
        $replacement = $zip.CreateEntry($entry.FullName.Replace('\', '/'))
        $replacement.LastWriteTime = $entry.LastWriteTime
        $inputStream = $entry.Open()
        try {
            $outputStream = $replacement.Open()
            try { $inputStream.CopyTo($outputStream) } finally { $outputStream.Dispose() }
        } finally {
            $inputStream.Dispose()
        }
        $entry.Delete()
    }
} finally {
    $zip.Dispose()
}
Get-Item -LiteralPath $archive
