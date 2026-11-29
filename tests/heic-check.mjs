// Skutočné fotky HEIC (iPhone, Samsung, vzorky libheif/Nokia): dekódovanie v Chromiu cez heic.js + libheif zo servera, ako na webe a v aplikácii.
import { chromium } from 'playwright';
import fs from 'fs';
const dir = process.argv[2] || '/tmp/heic';
const files = fs.existsSync(dir) ? fs.readdirSync(dir).filter(f => /\.(heic|heif)$/i.test(f)) : [];
if (!files.length) { console.log('Žiadne vzorky HEIC – preskakujem'); process.exit(0); }
const b = await chromium.launch(); const p = await b.newPage();
p.on('console', m => console.log('  [prehliadač]', m.text()));
await p.goto('http://127.0.0.1:8080/login.php');
await p.evaluate(() => { window.CLOUD_LIB = { libheif: '/assets/vendor/libheif/libheif-wasm/libheif-bundle.js', heic_worker: '/assets/js/heic-worker.js' }; });
await p.addScriptTag({ url: '/assets/js/heic.js' });
let bad = 0;
for (const f of files) {
  const b64 = fs.readFileSync(dir + '/' + f).toString('base64');
  const t0 = Date.now();
  const r = await p.evaluate(async (b64) => {
    try {
      const bin = Uint8Array.from(atob(b64), c => c.charCodeAt(0));
      const c = await CloudHeic.toCanvas(new Blob([bin], { type: 'image/heic' }), 0);
      const thumb = await CloudHeic.toBlob(new Blob([bin], { type: 'image/heic' }), { max: 800, quality: 0.85 });
      return { w: c.width, h: c.height, thumb: thumb.size };
    } catch (e) { return { error: String(e && e.message || e) }; }
  }, b64);
  if (r.error || !r.w) bad++;
  console.log((r.error ? '  ✘ ' : '  ✔ ') + f + ' (' + Math.round(b64.length * 0.75 / 1024) + ' KB): ' + (r.error || r.w + '×' + r.h + ', náhľad ' + Math.round(r.thumb / 1024) + ' KB') + ', ' + (Date.now() - t0) + ' ms');
}
await b.close();
if (bad) { console.log(bad + ' fotiek HEIC sa nepodarilo dekódovať'); process.exit(1); }
