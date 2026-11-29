/* Fotky HEIC/HEIF (iPhone) v prehliadači: náhľady, prezeranie aj úprava. Safari ich vie sám, ostatné prehliadače
   (Chrome, Firefox, Android aj aplikácia) cez libheif vo WebAssembly v samostatnom vlákne. */
(function () {
  const isHeic = (it) => !!it && (/^image\/hei[cf]/.test(it.mime || '') || /\.(heic|heif|hif)$/i.test(it.name || ''));
  let worker = null, seq = 0;
  const waits = new Map();
  function getWorker() {
    if (worker) return worker;
    const L = window.CLOUD_LIB || {};
    worker = new Worker(L.heic_worker);
    worker.onmessage = (e) => { const w = waits.get(e.data.id); if (!w) return; waits.delete(e.data.id); e.data.error ? w.rej(new Error(e.data.error)) : w.res(e.data); };
    worker.onerror = (e) => { waits.forEach(w => w.rej(new Error('Dekóder HEIC sa nepodarilo spustiť.'))); waits.clear(); worker = null; };
    return worker;
  }
  const native = (blob) => new Promise((res) => { // Safari (iPhone, Mac) zobrazí HEIC sám
    const u = URL.createObjectURL(blob), i = new Image();
    i.onload = () => res(i.naturalWidth ? i : null); i.onerror = () => { URL.revokeObjectURL(u); res(null); };
    i.src = u;
  });
  let nativeOk = null;
  /** HEIC → canvas (najviac max px na dlhšej strane, 0 = plná veľkosť). */
  async function toCanvas(blob, max = 0) {
    let src = null, w, h;
    if (nativeOk !== false) { src = await native(blob); nativeOk = !!src; if (src) { w = src.naturalWidth; h = src.naturalHeight; } }
    let id = null;
    if (!src) {
      const buf = await blob.arrayBuffer(), L = window.CLOUD_LIB || {};
      const r = await new Promise((res, rej) => { const k = ++seq; waits.set(k, { res, rej }); getWorker().postMessage({ id: k, buf, lib: L.libheif }, [buf]); });
      w = r.w; h = r.h; id = new ImageData(new Uint8ClampedArray(r.data), w, h);
    }
    const k = max && Math.max(w, h) > max ? max / Math.max(w, h) : 1, c = document.createElement('canvas');
    c.width = Math.max(1, Math.round(w * k)); c.height = Math.max(1, Math.round(h * k));
    const x = c.getContext('2d');
    if (id && k === 1) x.putImageData(id, 0, 0);
    else if (id) { const t = document.createElement('canvas'); t.width = w; t.height = h; t.getContext('2d').putImageData(id, 0, 0); x.imageSmoothingQuality = 'high'; x.drawImage(t, 0, 0, c.width, c.height); }
    else { x.imageSmoothingQuality = 'high'; x.drawImage(src, 0, 0, c.width, c.height); URL.revokeObjectURL(src.src); }
    return c;
  }
  const canvasBlob = (c, type = 'image/jpeg', q = 0.92) => new Promise((res, rej) => c.toBlob(b => b ? res(b) : rej(new Error('Obrázok sa nepodarilo vytvoriť.')), type, q));
  async function toBlob(blob, o = {}) { return canvasBlob(await toCanvas(blob, o.max || 0), o.type || 'image/jpeg', o.quality ?? 0.92); }
  async function fetchBlob(url) { const r = await fetch(url, { credentials: 'same-origin' }); if (!r.ok) throw new Error('Súbor sa nepodarilo načítať.'); return r.blob(); }
  /* naposledy zobrazené fotky (rýchle listovanie späť), najviac 6 */
  const cache = new Map();
  async function objectUrl(url, key, max = 4096) {
    if (cache.has(key)) { const v = cache.get(key); cache.delete(key); cache.set(key, v); return v; }
    const p = fetchBlob(url).then(b => toBlob(b, { max })).then(b => URL.createObjectURL(b));
    cache.set(key, p);
    p.catch(() => cache.delete(key));
    while (cache.size > 6) { const [k0, v0] = cache.entries().next().value; cache.delete(k0); v0.then(u => URL.revokeObjectURL(u)).catch(() => {}); }
    return p;
  }
  window.CloudHeic = { isHeic, toCanvas, toBlob, objectUrl, fetchBlob };
})();
