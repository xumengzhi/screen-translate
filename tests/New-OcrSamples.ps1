$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root 'docs/testing/TRANSLATION-INPUTS.md'
$destination = Join-Path $root 'artifacts/benchmarks/bilingual/samples'
[void][IO.Directory]::CreateDirectory($destination)

# Preserve the order and duplicate sentences in the source table. Omit context.
$inputs = foreach ($line in Get-Content -LiteralPath $source -Encoding UTF8) {
    if ($line -match '^\|\s*((?:EN|JA)\d{2})\s*\|\s*([^|]+?)\s*\|') {
        [pscustomobject]@{ id = $Matches[1]; text = $Matches[2] }
    }
}

$mixed = @(
    'Keep the previous copy.'
    'チケットをえらぶ'
    '無料'
    'Sync: 一時停止中'
    '已连接 Wi-Fi，剩余 3 项待同步。'
    '12:40 | 75% | 08/16'
    '保存'
    'エラー E-071：詳細は https://example.net/guide?ref=07 を参照。'
)
$mixedRows = for ($i = 0; $i -lt $mixed.Count; $i++) {
    [pscustomobject]@{ id = 'MX{0:D2}' -f ($i + 1); text = $mixed[$i] }
}

function New-OcrSample {
    param([string]$Name, [object[]]$Rows)

    $width = 1920
    $margin = 40
    $spacing = 88
    $bitmap = [Drawing.Bitmap]::new($width, 2 * $margin + $Rows.Count * $spacing)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $format = [Drawing.StringFormat]::new()
    try {
        $graphics.Clear([Drawing.Color]::White)
        $graphics.TextRenderingHint = [Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $format.LineAlignment = [Drawing.StringAlignment]::Center
        $labels = for ($i = 0; $i -lt $Rows.Count; $i++) {
            $row = $Rows[$i]
            $family = switch -Regex ($row.id) {
                '^(EN|MX01|MX06)' { 'Segoe UI' }
                '^MX05$'          { 'Microsoft YaHei UI' }
                default           { 'Yu Gothic UI' }
            }
            $font = [Drawing.Font]::new($family, 38, [Drawing.GraphicsUnit]::Pixel)
            try {
                if ($font.Name -ne $family) { throw "Missing font: $family" }
                if ($graphics.MeasureString($row.text, $font).Width -gt $width - 2 * $margin) {
                    throw "Line too wide: $($row.id)"
                }
                $centerY = $margin + $i * $spacing + $spacing / 2
                $point = [Drawing.PointF]::new($margin, $centerY)
                $graphics.DrawString($row.text, $font, [Drawing.Brushes]::Black, $point, $format)
                [pscustomobject]@{ id = $row.id; text = $row.text; centerY = $centerY }
            }
            finally { $font.Dispose() }
        }
        $base = Join-Path $destination $Name
        $bitmap.Save("$base.png", [Drawing.Imaging.ImageFormat]::Png)
        [IO.File]::WriteAllText("$base.json", (ConvertTo-Json -InputObject $labels), [Text.UTF8Encoding]::new($false))
        Write-Output "$base.png ($($Rows.Count) rows)  $base.json"
    }
    finally {
        $format.Dispose()
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

foreach ($language in 'en', 'ja') {
    $rows = @($inputs | Where-Object { $_.id -like "$language*" })
    if ($rows.Count -ne 12) { throw "Expected 12 rows for $language in $source" }
    New-OcrSample -Name $language -Rows $rows
}
New-OcrSample -Name 'mixed' -Rows $mixedRows
