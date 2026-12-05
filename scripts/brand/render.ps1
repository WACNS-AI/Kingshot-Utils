# Rebuilds the Kingdom Command v2 brand rasters from their SVG sources.
# NOTE: Kingshot-Utils/wwwroot/img/brand is FROZEN (old identity, kept until Wave 4, no longer regenerated). This writes img/k only.
#
# Sources (edit these, then run this script):
#   Kingshot-Utils/wwwroot/img/k/mark.svg, mark-on-dark.svg, favicon.svg  (crest)
#   scripts/brand/og-default.svg                                             (1200x630 share card)
# Outputs:
#   Kingshot-Utils/wwwroot/img/k/apple-touch-icon.png (180), icon-192.png, icon-512.png, og-default.png
#   Kingshot-Utils/wwwroot/img/k/favicon.ico (16, 32, 48)
#
# Tools (installed into %TEMP%\kc-brand-build, nothing is added to the repo):
#   Node 18+ with npm:  @resvg/resvg-js@2 renders SVG to PNG.
#   Python 3.11+:       pillow builds the ICO; fonttools + brotli convert the OFL woff2 wordmark font to TTF,
#                       because the rasteriser reads TTF/OTF only. og-default.svg uses Inter from
#                       wwwroot/fonts, cut into static 800 and 400 instances (the rasteriser ignores variable axes); to switch face change $wordmarkWoff2 / $wordmarkFamily below.
#
# Usage (from the repo root):  powershell -ExecutionPolicy Bypass -File scripts/brand/render.ps1
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$work = Join-Path $env:TEMP 'kc-brand-build'
$fonts = Join-Path $repo 'Kingshot-Utils\wwwroot\fonts'
New-Item -ItemType Directory -Force -Path $work | Out-Null
Push-Location $work
try {
    if (-not (Test-Path (Join-Path $work 'node_modules\@resvg\resvg-js'))) {
        npm init -y | Out-Null
        npm install '@resvg/resvg-js@2'
    }
    python -m pip install --quiet pillow fonttools brotli
    $wordmarkWoff2 = 'Inter-Variable.woff2'; $wordmarkFamily = 'Inter'
    python -m fontTools.ttLib.woff2 decompress -o (Join-Path $work 'wordmark-var.ttf') (Join-Path $fonts $wordmarkWoff2)
    foreach ($w in 400, 800) {
        python -m fontTools.varLib.instancer (Join-Path $work 'wordmark-var.ttf') "wght=$w" "opsz=32" -o (Join-Path $work "wordmark-$w.ttf") | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "font instancing failed" }
    }

    # PNGs (crest at 62% of the canvas on #000000) and the OG card; ICO frames go to $work\png.
    $env:NODE_PATH = Join-Path $work 'node_modules'
    $env:KC_SCRATCH = $work
    node (Join-Path $PSScriptRoot 'render.cjs') $repo "$(Join-Path $work 'wordmark-800.ttf'),$(Join-Path $work 'wordmark-400.ttf')" $wordmarkFamily
    if ($LASTEXITCODE -ne 0) { throw "render.cjs failed" }

    # Multi-size ICO from the 16/32/48 frames, then compress the OG card.
    $py = @'
import sys
from PIL import Image
work, out, og = sys.argv[1], sys.argv[2], sys.argv[3]
imgs = [Image.open(f"{work}/png/ico-{s}.png").convert("RGBA") for s in (16, 32, 48)]
imgs[-1].save(out, format="ICO", sizes=[(16, 16), (32, 32), (48, 48)], append_images=imgs[:-1])
print("favicon.ico written")
# The OG card is opaque: store it as 24-bit RGB with the optimiser on (no palette, so the gradients stay band-free).
Image.open(og).convert("RGB").save(og, optimize=True)
print("og-default.png optimised")
'@
    $k = Join-Path $repo 'Kingshot-Utils\wwwroot\img\k'
    $py | python - $work (Join-Path $k 'favicon.ico') (Join-Path $k 'og-default.png')
    if ($LASTEXITCODE -ne 0) { throw "ICO step failed" }
}
finally {
    Pop-Location
}
