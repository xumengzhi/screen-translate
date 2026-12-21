$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$destination = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts/benchmarks/bilingual/probes'
[void][IO.Directory]::CreateDirectory($destination)

# Keep the first two frames identical except for the dialogue position.
$line = '夜が明けたら、港で会おう。'
$frames = @(
    @{ file = '01-bottom.png';   text = $line;                  x = 640;  y = 626; size = 32 }
    @{ file = '02-overhead.png'; text = $line;                  x = 820;  y = 182; size = 32 }
    @{ file = '03-reply.png';    text = 'えっ、もう行くの？';   x = 352;  y = 262; size = 24 }
    @{ file = '04-menu.png';     text = '字幕の大きさを変える'; x = 1080; y = 108; size = 17 }
    @{ file = '05-kanji.png';    text = '所持金';               x = 118;  y = 64;  size = 20 }
    @{ file = '06-action.png';   text = '装備変更';             x = 1130; y = 658; size = 18 }
)

$labels = foreach ($frame in $frames) {
    $bitmap = [Drawing.Bitmap]::new(1280, 720)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $font = [Drawing.Font]::new('Yu Gothic UI', $frame.size, [Drawing.GraphicsUnit]::Pixel)
    $format = [Drawing.StringFormat]::new()
    $scene = [Drawing.Drawing2D.LinearGradientBrush]::new(
        [Drawing.Rectangle]::new(0, 0, 1280, 720), [Drawing.Color]::MidnightBlue,
        [Drawing.Color]::DarkSlateGray, 90.0)
    try {
        if ($font.Name -ne 'Yu Gothic UI') { throw 'Missing font: Yu Gothic UI' }
        $graphics.FillRectangle($scene, 0, 0, 1280, 720)
        # Two silhouettes give the overhead replies a fixed reference point.
        $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        foreach ($actor in @(@{ x = 820; y = 240 }, @{ x = 352; y = 312 })) {
            $graphics.FillEllipse([Drawing.Brushes]::Black, $actor.x - 44, $actor.y, 88, 100)
            $graphics.FillEllipse([Drawing.Brushes]::Black, $actor.x - 90, $actor.y + 88, 180, 460)
        }

        $graphics.TextRenderingHint = [Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $format.Alignment = $format.LineAlignment = [Drawing.StringAlignment]::Center
        $width = $graphics.MeasureString($frame.text, $font).Width + 36
        $height = $frame.size + 28
        $box = [Drawing.RectangleF]::new($frame.x - $width / 2, $frame.y - $height / 2, $width, $height)
        $graphics.FillRectangle([Drawing.Brushes]::Black, $box)
        $graphics.DrawString($frame.text, $font, [Drawing.Brushes]::White, $box, $format)
        $bitmap.Save((Join-Path $destination $frame.file), [Drawing.Imaging.ImageFormat]::Png)
        [pscustomobject]@{ file = $frame.file; text = $frame.text; centerY = $frame.y }
    }
    finally {
        $scene.Dispose()
        $format.Dispose()
        $font.Dispose()
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}
$path = Join-Path $destination 'labels.json'
[IO.File]::WriteAllText($path, (ConvertTo-Json -InputObject $labels -Compress), [Text.UTF8Encoding]::new($false))
Write-Output "$($labels.Count) Japanese probes: $path"
