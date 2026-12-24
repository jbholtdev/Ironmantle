# Sizes and checks the pictures of one character. See HOW-TO.md in this folder.
#   -Name Example                                   checks every pose in the Example folder
#   -Name YourName -Pose idle -From C:\art\raw.png   trims, scales and places a transparent picture, then saves it
param([Parameter(Mandatory)][string]$Name, [string]$Pose, [string]$From)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public static class Alpha {
    // left, top, right, bottom, solid pixels, faint pixels, solid pixels on the outer border
    public static int[] Measure(Bitmap b) {
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var p = new byte[d.Stride * b.Height]; Marshal.Copy(d.Scan0, p, 0, p.Length); b.UnlockBits(d);
        int l = b.Width, t = b.Height, r = -1, m = -1, n = 0, f = 0, e = 0;
        for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) {
            int a = p[y * d.Stride + x * 4 + 3];
            if (a > 0 && a <= 128) f++;
            if (a <= 128) continue;
            n++; if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; if (y > m) m = y;
            if (x == 0 || y == 0 || x == b.Width - 1 || y == b.Height - 1) e++;
        }
        return new[] { l, t, r, m, n, f, e };
    }
}
'@
$poses = 'idle','attack','cast','hurt','sit','kneel','prone','dead'
$idleTop = 90
if ($Name -notmatch '^[A-Za-z]+$') { throw 'The name must be the character name alone, letters only.' }
$folder = Join-Path $PSScriptRoot $Name

if ($From) {
    if (($Pose -replace '_\d+$') -notin $poses) { throw "Pose must be one of: $($poses -join ', '), or a frame such as attack_2" }
    $raw = [Drawing.Bitmap]::new((Resolve-Path -LiteralPath $From).Path)
    $m = [Alpha]::Measure($raw)
    if ($m[4] -eq 0) { throw 'The picture is empty.' }
    if ($m[6] -gt ($raw.Width + $raw.Height) / 4) { throw 'The background is not transparent, or the figure is cut off at the edge.' }
    $w = $m[2] - $m[0] + 1; $h = $m[3] - $m[1] + 1
    $scale = [Math]::Min(668 / $h, 700 / $w)
    $idle = Join-Path $folder 'idle.png'
    if ($Pose -ne 'idle') {
        if (-not (Test-Path $idle)) { throw 'Make idle first. The other poses take their size from it.' }
        # The same amount of figure as idle, so the body keeps its size.
        $first = [Drawing.Bitmap]::new($idle); $area = [Alpha]::Measure($first)[4]; $first.Dispose()
        $scale = [Math]::Min($scale, [Math]::Sqrt($area / $m[4]))
    }
    $canvas = [Drawing.Bitmap]::new(768, 768, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($canvas)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $to = [Drawing.RectangleF]::new([single](384 - $w * $scale / 2), [single](701 - $h * $scale), [single]($w * $scale), [single]($h * $scale))
    $g.DrawImage($raw, $to, [Drawing.RectangleF]::new($m[0], $m[1], $w, $h), 'Pixel')
    $g.Dispose(); $raw.Dispose()
    New-Item -ItemType Directory -Force $folder | Out-Null
    $out = Join-Path $folder "$Pose.png"
    if (Test-Path $out) { Copy-Item $out "$out.old" -Force }
    $canvas.Save($out, [Drawing.Imaging.ImageFormat]::Png); $canvas.Dispose()
    "Saved $out"
}

if (-not (Test-Path (Join-Path $folder 'idle.png'))) { throw "No idle.png in $folder" }
$bad = 0; $area = 0; $notes = @()
$files = Get-ChildItem $folder -Filter *.png | Sort-Object { $_.BaseName -ne 'idle' }, Name
foreach ($file in $files) {
    $base = $file.BaseName -replace '_\d+$'
    $b = [Drawing.Bitmap]::new($file.FullName); $size = "$($b.Width)x$($b.Height)"; $m = [Alpha]::Measure($b); $b.Dispose()
    if ($file.BaseName -eq 'idle') { $area = $m[4] }
    $why = @()
    if ($base -notin $poses) { $why += 'unknown pose name, it will not be used' }
    if ($size -ne '768x768') { $why += "is $size, must be 768x768" }
    elseif ($m[4] -eq 0) { $why += 'is empty' }
    else {
        if ($m[6] -gt 0) { $why += 'touches the edge, or the background is not transparent' }
        if ([Math]::Abs($m[3] - 700) -gt 3) { $why += "lowest point is y=$($m[3]), must be 700" }
        if ($base -eq 'idle' -and $m[1] -gt $idleTop) { $why += "top is y=$($m[1]), a standing figure should reach about y=33" }
        if ($base -in 'prone','dead' -and ($m[3] - $m[1]) -gt ($m[2] - $m[0])) { $why += 'is taller than it is wide, it should be lying down' }
        if ($m[5] -gt $m[4] * 0.3) { $notes += "NOTE $($file.Name): soft or leftover pixels around the figure, look for a halo on a dark background" }
        if ($area -and ($m[4] / $area -lt 0.4 -or $m[4] / $area -gt 2.2)) { $why += 'is a very different size from idle' }
    }
    if ($why) { $bad++; "FAIL $($file.Name): $($why -join '; ')" } else { "OK   $($file.Name)" }
}
$notes
if ($bad) { exit 1 }
"$Name is ready: $($files.Count) picture(s)."
