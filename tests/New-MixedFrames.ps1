$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$destination = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts/benchmarks/bilingual/multi'
[void][IO.Directory]::CreateDirectory($destination)

# Coordinates are the centers of individual controls, including pairs on the same row.
$frames = @(
    @{
        file = '01-night.png'; sky = 'MidnightBlue'; ground = 'DarkSlateGray'
        menu = 'WhiteSmoke'; ink = 'Black'; menuX = 36
        rows = @(
            @('menu', 196, 104, 28, '旅の記録'),
            @('menu', 196, 172, 22, '地図を開く'),
            @('menu', 196, 230, 22, '持ち物を見る'),
            @('menu', 196, 288, 22, '装備を変える'),
            @('small', 114, 364, 16, '戻る'),
            @('small', 272, 364, 16, '決定'),
            @('hud', 1110, 64, 18, '現在地：東の森'),
            @('subtitle', 640, 604, 32, '夜が明けたら、港で会おう。'),
            @('subtitle', 640, 660, 24, 'ここで少し休もう。')
        )
    }
    @{
        file = '02-day.png'; sky = 'LightSkyBlue'; ground = 'LemonChiffon'
        menu = 'MidnightBlue'; ink = 'White'; menuX = 924
        rows = @(
            @('menu', 1084, 104, 28, '表示設定'),
            @('menu', 1084, 172, 22, '字幕の大きさ'),
            @('menu', 1084, 230, 22, '画面の明るさ'),
            @('menu', 1084, 288, 22, '音量を調整する'),
            @('small', 1002, 364, 17, '取消'),
            @('small', 1160, 364, 17, '保存'),
            @('hud', 170, 64, 18, '次の目的地：港'),
            @('subtitle', 640, 604, 30, 'もうすぐ船が出るよ。'),
            @('subtitle', 640, 660, 24, 'みんな、準備はできた？')
        )
    }
)

$labels = foreach ($frame in $frames) {
    $bitmap = [Drawing.Bitmap]::new(1280, 720)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $format = [Drawing.StringFormat]::new()
    $typographic = [Drawing.StringFormat]::GenericTypographic
    $sky = [Drawing.Drawing2D.LinearGradientBrush]::new(
        [Drawing.Rectangle]::new(0, 0, 1280, 720), [Drawing.Color]::FromName($frame.sky),
        [Drawing.Color]::FromName($frame.ground), 90.0)
    $panel = [Drawing.SolidBrush]::new([Drawing.Color]::FromName($frame.menu))
    $ink = [Drawing.SolidBrush]::new([Drawing.Color]::FromName($frame.ink))
    try {
        $graphics.FillRectangle($sky, 0, 0, 1280, 720)
        $graphics.FillRectangle($panel, $frame.menuX, 60, 320, 350)
        $graphics.FillRectangle($ink, 260, 564, 760, 134)
        $graphics.TextRenderingHint = [Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $format.Alignment = $format.LineAlignment = [Drawing.StringAlignment]::Center
        foreach ($row in $frame.rows) {
            $kind, $x, $y, $size, $text = $row
            $font = [Drawing.Font]::new('Yu Gothic UI', $size, [Drawing.GraphicsUnit]::Pixel)
            try {
                if ($font.Name -ne 'Yu Gothic UI') { throw 'Missing font: Yu Gothic UI' }
                $brush = if ($kind -in 'hud', 'subtitle') { $panel } else { $ink }
                $graphics.DrawString($text, $font, $brush, [Drawing.PointF]::new($x, $y), $format)
                # A nominal one-em line box, excluding the extra GDI+ overhang padding.
                $width = [int]$graphics.MeasureString($text, $font, [Drawing.PointF]::Empty, $typographic).Width
                [pscustomobject]@{
                    file = $frame.file; kind = $kind; text = $text
                    x = [int]($x - $width / 2); y = [int]($y - $size / 2)
                    width = $width; height = $size
                }
            }
            finally { $font.Dispose() }
        }
        $bitmap.Save((Join-Path $destination $frame.file), [Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $ink.Dispose()
        $panel.Dispose()
        $sky.Dispose()
        $typographic.Dispose()
        $format.Dispose()
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}
$path = Join-Path $destination 'labels.json'
[IO.File]::WriteAllText($path, (ConvertTo-Json -InputObject $labels), [Text.UTF8Encoding]::new($false))
Write-Output "$($frames.Count) frames, $($labels.Count) labels: $path"
