/* Dekódovanie fotiek HEIC/HEIF (iPhone) mimo hlavného vlákna – libheif (WebAssembly) zo servera, nič z cudzích serverov. */
let M = null;
self.onmessage = async (e) => {
  const { id, buf, lib } = e.data;
  try {
    if (!M) { importScripts(lib); M = self.libheif; if (typeof M === 'function') M = M(); M = await M; }
    const dec = new M.HeifDecoder(), imgs = dec.decode(new Uint8Array(buf));
    if (!imgs || !imgs.length) throw new Error('Súbor HEIC neobsahuje obrázok.');
    const im = imgs.find(i => typeof i.is_primary === 'function' && i.is_primary()) || imgs[0];
    const w = im.get_width(), h = im.get_height();
    const out = await new Promise((res) => im.display({ data: new Uint8ClampedArray(w * h * 4), width: w, height: h }, res));
    imgs.forEach(i => { try { i.free(); } catch (x) {} });
    if (!out) throw new Error('Fotku HEIC sa nepodarilo dekódovať.');
    self.postMessage({ id, w, h, data: out.data.buffer }, [out.data.buffer]);
  } catch (err) { self.postMessage({ id, error: String((err && err.message) || err) }); }
};
