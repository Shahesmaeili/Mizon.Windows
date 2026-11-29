param(
    [Parameter(Mandatory)] [string] $MoodAssetDirectory,
    [string] $OutputDirectory = (Join-Path $PSScriptRoot '../../Assets/MoodEmojis')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing.Common
$source = (Resolve-Path -LiteralPath $MoodAssetDirectory).Path
$catalog = Get-Content -LiteralPath (Join-Path $source 'catalog.json') -Raw -Encoding utf8 | ConvertFrom-Json
$entries = @($catalog.items | Where-Object previewPath)
$columns = 24
$cellPixels = 48
$rows = [int][Math]::Ceiling($entries.Count / [double]$columns)
$sheet = [System.Drawing.Bitmap]::new($columns * $cellPixels, $rows * $cellPixels)
$graphics = [System.Drawing.Graphics]::FromImage($sheet)
try {
    $graphics.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $index = [Collections.Generic.List[string]]::new($entries.Count + 1)
    $index.Add("$columns $rows $cellPixels")
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    for ($i = 0; $i -lt $entries.Count; $i++) {
        $entry = $entries[$i]
        if ([string]::IsNullOrWhiteSpace($entry.emoji) -or -not $seen.Add($entry.emoji)) {
            throw "Empty or duplicate emoji at index $i."
        }

        $png = [System.Drawing.Image]::FromFile((Join-Path $source $entry.previewPath))
        try {
            $column = $i % $columns
            $row = [int][Math]::Floor($i / [double]$columns)
            # Leave a transparent pixel on all sides so interpolation cannot sample a nearby cell.
            $bounds = [System.Drawing.Rectangle]::new($column * $cellPixels + 1, $row * $cellPixels + 1,
                $cellPixels - 2, $cellPixels - 2)
            $graphics.DrawImage($png, $bounds)
            $index.Add($entry.emoji)
        }
        finally { $png.Dispose() }
    }

    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    $sheet.Save((Join-Path $OutputDirectory 'Previews.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    [IO.File]::WriteAllLines((Join-Path $OutputDirectory 'Previews.txt'), $index)
    Write-Output "Packed $($entries.Count) emoji thumbnails into $($sheet.Width) × $($sheet.Height) pixels."
}
finally {
    $graphics.Dispose()
    $sheet.Dispose()
}
