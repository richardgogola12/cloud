/* Cloud pre Windows – plátno na screenshoty.
 * Beží vo WebView2 (komunikácia cez chrome.webview.postMessage) aj v obyčajnom prehliadači (testy).
 * Hostiteľ volá: canvasLoad(dataUrl, name), canvasFolders(list, selectedId), canvasResult(r), canvasToast(msg, err).
 */
(function () {
  'use strict';
  const $ = (id) => document.getElementById(id);
  const cv = $('cv'), ctx = cv.getContext('2d'), stage = $('stage');
  const host = window.chrome && window.chrome.webview ? window.chrome.webview : null;
  const SWATCH = ['#e5484d', '#f59e0b', '#22c55e', '#2563eb', '#a855f7', '#111827', '#ffffff'];

  const st = { tool: 'arrow', color: SWATCH[0], width: 4, fill: false, shots: [], cur: null, view: { s: 1, x: 0, y: 0, fit: true }, sel: -1, drag: null, crop: null, seq: 0 };

  // ---------- pomocné ----------
  const shot = () => st.shots.find((s) => s.id === st.cur) || null;
  function toast(msg, err) {
    const t = $('toast'); t.textContent = msg; t.className = 'toast' + (err ? ' err' : ''); t.hidden = false;
    clearTimeout(toast.h); toast.h = setTimeout(() => { t.hidden = true; }, err ? 5000 : 2200);
  }
  function post(msg) { if (host) host.postMessage(msg); }
  function loadImg(src) {
    return new Promise((ok, no) => { const i = new Image(); i.onload = () => ok(i); i.onerror = () => no(new Error('Obrázok sa nedá načítať')); i.src = src; });
  }
  function toCanvas(img, w, h) {
    const c = document.createElement('canvas'); c.width = w || img.naturalWidth || img.width; c.height = h || img.naturalHeight || img.height;
    c.getContext('2d').drawImage(img, 0, 0); return c;
  }

  // ---------- screenshoty ----------
  async function addShot(dataUrl, name) {
    const img = await loadImg(dataUrl);
    const s = { id: ++st.seq, name: name || ('Screenshot ' + stamp()), base: toCanvas(img), objs: [], hist: [], fut: [], uploaded: false, thumb: dataUrl };
    st.shots.unshift(s);
    if (st.shots.length > 30) st.shots.length = 30;
    select(s.id);
    return s.id;
  }
  function stamp() {
    const d = new Date(), p = (n) => String(n).padStart(2, '0');
    return d.getFullYear() + '-' + p(d.getMonth() + 1) + '-' + p(d.getDate()) + ' ' + p(d.getHours()) + '.' + p(d.getMinutes()) + '.' + p(d.getSeconds());
  }
  function select(id) {
    commitText();
    st.cur = id; st.sel = -1; st.crop = null; $('cropbar').hidden = true;
    st.view.fit = true;
    renderShots(); layout(); ui();
  }
  function removeShot(id) {
    st.shots = st.shots.filter((s) => s.id !== id);
    if (st.cur === id) st.cur = st.shots[0] ? st.shots[0].id : null;
    select(st.cur);
  }
  function renderShots() {
    const box = $('shots'); box.innerHTML = '';
    st.shots.forEach((s) => {
      const d = document.createElement('div'); d.className = 'shot' + (s.id === st.cur ? ' on' : ''); d.title = s.name;
      d.innerHTML = '<img alt=""><button class="x" title="Zavrieť"><i class="bi bi-x"></i></button>' + (s.uploaded ? '<span class="ok"><i class="bi bi-check"></i></span>' : '');
      d.querySelector('img').src = s.thumb;
      d.onclick = (e) => { if (e.target.closest('.x')) removeShot(s.id); else select(s.id); };
      box.appendChild(d);
    });
  }

  // ---------- história ----------
  function snap(s) { return { objs: JSON.stringify(s.objs), base: s.base }; }
  function commit() { const s = shot(); if (!s) return; s.hist.push(s.lastSnap || snap({ objs: [], base: s.base })); s.fut = []; s.lastSnap = snap(s); s.uploaded = false; ui(); }
  function restore(s, sn) { s.objs = JSON.parse(sn.objs); s.base = sn.base; s.lastSnap = snap(s); st.sel = -1; layout(); }
  function undo() { const s = shot(); if (!s || !s.hist.length) return; commitText(); s.fut.push(snap(s)); restore(s, s.hist.pop()); ui(); }
  function redo() { const s = shot(); if (!s || !s.fut.length) return; s.hist.push(snap(s)); restore(s, s.fut.pop()); ui(); }
  // Pred prvou zmenou uložíme východiskový stav.
  function ensureSnap(s) { if (!s.lastSnap) s.lastSnap = snap(s); }

  // ---------- zobrazenie ----------
  function layout() {
    const s = shot();
    $('empty').hidden = !!s; cv.hidden = !s;
    if (!s) return;
    if (cv.width !== s.base.width || cv.height !== s.base.height) { cv.width = s.base.width; cv.height = s.base.height; }
    const W = stage.clientWidth, H = stage.clientHeight, pad = 24;
    // skryté okno (screenshot prišiel, kým bolo plátno zavreté) má nulovú veľkosť – prepočíta sa pri zobrazení
    if (W < 50 || H < 50) { st.view.fit = true; draw(); return; }
    if (st.view.fit) {
      st.view.s = Math.min(1, (W - pad * 2) / s.base.width, (H - pad * 2) / s.base.height);
      st.view.x = Math.round((W - s.base.width * st.view.s) / 2);
      st.view.y = Math.round((H - s.base.height * st.view.s) / 2);
    }
    cv.style.width = s.base.width * st.view.s + 'px'; cv.style.height = s.base.height * st.view.s + 'px';
    cv.style.left = st.view.x + 'px'; cv.style.top = st.view.y + 'px';
    draw();
  }
  function zoomAt(f, cx, cy) {
    const v = st.view, ns = Math.max(0.05, Math.min(8, v.s * f));
    v.x = cx - (cx - v.x) * ns / v.s; v.y = cy - (cy - v.y) * ns / v.s; v.s = ns; v.fit = false; layout();
  }
  function draw() {
    const s = shot(); if (!s) return;
    paint(ctx, s, true);
  }
  function paint(c, s, live) {
    c.clearRect(0, 0, s.base.width, s.base.height);
    c.drawImage(s.base, 0, 0);
    s.objs.forEach((o) => drawObj(c, o, s));
    if (live && st.drag && st.drag.temp) drawObj(c, st.drag.temp, s);
    if (live && st.sel >= 0 && s.objs[st.sel]) {
      const b = bbox(s.objs[st.sel]), k = 1 / st.view.s;
      c.save(); c.setLineDash([6 * k, 4 * k]); c.lineWidth = 1.5 * k; c.strokeStyle = '#2563eb';
      c.strokeRect(b.x - 4 * k, b.y - 4 * k, b.w + 8 * k, b.h + 8 * k); c.restore();
    }
    if (live && st.crop) {
      const r = norm(st.crop);
      c.save(); c.fillStyle = 'rgba(0,0,0,.5)';
      c.fillRect(0, 0, s.base.width, r.y); c.fillRect(0, r.y + r.h, s.base.width, s.base.height - r.y - r.h);
      c.fillRect(0, r.y, r.x, r.h); c.fillRect(r.x + r.w, r.y, s.base.width - r.x - r.w, r.h);
      c.strokeStyle = '#fff'; c.lineWidth = 2 / st.view.s; c.setLineDash([8 / st.view.s, 6 / st.view.s]); c.strokeRect(r.x, r.y, r.w, r.h); c.restore();
    }
  }
  const norm = (r) => ({ x: Math.min(r.x, r.x + r.w), y: Math.min(r.y, r.y + r.h), w: Math.abs(r.w), h: Math.abs(r.h) });

  function drawObj(c, o, s) {
    c.save();
    c.strokeStyle = o.c; c.fillStyle = o.c; c.lineWidth = o.lw; c.lineCap = 'round'; c.lineJoin = 'round';
    switch (o.t) {
      case 'pen': case 'marker':
        if (o.t === 'marker') { c.globalAlpha = 0.38; c.lineCap = 'square'; }
        c.beginPath(); o.pts.forEach((p, i) => (i ? c.lineTo(p[0], p[1]) : c.moveTo(p[0], p[1])));
        if (o.pts.length === 1) c.lineTo(o.pts[0][0] + 0.1, o.pts[0][1]);
        c.stroke(); break;
      case 'line': c.beginPath(); c.moveTo(o.x1, o.y1); c.lineTo(o.x2, o.y2); c.stroke(); break;
      case 'arrow': {
        const a = Math.atan2(o.y2 - o.y1, o.x2 - o.x1), L = Math.hypot(o.x2 - o.x1, o.y2 - o.y1), hl = Math.min(L * 0.6, Math.max(12, o.lw * 4));
        const bx = o.x2 - Math.cos(a) * hl * 0.8, by = o.y2 - Math.sin(a) * hl * 0.8;
        c.beginPath(); c.moveTo(o.x1, o.y1); c.lineTo(bx, by); c.stroke();
        c.beginPath(); c.moveTo(o.x2, o.y2);
        c.lineTo(o.x2 - Math.cos(a - 0.45) * hl, o.y2 - Math.sin(a - 0.45) * hl);
        c.lineTo(o.x2 - Math.cos(a + 0.45) * hl, o.y2 - Math.sin(a + 0.45) * hl);
        c.closePath(); c.fill(); break;
      }
      case 'rect': case 'ellipse': {
        const r = norm(o); c.beginPath();
        if (o.t === 'rect') c.rect(r.x, r.y, r.w, r.h); else c.ellipse(r.x + r.w / 2, r.y + r.h / 2, r.w / 2, r.h / 2, 0, 0, Math.PI * 2);
        if (o.fill) { c.globalAlpha = 0.3; c.fill(); c.globalAlpha = 1; }
        c.stroke(); break;
      }
      case 'text': {
        c.font = '600 ' + o.size + 'px "Segoe UI", sans-serif'; c.textBaseline = 'top';
        const lines = o.s.split('\n');
        c.lineWidth = Math.max(2, o.size / 8); c.strokeStyle = isLight(o.c) ? 'rgba(0,0,0,.75)' : 'rgba(255,255,255,.9)';
        lines.forEach((l, i) => { c.strokeText(l, o.x, o.y + i * o.size * 1.2); c.fillText(l, o.x, o.y + i * o.size * 1.2); });
        break;
      }
      case 'step': {
        c.beginPath(); c.arc(o.x, o.y, o.r, 0, Math.PI * 2); c.fill();
        c.lineWidth = Math.max(2, o.r / 7); c.strokeStyle = '#fff'; c.stroke();
        c.fillStyle = isLight(o.c) ? '#111' : '#fff'; c.font = '700 ' + Math.round(o.r * 1.15) + 'px "Segoe UI", sans-serif';
        c.textAlign = 'center'; c.textBaseline = 'middle'; c.fillText(String(o.n), o.x, o.y + o.r * 0.05); break;
      }
      case 'blur': {
        const r = norm(o); if (r.w < 1 || r.h < 1) break;
        const px = Math.max(6, Math.min(16, Math.round(Math.min(r.w, r.h) / 6)));
        const sw = Math.max(1, Math.round(r.w / px)), sh = Math.max(1, Math.round(r.h / px));
        const tmp = document.createElement('canvas'); tmp.width = sw; tmp.height = sh;
        const t = tmp.getContext('2d'); t.imageSmoothingEnabled = true; t.drawImage(s.base, r.x, r.y, r.w, r.h, 0, 0, sw, sh);
        c.imageSmoothingEnabled = false; c.drawImage(tmp, 0, 0, sw, sh, r.x, r.y, r.w, r.h); break;
      }
    }
    c.restore();
  }
  function isLight(hex) {
    const n = parseInt(hex.slice(1), 16), r = n >> 16, g = (n >> 8) & 255, b = n & 255;
    return (r * 299 + g * 587 + b * 114) / 1000 > 160;
  }
  function bbox(o) {
    if (o.t === 'pen' || o.t === 'marker') {
      let a = 1e9, b = 1e9, c = -1e9, d = -1e9; o.pts.forEach((p) => { a = Math.min(a, p[0]); b = Math.min(b, p[1]); c = Math.max(c, p[0]); d = Math.max(d, p[1]); });
      return { x: a - o.lw / 2, y: b - o.lw / 2, w: c - a + o.lw, h: d - b + o.lw };
    }
    if (o.t === 'line' || o.t === 'arrow') return { x: Math.min(o.x1, o.x2), y: Math.min(o.y1, o.y2), w: Math.abs(o.x2 - o.x1), h: Math.abs(o.y2 - o.y1) };
    if (o.t === 'step') return { x: o.x - o.r, y: o.y - o.r, w: o.r * 2, h: o.r * 2 };
    if (o.t === 'text') {
      ctx.save(); ctx.font = '600 ' + o.size + 'px "Segoe UI", sans-serif';
      const lines = o.s.split('\n'), w = Math.max(...lines.map((l) => ctx.measureText(l).width)); ctx.restore();
      return { x: o.x, y: o.y, w: w, h: lines.length * o.size * 1.2 };
    }
    return norm(o);
  }
  function hit(s, p) {
    const tol = 6 / st.view.s;
    for (let i = s.objs.length - 1; i >= 0; i--) {
      const o = s.objs[i];
      if (o.t === 'line' || o.t === 'arrow') { if (segDist(p, o) <= Math.max(tol, o.lw)) return i; continue; }
      if (o.t === 'pen' || o.t === 'marker') {
        for (let k = 0; k < o.pts.length; k++) { const a = o.pts[k], b = o.pts[k + 1] || a; if (segDist(p, { x1: a[0], y1: a[1], x2: b[0], y2: b[1] }) <= Math.max(tol, o.lw)) return i; }
        continue;
      }
      const b = bbox(o);
      if (p.x >= b.x - tol && p.x <= b.x + b.w + tol && p.y >= b.y - tol && p.y <= b.y + b.h + tol) return i;
    }
    return -1;
  }
  function segDist(p, o) {
    const dx = o.x2 - o.x1, dy = o.y2 - o.y1, L = dx * dx + dy * dy;
    let t = L ? ((p.x - o.x1) * dx + (p.y - o.y1) * dy) / L : 0; t = Math.max(0, Math.min(1, t));
    return Math.hypot(p.x - (o.x1 + t * dx), p.y - (o.y1 + t * dy));
  }
  function moveObj(o, dx, dy) {
    if (o.pts) o.pts.forEach((p) => { p[0] += dx; p[1] += dy; });
    if ('x1' in o) { o.x1 += dx; o.x2 += dx; o.y1 += dy; o.y2 += dy; }
    if ('x' in o) { o.x += dx; o.y += dy; }
  }

  // ---------- myš / pero / dotyk ----------
  function capture(e) { try { cv.setPointerCapture(e.pointerId); } catch (_) { /* syntetické udalosti */ } }
  function pt(e) { const r = cv.getBoundingClientRect(); return { x: (e.clientX - r.left) / st.view.s, y: (e.clientY - r.top) / st.view.s }; }
  const base = () => ({ c: st.color, lw: st.width });

  cv.addEventListener('pointerdown', (e) => {
    const s = shot(); if (!s || e.button > 1) return;
    if (e.button === 1) { st.drag = { pan: true, sx: e.clientX, sy: e.clientY, vx: st.view.x, vy: st.view.y }; capture(e); return; }
    e.preventDefault(); commitText(); ensureSnap(s);
    const p = pt(e); capture(e);
    switch (st.tool) {
      case 'select': {
        st.sel = hit(s, p);
        st.drag = st.sel >= 0 ? { move: true, last: p, moved: false } : { pan: true, sx: e.clientX, sy: e.clientY, vx: st.view.x, vy: st.view.y };
        draw(); ui(); return;
      }
      case 'pen': case 'marker': st.drag = { temp: Object.assign(base(), { t: st.tool, lw: st.tool === 'marker' ? st.width * 4 : st.width, c: st.tool === 'marker' && st.color === '#111827' ? '#fde047' : st.color, pts: [[p.x, p.y]] }) }; break;
      case 'line': case 'arrow': st.drag = { temp: Object.assign(base(), { t: st.tool, x1: p.x, y1: p.y, x2: p.x, y2: p.y }) }; break;
      case 'rect': case 'ellipse': st.drag = { temp: Object.assign(base(), { t: st.tool, x: p.x, y: p.y, w: 0, h: 0, fill: st.fill }) }; break;
      case 'blur': st.drag = { temp: { t: 'blur', x: p.x, y: p.y, w: 0, h: 0 } }; break;
      case 'step': {
        const n = s.objs.filter((o) => o.t === 'step').length + 1;
        s.objs.push({ t: 'step', x: p.x, y: p.y, n: n, c: st.color, r: Math.max(14, st.width * 3.5) }); commit(); draw(); return;
      }
      case 'text': openText(p, null); return;
      case 'crop': st.crop = { x: p.x, y: p.y, w: 0, h: 0 }; st.drag = { crop: true }; $('cropbar').hidden = true; return;
    }
    draw();
  });
  cv.addEventListener('pointermove', (e) => {
    const d = st.drag; if (!d) return;
    if (d.pan) { st.view.x = d.vx + e.clientX - d.sx; st.view.y = d.vy + e.clientY - d.sy; st.view.fit = false; layout(); return; }
    const p = pt(e), s = shot();
    if (d.move) { moveObj(s.objs[st.sel], p.x - d.last.x, p.y - d.last.y); d.last = p; d.moved = true; draw(); return; }
    if (d.crop) { st.crop.w = p.x - st.crop.x; st.crop.h = p.y - st.crop.y; draw(); return; }
    const o = d.temp; if (!o) return;
    if (o.pts) o.pts.push([p.x, p.y]);
    else if ('x1' in o) {
      o.x2 = p.x; o.y2 = p.y;
      if (e.shiftKey) { const a = Math.round(Math.atan2(p.y - o.y1, p.x - o.x1) / (Math.PI / 4)) * (Math.PI / 4), L = Math.hypot(p.x - o.x1, p.y - o.y1); o.x2 = o.x1 + Math.cos(a) * L; o.y2 = o.y1 + Math.sin(a) * L; }
    } else {
      o.w = p.x - o.x; o.h = p.y - o.y;
      if (e.shiftKey && o.t !== 'blur') { const m = Math.max(Math.abs(o.w), Math.abs(o.h)); o.w = Math.sign(o.w || 1) * m; o.h = Math.sign(o.h || 1) * m; }
    }
    draw();
  });
  const up = () => {
    const d = st.drag; st.drag = null; if (!d) return;
    const s = shot();
    if (d.move) { if (d.moved) commit(); return; }
    if (d.crop) { const r = norm(st.crop); if (r.w < 4 || r.h < 4) { st.crop = null; draw(); } else $('cropbar').hidden = false; return; }
    const o = d.temp; if (!o) return;
    const b = bbox(o);
    if (o.t !== 'pen' && o.t !== 'marker' && b.w < 3 && b.h < 3) { draw(); return; }
    if (o.t === 'blur' || o.t === 'rect' || o.t === 'ellipse') Object.assign(o, norm(o));
    s.objs.push(o); commit(); draw();
  };
  cv.addEventListener('pointerup', up);
  cv.addEventListener('pointercancel', up);
  cv.addEventListener('dblclick', (e) => {
    const s = shot(); if (!s) return; const i = hit(s, pt(e));
    if (i >= 0 && s.objs[i].t === 'text') { const o = s.objs[i]; s.objs.splice(i, 1); st.sel = -1; draw(); openText({ x: o.x, y: o.y }, o); }
  });
  stage.addEventListener('wheel', (e) => {
    if (!shot()) return; e.preventDefault();
    const r = stage.getBoundingClientRect();
    if (e.ctrlKey) zoomAt(e.deltaY < 0 ? 1.15 : 1 / 1.15, e.clientX - r.left, e.clientY - r.top);
    else { st.view.x -= e.shiftKey ? e.deltaY : e.deltaX; st.view.y -= e.shiftKey ? 0 : e.deltaY; st.view.fit = false; layout(); }
  }, { passive: false });
  window.addEventListener('resize', () => layout());
  // po zobrazení okna znova rozložiť a prekresliť (WebView2 v skrytom okne nekreslí)
  document.addEventListener('visibilitychange', () => { if (!document.hidden) { layout(); renderShots(); } });
  function refresh() { layout(); renderShots(); ui(); }

  // ---------- text ----------
  let txtEdit = null;
  function openText(p, old) {
    const t = $('txt'), size = old ? old.size : Math.max(18, st.width * 6);
    txtEdit = { x: p.x, y: p.y, size: size, c: old ? old.c : st.color, orig: old };
    t.value = old ? old.s : ''; t.hidden = false;
    t.style.left = st.view.x + p.x * st.view.s + 'px'; t.style.top = st.view.y + p.y * st.view.s + 'px';
    t.style.fontSize = size * st.view.s + 'px'; t.style.color = txtEdit.c; t.style.fontWeight = '600';
    fitText(); t.focus();
  }
  function fitText() { const t = $('txt'); t.style.width = '10px'; t.style.height = '10px'; t.style.width = t.scrollWidth + 12 + 'px'; t.style.height = t.scrollHeight + 'px'; }
  $('txt').addEventListener('input', fitText);
  $('txt').addEventListener('keydown', (e) => { if (e.key === 'Escape' || (e.key === 'Enter' && !e.shiftKey)) { e.preventDefault(); commitText(); } e.stopPropagation(); });
  $('txt').addEventListener('blur', () => commitText());
  function commitText() {
    if (!txtEdit) return;
    const t = $('txt'), s = shot(), v = t.value.replace(/\s+$/, ''), te = txtEdit; txtEdit = null; t.hidden = true;
    if (!s) return;
    if (v) { s.objs.push({ t: 'text', x: te.x, y: te.y, s: v, c: te.c, size: te.size }); commit(); }
    else if (te.orig) commit();
    draw();
  }

  // ---------- orezanie ----------
  function applyCrop() {
    const s = shot(); if (!s || !st.crop) return;
    const r = norm(st.crop), x = Math.max(0, Math.round(r.x)), y = Math.max(0, Math.round(r.y));
    const w = Math.min(s.base.width - x, Math.round(r.w)), h = Math.min(s.base.height - y, Math.round(r.h));
    if (w < 2 || h < 2) return cancelCrop();
    // Vypálime rozmazania do pozadia (pixely mimo výrezu by sa inak stratili) a posunieme objekty.
    const nb = document.createElement('canvas'); nb.width = w; nb.height = h;
    nb.getContext('2d').drawImage(s.base, x, y, w, h, 0, 0, w, h);
    ensureSnap(s);
    s.objs.forEach((o) => moveObj(o, -x, -y));
    s.base = nb; st.crop = null; $('cropbar').hidden = true; st.view.fit = true;
    commit(); setTool(st.prevTool || 'arrow'); layout();
  }
  function cancelCrop() { st.crop = null; $('cropbar').hidden = true; draw(); }
  $('cropok').onclick = applyCrop; $('cropno').onclick = cancelCrop;

  // ---------- export ----------
  function exportPng() {
    const s = shot(); if (!s) return null;
    const c = document.createElement('canvas'); c.width = s.base.width; c.height = s.base.height;
    paint(c.getContext('2d'), s, false);
    return c.toDataURL('image/png');
  }
  function fileName(s) { return s.name.replace(/[\\/:*?"<>|]+/g, '-') + '.png'; }
  async function doCopy() {
    const s = shot(), data = exportPng(); if (!data) return;
    if (host) { post({ type: 'copy', id: s.id, data: data }); return; }
    try { const b = await (await fetch(data)).blob(); await navigator.clipboard.write([new ClipboardItem({ 'image/png': b })]); toast('Skopírované do schránky'); }
    catch (e) { toast('Kopírovanie zlyhalo', true); }
  }
  function doSave() {
    const s = shot(), data = exportPng(); if (!data) return;
    if (host) { post({ type: 'save', id: s.id, data: data, name: fileName(s) }); return; }
    const a = document.createElement('a'); a.href = data; a.download = fileName(s); a.click();
  }
  function doUpload() {
    const s = shot(), data = exportPng(); if (!data) return;
    if (!host) { toast('Nahrávanie funguje v aplikácii Cloud pre Windows', true); return; }
    $('upload').disabled = true;
    post({ type: 'upload', id: s.id, data: data, name: fileName(s), folder: Number($('folder').value || 0) });
  }
  $('copy').onclick = doCopy; $('save').onclick = doSave; $('upload').onclick = doUpload;
  $('undo').onclick = undo; $('redo').onclick = redo;
  $('del').onclick = () => { const s = shot(); if (s && st.sel >= 0) { ensureSnap(s); s.objs.splice(st.sel, 1); st.sel = -1; commit(); draw(); } };
  $('zoomfit').onclick = () => { st.view.fit = true; layout(); };
  $('folder').onchange = () => post({ type: 'folder', folder: Number($('folder').value || 0) });

  // ---------- nástroje / farby ----------
  function setTool(t) {
    commitText(); if (st.tool === 'crop' && t !== 'crop') cancelCrop();
    if (t === 'crop' && st.tool !== 'crop') st.prevTool = st.tool;
    st.tool = t; st.sel = t === 'select' ? st.sel : -1;
    document.querySelectorAll('#tools button').forEach((b) => b.classList.toggle('on', b.dataset.tool === t));
    cv.style.cursor = t === 'select' ? 'default' : t === 'text' ? 'text' : 'crosshair';
    draw(); ui();
  }
  document.querySelectorAll('#tools button').forEach((b) => (b.onclick = () => setTool(b.dataset.tool)));
  function setColor(c) {
    st.color = c; $('color').value = c;
    document.querySelectorAll('#swatches b').forEach((b) => b.classList.toggle('on', b.dataset.c === c));
    const s = shot();
    if (s && st.sel >= 0 && s.objs[st.sel] && s.objs[st.sel].t !== 'blur') { ensureSnap(s); s.objs[st.sel].c = c; commit(); draw(); }
  }
  SWATCH.forEach((c) => { const b = document.createElement('b'); b.dataset.c = c; b.style.background = c; b.title = c; b.onclick = () => setColor(c); $('swatches').appendChild(b); });
  $('color').oninput = (e) => setColor(e.target.value);
  $('width').oninput = (e) => {
    st.width = Number(e.target.value); const s = shot(), o = s && s.objs[st.sel];
    if (o && !['blur', 'step', 'text'].includes(o.t)) { ensureSnap(s); o.lw = o.t === 'marker' ? st.width * 4 : st.width; draw(); }
  };
  $('width').onchange = () => { const s = shot(); if (s && st.sel >= 0) commit(); };
  $('fill').onchange = (e) => { st.fill = e.target.checked; const s = shot(), o = s && s.objs[st.sel]; if (o && (o.t === 'rect' || o.t === 'ellipse')) { ensureSnap(s); o.fill = st.fill; commit(); draw(); } };

  function ui() {
    const s = shot(), has = !!s;
    $('undo').disabled = !(s && s.hist.length); $('redo').disabled = !(s && s.fut.length);
    $('del').disabled = !(s && st.sel >= 0);
    ['copy', 'save', 'zoomfit'].forEach((id) => ($(id).disabled = !has));
    $('upload').disabled = !has || !host;
    $('upload').title = host ? 'Nahrať do Cloudu (Ctrl+U)' : 'Nahrávanie funguje v aplikácii Cloud pre Windows';
  }

  // ---------- klávesnica, vloženie, pretiahnutie ----------
  const KEYS = { v: 'select', p: 'pen', h: 'marker', a: 'arrow', l: 'line', r: 'rect', e: 'ellipse', t: 'text', n: 'step', b: 'blur', c: 'crop' };
  document.addEventListener('keydown', (e) => {
    if (e.target.tagName === 'TEXTAREA' || e.target.tagName === 'SELECT' || e.target.tagName === 'INPUT') return;
    if (!$('lockdlg').hidden) { if (e.key === 'Escape') lockCancel(); return; }
    const k = e.key.toLowerCase();
    if (e.ctrlKey && k === 'z') { e.preventDefault(); e.shiftKey ? redo() : undo(); }
    else if (e.ctrlKey && k === 'y') { e.preventDefault(); redo(); }
    else if (e.ctrlKey && k === 'c') { e.preventDefault(); doCopy(); }
    else if (e.ctrlKey && k === 's') { e.preventDefault(); doSave(); }
    else if (e.ctrlKey && k === 'n') { e.preventDefault(); if (host) post({ type: 'snip' }); }
    else if (e.ctrlKey && k === 'f') { e.preventDefault(); if (!$('fpick').hidden) fOpen(true); }
    else if (e.ctrlKey && k === 'u') { e.preventDefault(); if (!$('upload').disabled) doUpload(); }
    else if (e.ctrlKey && (k === '+' || k === '=')) { e.preventDefault(); zoomAt(1.2, stage.clientWidth / 2, stage.clientHeight / 2); }
    else if (e.ctrlKey && k === '-') { e.preventDefault(); zoomAt(1 / 1.2, stage.clientWidth / 2, stage.clientHeight / 2); }
    else if (k === '0' && !e.ctrlKey) { st.view.fit = true; layout(); }
    else if ((k === 'delete' || k === 'backspace') && st.sel >= 0) { e.preventDefault(); $('del').click(); }
    else if (k === 'enter' && st.crop) applyCrop();
    else if (k === 'escape') { if (st.crop) cancelCrop(); else { st.sel = -1; draw(); ui(); } }
    else if (!e.ctrlKey && !e.altKey && KEYS[k]) setTool(KEYS[k]);
  });
  document.addEventListener('paste', (e) => {
    const it = [...(e.clipboardData ? e.clipboardData.items : [])].find((i) => i.type.startsWith('image/'));
    if (it) { e.preventDefault(); readFile(it.getAsFile(), 'Vložený obrázok ' + stamp()); }
  });
  stage.addEventListener('dragover', (e) => { e.preventDefault(); });
  stage.addEventListener('drop', (e) => {
    e.preventDefault();
    [...e.dataTransfer.files].filter((f) => f.type.startsWith('image/')).forEach((f) => readFile(f, f.name.replace(/\.[^.]+$/, '')));
  });
  function readFile(f, name) { const r = new FileReader(); r.onload = () => addShot(r.result, name); r.readAsDataURL(f); }

  // ---------- API pre hostiteľa ----------
  window.canvasLoad = (dataUrl, name) => addShot(dataUrl, name);
  // ---------- výber zložky s vyhľadávaním ----------
  const fp = { list: [], shown: [], act: 0 };
  const fold = (s) => String(s || '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();
  const fesc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  const fparts = (path) => { const a = String(path).split(/\s*\/\s*/).filter(Boolean); return { name: a.pop() || path, parent: a.join(' / ') }; };
  // zvýrazní hľadané slová (bez ohľadu na diakritiku a veľké písmená)
  function fmark(text, words) {
    if (!words.length) return fesc(text);
    const f = fold(text), hit = new Array(text.length).fill(false);
    for (const w of words) { let i = f.indexOf(w); while (i >= 0) { for (let k = i; k < i + w.length; k++) hit[k] = true; i = f.indexOf(w, i + w.length); } }
    let out = '', on = false;
    for (let i = 0; i < text.length; i++) { if (hit[i] !== on) { out += hit[i] ? '<mark>' : '</mark>'; on = hit[i]; } out += fesc(text[i]); }
    return out + (on ? '</mark>' : '');
  }
  function fRender() {
    const q = fold($('fq').value).trim(), words = q.split(/\s+/).filter(Boolean);
    const cur = $('folder').value;
    fp.shown = fp.list.filter((f) => words.every((w) => fold(f.path).includes(w)));
    // pri hľadaní najprv zložky, ktorých vlastný názov sedí
    if (words.length) fp.shown.sort((a, b) => (words.every((w) => fold(fparts(b.path).name).includes(w)) ? 1 : 0) - (words.every((w) => fold(fparts(a.path).name).includes(w)) ? 1 : 0));
    fp.act = Math.max(0, Math.min(fp.act, fp.shown.length - 1));
    $('flist').innerHTML = fp.shown.map((f, i) => {
      const p = fparts(f.path), isCur = String(f.id) === cur;
      return `<li role="option" data-i="${i}" class="${i === fp.act ? 'act' : ''}${isCur ? ' cur' : ''}" aria-selected="${isCur}">
        <i class="bi ${isCur ? 'bi-check2' : (String(f.id) === '0' ? 'bi-hdd' : 'bi-folder2')}"></i>
        <span class="t"><span class="n">${fmark(p.name, words)}</span>${p.parent ? `<span class="p">${fmark(p.parent, words)}</span>` : ''}</span></li>`;
    }).join('');
    $('fempty').hidden = fp.shown.length > 0;
    const a = $('flist').querySelector('.act'); if (a) a.scrollIntoView({ block: 'nearest' });
  }
  function fOpen(on) {
    $('fpop').hidden = !on; $('folderBtn').classList.toggle('open', on);
    if (on) {
      $('fq').value = '';
      fp.act = Math.max(0, fp.list.findIndex((f) => String(f.id) === $('folder').value));
      fRender(); $('fq').focus();
    }
  }
  function fPick(f) {
    if (!f) return;
    $('folder').value = String(f.id); fLabel(); fOpen(false); $('folderBtn').focus();
    $('folder').dispatchEvent(new Event('change'));
  }
  function fLabel() {
    const f = fp.list.find((x) => String(x.id) === $('folder').value);
    $('folderLbl').textContent = f ? fparts(f.path).name : 'Môj disk';
    $('folderBtn').title = (f ? f.path : 'Môj disk') + ' – zložka v Cloude, kam sa nahrá (Ctrl+F – hľadať)';
  }
  $('folderBtn').addEventListener('click', () => fOpen($('fpop').hidden));
  $('fq').addEventListener('input', () => { fp.act = 0; fRender(); });
  $('fq').addEventListener('keydown', (e) => {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); fp.act = (fp.act + (e.key === 'ArrowDown' ? 1 : -1) + fp.shown.length) % Math.max(1, fp.shown.length); fRender(); }
    else if (e.key === 'Enter') { e.preventDefault(); fPick(fp.shown[fp.act]); }
    else if (e.key === 'Escape') { e.preventDefault(); fOpen(false); $('folderBtn').focus(); }
    e.stopPropagation();
  });
  $('flist').addEventListener('mousedown', (e) => { const li = e.target.closest('li'); if (li) { e.preventDefault(); fPick(fp.shown[+li.dataset.i]); } });
  $('flist').addEventListener('mousemove', (e) => { const li = e.target.closest('li'); if (li && +li.dataset.i !== fp.act) { fp.act = +li.dataset.i; $('flist').querySelectorAll('li').forEach((x, i) => x.classList.toggle('act', i === fp.act)); } });
  document.addEventListener('mousedown', (e) => { if (!$('fpop').hidden && !e.target.closest('#fpick')) fOpen(false); });
  window.addEventListener('blur', () => fOpen(false));

  window.canvasFolders = (list, selected) => {
    const sel = $('folder'); sel.innerHTML = '';
    fp.list = (list || []).map((f) => ({ id: f.id, path: f.path }));
    fp.list.forEach((f) => { const o = document.createElement('option'); o.value = f.id; o.textContent = f.path; sel.appendChild(o); });
    if (selected != null) sel.value = String(selected);
    $('fpick').hidden = !fp.list.length;
    fLabel();
    if (!$('fpop').hidden) fRender();
  };
  window.canvasResult = (r) => {
    if (!$('lockdlg').hidden && (lock.id == null || lock.id === r.id)) lockShow(false);
    ui();
    const s = st.shots.find((x) => x.id === r.id);
    if (r.ok && r.op === 'upload' && s) { s.uploaded = true; renderShots(); }
    if (r.msg) toast(r.msg, !r.ok);
  };
  window.canvasToast = (m, err) => toast(m, err);

  // ---------- heslo k zamknutej zložke (hostiteľ pošle „locked“, odpoveď „unlockpw“) ----------
  const lock = { id: null };
  function lockShow(on) { $('lockdlg').hidden = !on; $('lockform').classList.remove('busy'); $('lockok').disabled = false; if (!on) lock.id = null; }
  window.canvasLocked = (m) => {
    lock.id = m.id;
    $('lockname').textContent = m.name || '';
    $('lockerr').textContent = m.err || ''; $('lockerr').hidden = !m.err;
    lockShow(true);
    $('lockpw').value = ''; setTimeout(() => $('lockpw').focus(), 30);
  };
  $('lockform').addEventListener('submit', (e) => {
    e.preventDefault();
    if (!$('lockpw').value) { $('lockpw').focus(); return; }
    $('lockform').classList.add('busy'); $('lockok').disabled = true; $('lockerr').hidden = true;
    post({ type: 'unlockpw', id: lock.id, password: $('lockpw').value });
  });
  const lockCancel = () => { post({ type: 'unlockpw', id: lock.id, cancel: true }); lockShow(false); };
  $('lockcancel').onclick = lockCancel;
  $('lockpw').addEventListener('keydown', (e) => { if (e.key === 'Escape') { e.preventDefault(); lockCancel(); } e.stopPropagation(); });
  window.canvasState = () => ({ shots: st.shots.length, cur: st.cur, objs: shot() ? shot().objs.length : 0, tool: st.tool, w: shot() ? shot().base.width : 0, h: shot() ? shot().base.height : 0 });
  window.canvasExport = exportPng;

  if (host) host.addEventListener('message', (e) => {
    const m = e.data || {};
    if (m.type === 'image') addShot(m.data, m.name);
    else if (m.type === 'folders') window.canvasFolders(m.list, m.selected);
    else if (m.type === 'result') window.canvasResult(m);
    else if (m.type === 'locked') window.canvasLocked(m);
    else if (m.type === 'shown') { if (m.newest && st.shots[0] && st.cur !== st.shots[0].id) select(st.shots[0].id); else refresh(); }
  });

  $('fpick').hidden = true;
  setTool('arrow'); setColor(st.color); renderShots(); layout(); ui();
  post({ type: 'ready' });
})();
