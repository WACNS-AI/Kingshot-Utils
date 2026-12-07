// Renders the Kingdom Command (v2 Aurora) brand PNGs and favicon.ico from the SVG sources.
// Called by scripts/brand/render.ps1, which installs @resvg/resvg-js and Pillow first.
// Usage: node render.cjs <repoRoot> <wordmarkFontFiles> [wordmarkFamily]
// The share-card wordmark font is static TTF/OTF files (comma-separated, one per weight; the rasteriser reads no woff2 or variable axes); to change face, pass the files and family name,
// and set font-family in og-default.svg to match. Default family: Inter.
// This script writes img/k (the old img/brand is gone).
const fs = require('fs');
const path = require('path');
const { Resvg } = require('@resvg/resvg-js');

const [, , repo, fontFile, fontFamily = 'Inter'] = process.argv;
const brand = path.join(repo, 'Kingshot-Utils', 'wwwroot', 'img', 'k');
const scratch = path.join(process.env.KC_SCRATCH || process.cwd(), 'png');
fs.mkdirSync(scratch, { recursive: true });

const fontOpts = { fontFiles: fontFile.split(','), loadSystemFonts: false, defaultFontFamily: fontFamily };

// Inner markup of a crest file, without comments, for nesting in a square canvas.
// Brushed lines are dropped at 192 px and below, where they turn to noise.
function crestInner(file, brushed = false) {
  let src = fs.readFileSync(path.join(brand, file), 'utf8').replace(/<!--[\s\S]*?-->/g, '');
  if (!brushed) src = src.replace(/<g id="[^"]*brushed"[\s\S]*?<\/g>\s*/, '');
  return src.replace(/^[\s\S]*?<svg[^>]*>/, '').replace(/<\/svg>\s*$/, '');
}

// Square icon: solid #000000 (Night --k-bg), crest 62% of the canvas height, centred.
function squareIcon(size, file, brushed = false, scale = 0.62) {
  const h = size * scale;
  const w = h * 64 / 72;
  const x = (size - w) / 2;
  const y = (size - h) / 2;
  return `<svg xmlns="http://www.w3.org/2000/svg" width="${size}" height="${size}" viewBox="0 0 ${size} ${size}">
  <rect width="${size}" height="${size}" fill="#000000"/>
  <svg x="${x}" y="${y}" width="${w}" height="${h}" viewBox="0 0 64 72">${crestInner(file, brushed)}</svg>
</svg>`;
}

// Square tab icon on transparency for the .ico: crest 92% of the canvas height.
function icoFrame(size) {
  const h = size * 0.92;
  const w = h * 64 / 72;
  const x = (size - w) / 2;
  const y = (size - h) / 2;
  return `<svg xmlns="http://www.w3.org/2000/svg" width="${size}" height="${size}" viewBox="0 0 ${size} ${size}">
  <svg x="${x}" y="${y}" width="${w}" height="${h}" viewBox="0 0 64 72">${crestInner('favicon.svg')}</svg>
</svg>`;
}

function render(svg, width, out) {
  const r = new Resvg(svg, { fitTo: { mode: 'width', value: width }, font: fontOpts, background: 'rgba(0,0,0,0)' });
  const png = r.render().asPng();
  fs.writeFileSync(out, png);
  console.log(`${path.relative(repo, out)} ${width}px ${png.length} bytes`);
  return out;
}

const pngs = [
  ['apple-touch-icon.png', squareIcon(180, 'mark-on-dark.svg'), 180],
  ['icon-192.png', squareIcon(192, 'mark-on-dark.svg'), 192],
  ['icon-512.png', squareIcon(512, 'mark-on-dark.svg', true), 512],
  // Maskable (PWA): the crest at 0.62 * 0.8 of the height keeps it inside the 80% safe circle a launcher's mask leaves.
  ['icon-maskable-512.png', squareIcon(512, 'mark-on-dark.svg', true, 0.62 * 0.8), 512],
];
for (const [name, svg, w] of pngs) render(svg, w, path.join(brand, name));

const og = fs.readFileSync(path.join(repo, 'scripts', 'brand', 'og-default.svg'), 'utf8').replace('CREST', crestInner('mark-on-dark.svg'));
render(og, 1200, path.join(brand, 'og-default.png'));

for (const s of [16, 32, 48]) render(icoFrame(s), s, path.join(scratch, `ico-${s}.png`));
console.log(`ico frames in ${scratch}`);
