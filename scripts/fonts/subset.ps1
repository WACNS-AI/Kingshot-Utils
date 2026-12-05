# Rebuilds the self-hosted woff2 fonts in Kingshot-Utils/wwwroot/fonts from the google/fonts repository (all SIL OFL 1.1).
# Requires Python with fontTools and brotli:  python -m pip install fonttools brotli
# Usage:  pwsh scripts/fonts/subset.ps1 [-Python python] [-Work <temp dir>] [-Only Inter,NotoSansArabic]  (-Only: rebuild just those output names, without the .woff2 suffix)
param(
    [string]$Python = 'python',
    [string[]]$Only = @(),
    [string]$Work = (Join-Path ([IO.Path]::GetTempPath()) 'kc-fonts')
)

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$out = Join-Path $repo 'Kingshot-Utils\wwwroot\fonts'
$raw = 'https://raw.githubusercontent.com/google/fonts/main/ofl'

# Unicode ranges (kept verbatim from the batch-1 brief).
$latin = 'U+0000-00FF,U+0131,U+0152-0153,U+02BB-02BC,U+02C6,U+02DA,U+02DC,U+2000-206F,U+20AC,U+2122,U+2191,U+2193,U+2212,U+2215,U+FEFF,U+FFFD'
# Inter also keeps all four arrows (U+2190-2193): the help texts use them.
$latinUi = $latin + ',U+2190,U+2192'
$arabic = 'U+0600-06FF,U+0750-077F,U+08A0-08FF,U+FB50-FDFF,U+FE70-FEFF,U+200C-200F'

# Noto Sans Arabic leaves Latin to Inter and keeps only ASCII punctuation, digits and the general punctuation Arabic text uses.
$arabicUi = 'U+0020-0040,U+00A0,U+00AB,U+00BB,U+0600-06FF,U+0750-077F,U+08A0-08FF,U+FB50-FDFF,U+FE70-FEFF,U+200C-200F,U+2010-2027,U+2030-2044,U+2212'

# Each entry: upstream folder and file (brackets URL-encoded), the output name, and the ranges kept.
# Variable axes (wght) are kept. JetBrains Mono is Latin only (digits and codes).
# Pin (optional) narrows axes with fontTools.varLib.instancer before subsetting; Css names the stylesheet whose url gets the ?v= hash
# (each a list, default site.css). The v2 faces (Inter, Noto Sans Arabic) feed wwwroot/css/v2/app/01-fonts.css and the licence files below.
$fonts = @(
    @{ Out = 'ReadexPro-Variable.woff2';     Folder = 'readexpro';     File = 'ReadexPro%5BHEXP,wght%5D.ttf'; Ranges = "$latin,$arabic" },
    @{ Out = 'Cinzel-Variable.woff2';        Folder = 'cinzel';        File = 'Cinzel%5Bwght%5D.ttf';         Ranges = $latin },
    @{ Out = 'ReemKufi-Variable.woff2';      Folder = 'reemkufi';      File = 'ReemKufi%5Bwght%5D.ttf';       Ranges = "$arabic,$latin" },
    @{ Out = 'JetBrainsMono-Variable.woff2'; Folder = 'jetbrainsmono'; File = 'JetBrainsMono%5Bwght%5D.ttf';  Ranges = $latin; Css = @('site.css', 'v2/app/01-fonts.css') },
    @{ Out = 'Inter-Variable.woff2';         Folder = 'inter';         File = 'Inter%5Bopsz,wght%5D.ttf';     Ranges = $latinUi; Pin = @('wght=400:900'); Css = @('v2/app/01-fonts.css') },
    @{ Out = 'NotoSansArabic-Variable.woff2'; Folder = 'notosansarabic'; File = 'NotoSansArabic%5Bwdth,wght%5D.ttf'; Ranges = $arabicUi; Pin = @('wdth=100', 'wght=400:900'); Css = @('v2/app/01-fonts.css') }
)

# Licence files: one per family, copied from the same upstream folders.
$licences = @(
    @{ Out = 'Cinzel-OFL.txt';        Folder = 'cinzel' },
    @{ Out = 'ReemKufi-OFL.txt';      Folder = 'reemkufi' },
    @{ Out = 'JetBrainsMono-OFL.txt'; Folder = 'jetbrainsmono' },
    @{ Out = 'Inter-OFL.txt';         Folder = 'inter' },
    @{ Out = 'NotoSansArabic-OFL.txt'; Folder = 'notosansarabic' }
)

New-Item -ItemType Directory -Force -Path $Work, $out | Out-Null

$cssRoot = Join-Path $repo 'Kingshot-Utils\wwwroot\css'
$sheets = @{}
function Get-Sheet([string]$name) {
    if (-not $sheets.ContainsKey($name)) { $sheets[$name] = [IO.File]::ReadAllText((Join-Path $cssRoot $name)) }
    $sheets[$name]
}

foreach ($font in $fonts) {
    if ($Only.Count -gt 0 -and -not ($Only | Where-Object { $font.Out -like "$_-*" })) { continue }
    $src = Join-Path $Work ($font.Folder + '-' + [IO.Path]::GetFileName($font.File.Replace('%5B', '[').Replace('%5D', ']')))
    if (-not (Test-Path $src)) {
        Invoke-WebRequest -Uri "$raw/$($font.Folder)/$($font.File)" -OutFile $src
    }
    $dst = Join-Path $out $font.Out
    if ($font.Pin) {
        $pinned = Join-Path $Work ($font.Folder + '-pinned.ttf')
        & $Python -m fontTools.varLib.instancer $src @($font.Pin) -o $pinned -q
        if ($LASTEXITCODE -ne 0) { throw "instancer failed for $($font.Out)" }
        $src = $pinned
    }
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
    $sheetNames = if ($font.Css) { $font.Css } else { @('site.css') }
    foreach ($sheetName in $sheetNames) {
        $sheets[$sheetName] = [regex]::Replace((Get-Sheet $sheetName), [regex]::Escape($fontUrl) + '(?:\?v=[A-Za-z0-9_-]+)?', $fontUrl + '?v=' + $version)
    }
    Write-Host ("{0}: {1:N0} bytes" -f $font.Out, (Get-Item $dst).Length)
}

foreach ($name in $sheets.Keys) { [IO.File]::WriteAllText((Join-Path $cssRoot $name), $sheets[$name]) }

foreach ($licence in $licences) {
    if ($Only.Count -gt 0 -and -not ($Only | Where-Object { $licence.Out -like "$_-*" })) { continue }
    Invoke-WebRequest -Uri "$raw/$($licence.Folder)/OFL.txt" -OutFile (Join-Path $out $licence.Out)
}

# The old TTF is replaced by the woff2 files; ReadexPro-OFL.txt is already in place.
$oldTtf = Join-Path $out 'ReadexPro-Variable.ttf'
if (Test-Path $oldTtf) { Remove-Item $oldTtf }
