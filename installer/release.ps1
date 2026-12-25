<#
Makes everything one release needs, in installer\bin\release-<version>:

  Ironmantle-<version>.msi   the program
  art.json                   every file of the artwork, and the pack each one is in
  art-<version>-N.zip        only artwork that is new or changed since the last release

  powershell -ExecutionPolicy Bypass -File installer\release.ps1

1. Raise <Version> in Ironmantle.csproj first.
2. Run this, then commit installer\art.json with the release: the next one is compared with it.
3. Make a release at https://github.com/jbholtdev/IronmantlePublic/releases/new with the tag v<version> and
   attach every file in the folder. Never delete an old release that still has packs: art.json points to them.
#>
param(
    [string]$Library = (Join-Path $PSScriptRoot '..\Library'),
    [string]$List = (Join-Path $PSScriptRoot 'art.json'),
    [string]$Version = [regex]::Match([IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\Ironmantle.csproj')), '<Version>([\d.]+)').Groups[1].Value,
    [string]$Out = (Join-Path $PSScriptRoot "bin\release-$Version"),
    [long]$PackSize = 180MB,
    [switch]$ArtOnly
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
if ($Version -notmatch '^\d+(\.\d+){1,3}$') { throw "No version found." }
$tag = "v$Version"
$Library = (Resolve-Path -LiteralPath $Library).Path.TrimEnd('\')

# Only what Ironmantle reads: no briefs, prompts or art tools, and nobody's own sprites.
$names = Get-ChildItem -LiteralPath $Library -Recurse -File -Filter *.png | ForEach-Object { $_.FullName.Substring($Library.Length + 1).Replace('\', '/') } |
    Where-Object { ($_ -match '^(Backgrounds|Characters|Creatures|Spells|Flares)/' -and $_ -notmatch '^Characters/custom/|^Creatures/(preview-|gallery)') -or $_ -like 'custom/Example/*' }
$names = @($names) + @('Backgrounds/zones.json', 'Backgrounds/scenes.json', 'Backgrounds/zone-terrain.json', 'Backgrounds/rooms.json',
    'Creatures/creatures.json', 'Spells/spells.json', 'Flares/triggers.json', 'custom/HOW-TO.md', 'custom/sprite.ps1') | Where-Object { Test-Path -LiteralPath (Join-Path $Library $_) }
[array]::Sort($names, [StringComparer]::Ordinal)
$odd = $names | Where-Object { $_ -cnotmatch "^([A-Za-z0-9_-][A-Za-z0-9_' -]*/)+[A-Za-z0-9_-][A-Za-z0-9_' -]*\.(png|json|md|ps1)$" }
if ($odd) { throw "Ironmantle would refuse these names: $($odd -join ', ')" }

# What earlier releases have. Packs of this very version are made again, so this can be run twice.
$known = @{}
$packs = New-Object Collections.ArrayList
if (Test-Path -LiteralPath $List) {
    $old = [IO.File]::ReadAllText($List) | ConvertFrom-Json
    foreach ($pack in $old.packs) { if ($pack.tag -ne $tag) { [void]$packs.Add($pack) } }
    $kept = @($packs | ForEach-Object { $_.name })
    foreach ($file in $old.files.PSObject.Properties) { if ($kept -contains $file.Value.pack) { $known[$file.Name] = $file.Value } }
}

if (Test-Path -LiteralPath $Out) { Get-ChildItem -LiteralPath $Out -File | Where-Object { $_.Name -match '^(Ironmantle-.*\.msi|art\.json|art-.*\.zip)$' } | Remove-Item }
[void](New-Item -ItemType Directory -Force $Out)
$sha = [Security.Cryptography.SHA256]::Create()
function Get-Sum([IO.Stream]$stream) { [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '').ToLowerInvariant() }

$files = [ordered]@{}
$zip = $null
$count = 0
$filled = 0
$made = @()
try {
    foreach ($name in $names) {
        $bytes = [IO.File]::ReadAllBytes((Join-Path $Library $name))
        $sum = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '').ToLowerInvariant()
        $entry = $known[$name]
        if (-not $entry -or $entry.sha256 -ne $sum) {
            if (-not $zip -or ($filled + $bytes.Length) -gt $PackSize) {
                if ($zip) { $zip.Dispose() }
                $count++
                $filled = 0
                $made += "art-$Version-$count.zip"
                $zip = [IO.Compression.ZipFile]::Open((Join-Path $Out $made[-1]), 'Create')
            }

            # Pictures are compressed already.
            $level = if ($name -like '*.png') { 'NoCompression' } else { 'Optimal' }
            $to = $zip.CreateEntry($name, $level).Open()
            $to.Write($bytes, 0, $bytes.Length)
            $to.Dispose()
            $filled += $bytes.Length
            $entry = [ordered]@{ sha256 = $sum; size = $bytes.Length; pack = $made[-1] }
            # People edit this one, so updates leave it alone.
            if ($name -eq 'Backgrounds/rooms.json') { $entry.keep = $true }
        }

        $files[$name] = $entry
    }
}
finally { if ($zip) { $zip.Dispose() } }

foreach ($name in $made) {
    $stream = [IO.File]::OpenRead((Join-Path $Out $name))
    try { [void]$packs.Add([ordered]@{ name = $name; tag = $tag; size = $stream.Length; sha256 = Get-Sum $stream }) } finally { $stream.Dispose() }
}

# A pack nothing points to any more is not worth naming.
$used = @{}
foreach ($file in $files.Values) { $used[$file.pack] = $true }
$text = [ordered]@{ format = 1; packs = @($packs | Where-Object { $used[$_.name] }); files = $files } | ConvertTo-Json -Depth 5 -Compress
[IO.File]::WriteAllText($List, $text.Replace('"},"', "`"},`n`"").Replace('"},{', "`"},`n{"), (New-Object Text.UTF8Encoding $false))
Copy-Item -LiteralPath $List (Join-Path $Out 'art.json')

if (-not $ArtOnly) {
    & dotnet build (Join-Path $PSScriptRoot 'Ironmantle.Installer.wixproj') -c Release -v quiet --nologo
    if ($LASTEXITCODE -ne 0) { throw 'The installer was not built.' }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "bin\Release\Ironmantle-$Version.msi") $Out
}

Write-Host "Attach these to a release tagged $tag (in $Out):"
Get-ChildItem -LiteralPath $Out -File | ForEach-Object { '{0,10:N1} MB  {1}' -f ($_.Length / 1MB), $_.Name }
