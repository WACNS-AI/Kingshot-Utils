# Rebuilds the self-hosted woff2 fonts in Kingshot-Utils/wwwroot/fonts from the google/fonts repository (all SIL OFL 1.1).
# Requires Python with fontTools and brotli:  python -m pip install fonttools brotli
# Usage:  pwsh scripts/fonts/subset.ps1 [-Python python] [-Work <temp dir>]
param(
    [string]$Python = 'python',
    [string]$Work = (Join-Path ([IO.Path]::GetTempPath()) 'kc-fonts')
)

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$out = Join-Path $repo 'Kingshot-Utils\wwwroot\fonts'
$raw = 'https://raw.githubusercontent.com/google/fonts/main/ofl'

# Unicode ranges (kept verbatim from the batch-1 brief).
$latin = 'U+0000-00FF,U+0131,U+0152-0153,U+02BB-02BC,U+02C6,U+02DA,U+02DC,U+2000-206F,U+20AC,U+2122,U+2191,U+2193,U+2212,U+2215,U+FEFF,U+FFFD'
$arabic = 'U+0600-06FF,U+0750-077F,U+08A0-08FF,U+FB50-FDFF,U+FE70-FEFF,U+200C-200F'

# Each entry: upstream folder and file (brackets URL-encoded), the output name, and the ranges kept.
# Variable axes (wght) are kept. JetBrains Mono is Latin only (digits and codes).
$fonts = @(
    @{ Out = 'ReadexPro-Variable.woff2';     Folder = 'readexpro';     File = 'ReadexPro%5BHEXP,wght%5D.ttf'; Ranges = "$latin,$arabic" },
    @{ Out = 'Cinzel-Variable.woff2';        Folder = 'cinzel';        File = 'Cinzel%5Bwght%5D.ttf';         Ranges = $latin },
    @{ Out = 'ReemKufi-Variable.woff2';      Folder = 'reemkufi';      File = 'ReemKufi%5Bwght%5D.ttf';       Ranges = "$arabic,$latin" },
    @{ Out = 'JetBrainsMono-Variable.woff2'; Folder = 'jetbrainsmono'; File = 'JetBrainsMono%5Bwght%5D.ttf';  Ranges = $latin }
)

# Licence files: one per family, copied from the same upstream folders.
$licences = @(
    @{ Out = 'Cinzel-OFL.txt';        Folder = 'cinzel' },
    @{ Out = 'ReemKufi-OFL.txt';      Folder = 'reemkufi' },
    @{ Out = 'JetBrainsMono-OFL.txt'; Folder = 'jetbrainsmono' }
)

New-Item -ItemType Directory -Force -Path $Work, $out | Out-Null

$cssPath = Join-Path $repo 'Kingshot-Utils\wwwroot\css\site.css'
$css = [IO.File]::ReadAllText($cssPath)

foreach ($font in $fonts) {
    $src = Join-Path $Work ($font.Folder + '-' + [IO.Path]::GetFileName($font.File.Replace('%5B', '[').Replace('%5D', ']')))
    if (-not (Test-Path $src)) {
        Invoke-WebRequest -Uri "$raw/$($font.Folder)/$($font.File)" -OutFile $src
    }
    $dst = Join-Path $out $font.Out
    & $Python -m fontTools.subset $src `
        "--unicodes=$($font.Ranges)" `
        --flavor=woff2 `
        '--layout-features=*' `
        "--output-file=$dst"
    if ($LASTEXITCODE -ne 0) { throw "pyftsubset failed for $($font.Out)" }
    # Match ASP.NET's asp-append-version SHA-256 base64url format so the preloaded URL is reused by CSS.
    $digest = [Security.Cryptography.SHA256]::HashData([IO.File]::ReadAllBytes($dst))
    $version = [Convert]::ToBase64String($digest).TrimEnd('=').Replace('+', '-').Replace('/', '_')
    $fontUrl = '../fonts/' + $font.Out
    $css = [regex]::Replace($css, [regex]::Escape($fontUrl) + '(?:\?v=[A-Za-z0-9_-]+)?', $fontUrl + '?v=' + $version)
    Write-Host ("{0}: {1:N0} bytes" -f $font.Out, (Get-Item $dst).Length)
}

[IO.File]::WriteAllText($cssPath, $css)

foreach ($licence in $licences) {
    Invoke-WebRequest -Uri "$raw/$($licence.Folder)/OFL.txt" -OutFile (Join-Path $out $licence.Out)
}

# The old TTF is replaced by the woff2 files; ReadexPro-OFL.txt is already in place.
$oldTtf = Join-Path $out 'ReadexPro-Variable.ttf'
if (Test-Path $oldTtf) { Remove-Item $oldTtf }
