/* Cloud pre Windows – rozhranie klienta (panel pri hodinách, predvoľby, prihlásenie).
 * Beží vo WebView2; hostiteľ posiela {type:'state', …} a ďalšie správy, stránka posiela príkazy cez postMessage.
 * Mimo aplikácie (testy) sa dá podstrčiť window.__cloudHost s rovnakým rozhraním.
 */
(function () {
  'use strict';
  const host = (window.chrome && window.chrome.webview) || window.__cloudHost || { postMessage() {}, addEventListener() {} };
  const view = new URLSearchParams(location.search).get('view') || 'panel';
  const app = document.getElementById('app');
  const modal = document.getElementById('modal');
  let S = null; // posledný stav od hostiteľa
  let lastState = '', pending = false;
  let folders = null; // zložky v Cloude [{id, path}]
  const ui = { tab: 'activity', section: new URLSearchParams(location.search).get('section') || 'pc', upload: null, edit: null, login: {}, busy: false };

  const send = (type, data) => host.postMessage(Object.assign({ type }, data || {}));
  const esc = (s) => String(s == null ? '' : s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const $ = (sel, root) => (root || document).querySelector(sel);
  const $$ = (sel, root) => [...(root || document).querySelectorAll(sel)];

  function toast(msg) {
    const t = document.getElementById('toast'); t.textContent = msg; t.hidden = false;
    clearTimeout(toast.h); toast.h = setTimeout(() => (t.hidden = true), 3000);
  }

  // ---------- formátovanie ----------
  function ago(ms) {
    if (!ms) return '';
    const d = (Date.now() - ms) / 1000;
    if (d < 45) return 'práve teraz';
    if (d < 3600) return 'pred ' + Math.max(1, Math.round(d / 60)) + ' min';
    const dt = new Date(ms), now = new Date(), p = (n) => String(n).padStart(2, '0');
    const hm = p(dt.getHours()) + ':' + p(dt.getMinutes());
    if (dt.toDateString() === now.toDateString()) return 'dnes ' + hm;
    const y = new Date(now); y.setDate(now.getDate() - 1);
    if (dt.toDateString() === y.toDateString()) return 'včera ' + hm;
    return dt.getDate() + '. ' + (dt.getMonth() + 1) + '. ' + hm;
  }
  function size(b) {
    if (b == null) return '';
    if (b < 1024) return b + ' B';
    const u = ['kB', 'MB', 'GB', 'TB']; let i = -1;
    do { b /= 1024; i++; } while (b >= 1024 && i < u.length - 1);
    return b.toFixed(b < 10 ? 1 : 0).replace('.', ',') + ' ' + u[i];
  }
  const sec = (n) => n === 1 ? '1 sekunda' : n >= 2 && n <= 4 ? n + ' sekundy' : n + ' sekúnd';
  const plural = (n, one, few, many) => n === 1 ? one : n >= 2 && n <= 4 ? few : many;
  const COLORS = ['#1a73e8', '#188038', '#e37400', '#d93025', '#9334e6', '#007b83', '#c5221f', '#3c4043'];
  function avatar(a, cls) {
    const name = (a && (a.name || a.email)) || '?';
    const ini = name.split(/\s+/).filter(Boolean).slice(0, 2).map((w) => w[0]).join('').toUpperCase();
    let h = 0; for (const ch of (a && a.email) || name) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
    return '<div class="av ' + (cls || '') + '" style="background:' + COLORS[h % COLORS.length] + '">' + esc(ini) + '</div>';
  }
  const EXT = [
    [/^(jpe?g|png|gif|webp|heic|heif|bmp|tiff?|svg)$/, 'bi-file-earmark-image', '#9334e6'],
    [/^(mp4|mov|avi|mkv|webm|m4v)$/, 'bi-file-earmark-play', '#d93025'],
    [/^(mp3|wav|flac|m4a|ogg|aac)$/, 'bi-file-earmark-music', '#e37400'],
    [/^pdf$/, 'bi-file-earmark-pdf', '#d93025'],
    [/^(docx?|odt|rtf)$/, 'bi-file-earmark-word', '#1a73e8'],
    [/^(xlsx?|ods|csv)$/, 'bi-file-earmark-spreadsheet', '#188038'],
    [/^(pptx?|odp)$/, 'bi-file-earmark-slides', '#e37400'],
    [/^(zip|rar|7z|tar|gz)$/, 'bi-file-earmark-zip', '#b06000'],
    [/^(txt|md|log|json|xml|ini)$/, 'bi-file-earmark-text', '#5f6368'],
  ];
  function fileIcon(name) {
    const ext = (String(name).split('.').pop() || '').toLowerCase();
    const m = EXT.find((e) => e[0].test(ext));
    return '<div class="fi" style="color:' + (m ? m[2] : '#5f6368') + '"><i class="bi ' + (m ? m[1] : 'bi-file-earmark') + '"></i></div>';
  }

  // ---------- ponuka ----------
  function menu(anchor, items) {
    closeMenu();
    const m = document.createElement('div'); m.className = 'menu'; m.id = 'menu';
    m.innerHTML = items.map((it, i) => it === '-' ? '<hr>' : it.label ? '<div class="lbl">' + esc(it.label) + '</div>'
      : '<button data-i="' + i + '"><i class="bi ' + it.icon + '"></i><span class="trunc">' + esc(it.text) + '</span></button>').join('');
    document.body.appendChild(m);
    const r = anchor.getBoundingClientRect(), W = innerWidth, H = innerHeight;
    const mw = m.offsetWidth, mh = m.offsetHeight;
    m.style.left = Math.max(8, Math.min(r.right - mw, W - mw - 8)) + 'px';
    m.style.top = (r.bottom + mh + 4 > H ? Math.max(8, r.top - mh - 4) : r.bottom + 4) + 'px';
    m.onclick = (e) => { const b = e.target.closest('button'); if (!b) return; closeMenu(); items[+b.dataset.i].run(); };
    setTimeout(() => document.addEventListener('mousedown', outside), 0);
  }
  function outside(e) { if (!e.target.closest('#menu')) closeMenu(); }
  function closeMenu() {
    const m = $('#menu'); if (m) m.remove(); document.removeEventListener('mousedown', outside);
    if (m && pending) { pending = false; setTimeout(() => { if (!$('#menu')) render(); }, 0); }
  }

  function openModal(html, onMount) {
    modal.innerHTML = '<div class="dlg">' + html + '</div>'; modal.hidden = false;
    modal.onmousedown = (e) => { if (e.target === modal) closeModal(); };
    if (onMount) onMount(modal.firstChild);
  }
  function closeModal() { modal.hidden = true; modal.innerHTML = ''; ui.upload = null; ui.edit = null; }

  // ======================================================================
  // PANEL PRI HODINÁCH
  // ======================================================================
  function statusInfo() {
    const y = S.sync || {};
    if (!S.account) return { cls: 'off', icon: 'bi-person-x', t1: 'Nie si prihlásený', t2: 'Prihlás sa a začni zálohovať' };
    if (y.uploading) return { cls: 'busy', icon: 'bi-arrow-up', t1: 'Nahrávam ' + (y.queue > 1 ? y.queue + ' ' + plural(y.queue, 'súbor', 'súbory', 'súborov') : 'súbor'), t2: y.uploading.name, pct: y.uploading.pct };
    if (!y.enabled) return { cls: 'paused', icon: 'bi-pause-fill', t1: 'Synchronizácia je pozastavená', t2: 'Nové súbory sa nenahrávajú' };
    if (y.offline) return { cls: 'paused', icon: 'bi-wifi-off', t1: 'Čaká na pripojenie', t2: y.offline };
    if (y.errors) return { cls: 'err', icon: 'bi-exclamation-lg', t1: y.errors + ' ' + plural(y.errors, 'súbor sa nepodarilo', 'súbory sa nepodarilo', 'súborov sa nepodarilo') + ' nahrať', t2: 'Klikni sem a skús to znova' };
    if (y.problem) return { cls: 'err', icon: 'bi-exclamation-lg', t1: 'Problém so zálohovaním', t2: y.problem };
    if (y.pending) return { cls: 'busy', icon: 'bi-hourglass-split', t1: 'Čaká na nahratie: ' + y.pending, t2: y.nextIn ? 'Nahrá sa o ' + y.nextIn + ' s' : 'Čoskoro sa nahrá' };
    if (!y.pairs) return { cls: 'off', icon: 'bi-folder-plus', t1: 'Žiadne zložky na zálohovanie', t2: 'Pridaj zložku z počítača' };
    return { cls: '', icon: 'bi-check-lg', t1: 'Všetko je zálohované', t2: y.last ? 'Naposledy skontrolované ' + ago(y.last) : 'Zložky: ' + y.pairs };
  }

  function renderPanel() {
    const keepScroll = $('#pList') ? $('#pList').scrollTop : 0;
    renderPanel0();
    if ($('#pList')) $('#pList').scrollTop = keepScroll;
  }
  function renderPanel0() {
    if (!S) { app.innerHTML = '<div class="empty"><i class="bi bi-arrow-repeat spin"></i></div>'; return; }
    const st = statusInfo(), n = (S.notifications || []).filter((x) => !x.read).length;
    const q = S.quota;
    app.innerHTML = '<div class="panel">'
      + '<div class="ph"><div class="logo"><img src="logo.png" alt="">Cloud</div>'
      + '<button class="ibtn" id="pWeb" title="Otvoriť Cloud v prehliadači"><i class="bi bi-box-arrow-up-right"></i></button>'
      + '<button class="ibtn" id="pFolder" title="Cloud v Prieskumníkovi a zálohované zložky"><i class="bi bi-folder2-open"></i></button>'
      + '<button class="ibtn" id="pMenu" title="Nastavenia"><i class="bi bi-gear"></i></button></div>'
      + '<div class="status ' + st.cls + '" id="pStatus" role="button"><div class="si"><i class="bi ' + st.icon + '"></i></div><div class="st"><div class="t1 trunc">' + esc(st.t1) + '</div>'
      + '<div class="t2 trunc">' + esc(st.t2 || '') + '</div>' + (st.pct != null ? '<div class="bar"><i style="width:' + st.pct + '%"></i></div>' : '') + '</div>'
      + (S.account && S.sync.pairs ? '<button class="ibtn" id="pPause" title="' + (S.sync.enabled ? 'Pozastaviť' : 'Pokračovať') + '"><i class="bi ' + (S.sync.enabled ? 'bi-pause-circle' : 'bi-play-circle') + '"></i></button>' : '') + '</div>'
      + '<div class="tabs"><button class="tab ' + (ui.tab === 'activity' ? 'on' : '') + '" data-tab="activity">Aktivita</button>'
      + '<button class="tab ' + (ui.tab === 'notif' ? 'on' : '') + '" data-tab="notif">Upozornenia' + (n ? '<span class="badge">' + n + '</span>' : '') + '</button></div>'
      + '<div class="list" id="pList">' + (ui.tab === 'activity' ? activityHtml() : notifHtml()) + '</div>'
      + '<div class="quick"><button id="qSnip" title="' + esc(S.snip && S.snip.hotkey ? 'Skratka ' + S.snip.hotkey : '') + '"><i class="bi bi-bounding-box"></i>Výrez</button><button id="qCanvas"><i class="bi bi-camera"></i>Plátno</button><button id="qUpload"><i class="bi bi-cloud-arrow-up"></i>Nahrať</button><button id="qAdd"><i class="bi bi-folder-plus"></i>Zálohovať</button></div>'
      + (S.account ? '<div class="acc" id="pAcc">' + avatar(S.account) + '<div class="tx"><div class="trunc">' + esc(S.account.name || S.account.email) + '</div>'
        + '<div class="q trunc">' + (q && q.quota ? 'Využité ' + esc(q.used_h) + ' z ' + esc(q.quota_h) : q ? 'Využité ' + esc(q.used_h) : esc(S.account.email)) + '</div>'
        + (q && q.quota ? '<div class="qbar ' + (q.used / q.quota > 0.9 ? 'hi' : '') + '"><i style="width:' + Math.min(100, q.used / q.quota * 100).toFixed(1) + '%"></i></div>' : '') + '</div>'
        + '<i class="bi bi-chevron-expand mute"></i></div>'
        : '<div class="acc" id="pLogin"><div class="av" style="background:var(--acc)"><i class="bi bi-person"></i></div><div class="tx">Prihlásiť sa</div></div>')
      + '</div>';
    $('#pWeb').onclick = () => send('open-web');
    $('#pFolder').onclick = (e) => {
      const pairs = S.pairs || [], d = S.drive || {};
      const items = [];
      if (d.enabled) items.push({ icon: 'bi-hdd-network', text: 'Cloud (' + d.letter + ':)', run: () => send('drive-open') });
      else items.push({ icon: 'bi-hdd-network', text: 'Zobraziť Cloud v Prieskumníkovi…', run: () => send('prefs', { section: 'drive' }) });
      if (pairs.length) items.push('-', { label: 'Zálohované zložky' });
      pairs.forEach((p) => items.push({ icon: 'bi-folder', text: p.local, run: () => send('open-local', { path: p.local }) }));
      menu(e.currentTarget, items);
    };
    $('#pMenu').onclick = (e) => menu(e.currentTarget, [
      { icon: 'bi-sliders', text: 'Predvoľby', run: () => send('prefs') },
      { icon: S.sync.enabled ? 'bi-pause-circle' : 'bi-play-circle', text: S.sync.enabled ? 'Pozastaviť synchronizáciu' : 'Pokračovať v synchronizácii', run: () => send('set', { key: 'SyncEnabled', value: !S.sync.enabled }) },
      { icon: 'bi-arrow-repeat', text: 'Synchronizovať teraz', run: () => send('sync-now') },
      { icon: 'bi-journal-text', text: 'Denník', run: () => send('prefs', { section: 'log' }) },
      '-',
      S.update ? { icon: 'bi-stars', text: 'Aktualizovať na ' + S.update, run: () => send('install-update') } : { icon: 'bi-box-arrow-in-down', text: 'Skontrolovať aktualizácie', run: () => send('check-update') },
      { icon: 'bi-power', text: 'Ukončiť Cloud', run: () => send('quit') },
    ]);
    $('#pStatus').onclick = (e) => {
      if (e.target.closest('#pPause')) return;
      if (S.sync && S.sync.errors && !S.sync.problem) send('requeue-all'); else if (!S.account) send('add-account'); else send('prefs', { section: 'pc' });
    };
    if ($('#pPause')) $('#pPause').onclick = () => send('set', { key: 'SyncEnabled', value: !S.sync.enabled });
    $$('.tab').forEach((b) => (b.onclick = () => { ui.tab = b.dataset.tab; renderPanel(); if (ui.tab === 'notif') send('notif-read'); }));
    $('#qCanvas').onclick = () => send('open-canvas');
    $('#qSnip').onclick = () => send('snip');
    $('#qUpload').onclick = () => send('pick-files');
    $('#qAdd').onclick = () => send('prefs', { section: 'pc', add: true });
    if ($('#pAcc')) $('#pAcc').onclick = (e) => menu(e.currentTarget, [{ label: 'Účty' }]
      .concat((S.accounts || []).map((a) => ({ icon: a.current ? 'bi-check2' : 'bi-person', text: a.email + ' · ' + a.host, run: () => a.current || send('switch-account', { key: a.key }) })))
      .concat(['-', { icon: 'bi-person-plus', text: 'Pridať účet', run: () => send('add-account') }, { icon: 'bi-person-gear', text: 'Spravovať účty', run: () => send('prefs', { section: 'account' }) }]));
    if ($('#pLogin')) $('#pLogin').onclick = () => send('add-account');
    $$('[data-act]', app).forEach((b) => (b.onclick = (e) => { e.stopPropagation(); const a = S.activity[+b.dataset.i]; send(b.dataset.act, { path: a.local, link: a.link }); }));
    $$('[data-n]', app).forEach((el) => (el.onclick = () => { const x = S.notifications[+el.dataset.n]; send('open-web', { link: x.link }); }));
    $$('[data-go]', app).forEach((b) => (b.onclick = () => send(b.dataset.go, b.dataset.sec ? { section: b.dataset.sec, add: true } : {})));
  }

  function activityHtml() {
    const y = S.sync || {}, list = S.activity || [];
    let h = '';
    (y.active || []).forEach((u) => {
      h += '<div class="it">' + fileIcon(u.name) + '<div class="tx"><div class="n">' + esc(u.name) + '</div><div class="s">' + esc(u.folder ? 'Nahráva sa do ' + u.folder : 'Nahráva sa') + (u.size ? ' · ' + size(u.size) : '') + '</div></div>'
        + '<div class="end"><div class="ring" style="--p:' + (u.pct || 0) + '"></div></div></div>';
    });
    if (!list.length && !h) {
      return '<div class="empty"><div class="ei"><i class="bi bi-cloud-check"></i></div><b>Zatiaľ tu nič nie je</b>'
        + (y.pairs ? 'Nahraté súbory a screenshoty sa zobrazia tu.' : 'Vyber zložky v počítači, ktoré sa budú samy zálohovať do Cloudu.<button class="btn tonal" data-go="prefs" data-sec="pc"><i class="bi bi-folder-plus"></i>Pridať zložku</button>')
        + '</div>';
    }
    let lastGrp = '';
    list.forEach((a, i) => {
      const grp = new Date(a.time).toDateString() === new Date().toDateString() ? 'Dnes' : 'Staršie';
      if (grp !== lastGrp) { h += '<div class="grp-h">' + grp + '</div>'; lastGrp = grp; }
      const err = a.kind === 'err';
      const what = err ? (a.msg || 'Nepodarilo sa nahrať') : (a.kind === 'ver' ? 'Nová verzia v ' : a.kind === 'shot' ? 'Screenshot v ' : 'Nahraté do ') + (a.folder || 'Môj disk');
      h += '<div class="it">' + fileIcon(a.name) + '<div class="tx"><div class="n" title="' + esc(a.name) + '">' + esc(a.name) + '</div><div class="s ' + (err ? 'err' : '') + '" title="' + esc(what) + '">' + esc(what) + ' · ' + ago(a.time) + '</div></div>'
        + '<div class="end">' + (err ? '<i class="bi bi-exclamation-circle" style="color:var(--err)"></i>' : '<i class="bi bi-check-circle-fill ok"></i>')
        + '<div class="acts">' + (a.local ? '<button class="ibtn" data-act="open-local" data-i="' + i + '" title="Zobraziť v priečinku"><i class="bi bi-folder2-open"></i></button>' : '')
        + (!err ? '<button class="ibtn" data-act="open-web" data-i="' + i + '" title="Otvoriť v Cloude"><i class="bi bi-box-arrow-up-right"></i></button>' : '') + '</div></div></div>';
    });
    return h;
  }

  function notifHtml() {
    const list = S.notifications || [];
    if (!list.length) return '<div class="empty"><div class="ei"><i class="bi bi-bell"></i></div><b>Žiadne upozornenia</b>Keď s tebou niekto niečo zdieľa alebo okomentuje, uvidíš to tu.</div>';
    return list.map((x, i) => '<div class="it ' + (x.read ? '' : 'unread') + '" data-n="' + i + '" role="button"><div class="fi"><i class="bi ' + esc(x.icon || 'bi-bell') + '"></i></div>'
      + '<div class="tx"><div class="n">' + esc(x.title) + '</div><div class="s">' + esc(x.body ? x.body + ' · ' : '') + ago(Date.parse(String(x.date).replace(' ', 'T'))) + '</div></div></div>').join('');
  }

  // ---------- nahratie súborov (výber cieľovej zložky) ----------
  function uploadDialog() {
    const u = ui.upload; if (!u) return;
    const tot = u.files.reduce((s, f) => s + (f.size || 0), 0);
    openModal('<h2>Nahrať do Cloudu</h2><div class="sub">' + u.files.length + ' ' + plural(u.files.length, 'položka', 'položky', 'položiek') + (tot ? ' · ' + size(tot) : '') + '</div>'
      + '<div class="files">' + u.files.slice(0, 50).map((f) => '<div><i class="bi ' + (f.dir ? 'bi-folder' : 'bi-file-earmark') + ' mute"></i><span class="trunc">' + esc(f.name) + '</span></div>').join('') + '</div>'
      + '<label class="fld"><span>Cieľová zložka</span><div class="row"><select class="inp" id="uFolder">' + folderOptions(u.folder) + '</select>'
      + '<button class="ibtn" id="uNew" title="Nová zložka"><i class="bi bi-folder-plus"></i></button></div></label>'
      + '<div class="foot"><button class="btn text" id="uCancel">Zrušiť</button><button class="btn fill" id="uGo"><i class="bi bi-cloud-arrow-up"></i>Nahrať</button></div>', (d) => {
      $('#uCancel', d).onclick = () => { closeModal(); send('upload-cancel'); };
      $('#uGo', d).onclick = () => { send('upload-start', { folder: +$('#uFolder', d).value, files: u.files.map((f) => f.path) }); closeModal(); ui.tab = 'activity'; renderPanel(); };
      $('#uNew', d).onclick = () => newFolder(+$('#uFolder', d).value, (id) => { u.folder = id; uploadDialog(); });
    });
  }
  function folderOptions(sel) {
    if (!folders) return '<option>Načítavam…</option>';
    return folders.map((f) => '<option value="' + f.id + '"' + (f.id === sel ? ' selected' : '') + '>' + esc(f.path) + '</option>').join('');
  }
  function newFolder(parent, done) {
    const parentPath = ((folders || []).find((f) => f.id === parent) || {}).path || 'Môj disk';
    openModal('<h2>Nová zložka</h2><div class="sub">V zložke ' + esc(parentPath) + '</div><label class="fld"><span>Názov</span><input class="inp" id="nfName" autofocus></label>'
      + '<div class="err-msg" id="nfErr"></div><div class="foot"><button class="btn text" id="nfNo">Zrušiť</button><button class="btn fill" id="nfOk">Vytvoriť</button></div>', (d) => {
      const go = () => { const n = $('#nfName', d).value.trim(); if (!n) return; $('#nfOk', d).disabled = true; ui.mkdirDone = done; send('mkdir', { parent, name: n }); };
      $('#nfOk', d).onclick = go; $('#nfName', d).onkeydown = (e) => { if (e.key === 'Enter') go(); };
      $('#nfNo', d).onclick = () => done(parent);
      setTimeout(() => $('#nfName', d).focus(), 30);
    });
  }

  // ======================================================================
  // PREDVOĽBY
  // ======================================================================
  const SECTIONS = [['pc', 'bi-laptop', 'Môj počítač'], ['drive', 'bi-hdd-network', 'Cloud v Prieskumníkovi'], ['account', 'bi-person-circle', 'Účet a úložisko'], ['shots', 'bi-camera', 'Screenshoty'], ['general', 'bi-gear', 'Všeobecné'], ['log', 'bi-journal-text', 'Denník']];

  function renderPrefs() {
    if (!S) return;
    const keep = $('.content') ? $('.content').scrollTop : 0;
    app.innerHTML = '<div class="prefs"><div class="nav"><div class="logo"><img src="logo.png" alt="">Predvoľby</div>'
      + SECTIONS.map((s) => '<button data-sec="' + s[0] + '" class="' + (ui.section === s[0] ? 'on' : '') + '"><i class="bi ' + s[1] + '"></i>' + s[2] + '</button>').join('')
      + '<div class="ver">Cloud pre Windows ' + esc(S.version) + '</div></div><div class="content">' + section() + '</div></div>';
    $$('.nav button').forEach((b) => (b.onclick = () => { ui.section = b.dataset.sec; renderPrefs(); if (ui.section === 'log') send('log'); }));
    $('.content').scrollTop = keep;
    bindSection();
  }

  function sw(key, title, sub, on, dis) {
    return '<label class="sw"><div class="tx">' + esc(title) + (sub ? '<small>' + esc(sub) + '</small>' : '') + '</div><input type="checkbox" class="tg" data-key="' + key + '"' + (on ? ' checked' : '') + (dis ? ' disabled' : '') + '></label>';
  }

  function section() {
    const s = S.settings || {};
    switch (ui.section) {
      case 'pc': {
        const pairs = S.pairs || [];
        return '<h1>Môj počítač</h1><p class="lead">Zložky v tomto počítači, ktoré sa samy zálohujú do Cloudu. Nové a zmenené súbory sa nahrajú po nastavenom čase – čo medzitým zmažeš, nenahrá sa.</p>'
          + '<div class="card">' + (pairs.length ? pairs.map(pairHtml).join('') : '<div class="empty"><div class="ei"><i class="bi bi-folder-plus"></i></div><b>Zatiaľ žiadne zložky</b>Pridaj napríklad Dokumenty, Plochu alebo zložku so screenshotmi.</div>') + '</div>'
          + '<div class="row" style="margin-bottom:24px"><button class="btn fill" id="addPair"><i class="bi bi-plus-lg"></i>Pridať zložku</button><button class="btn outline" id="syncNow"><i class="bi bi-arrow-repeat"></i>Synchronizovať teraz</button></div>'
          + '<div class="card">' + sw('SyncEnabled', 'Synchronizácia zapnutá', 'Vypni, ak chceš nahrávanie dočasne pozastaviť', s.SyncEnabled)
          + sw('UnmeteredOnly', 'Iba na neobmedzenej sieti', 'Nenahrávať cez merané pripojenie (mobilný hotspot, dátový limit)', s.UnmeteredOnly)
          + '<label class="sw"><div class="tx">Pravidelná kontrola<small>Nové súbory sa zistia hneď; kontrola navyše prejde všetky zložky</small></div><select class="inp" style="width:150px" data-key="IntervalMin">'
          + [5, 15, 30, 60, 180].map((m) => '<option value="' + m + '"' + (s.IntervalMin === m ? ' selected' : '') + '>každých ' + (m < 60 ? m + ' min' : m / 60 + ' h') + '</option>').join('') + '</select></label></div>';
      }
      case 'account': {
        const q = S.quota, a = S.account;
        return '<h1>Účet a úložisko</h1><p class="lead">Účty, do ktorých sa zálohuje. Synchronizácia zložiek ide do účtu označeného ako <b>Zálohy</b>.</p>'
          + (a && q ? '<div class="card pad"><div class="mute small">Využité miesto</div><div class="big">' + esc(q.used_h) + '</div><div class="mute">' + (q.quota ? 'z ' + esc(q.quota_h) : 'bez obmedzenia') + '</div>'
            + (q.quota ? '<div class="qbar ' + (q.used / q.quota > 0.9 ? 'hi' : '') + '" style="height:8px;border-radius:4px;margin-top:12px"><i style="width:' + Math.min(100, q.used / q.quota * 100).toFixed(1) + '%"></i></div>' : '')
            + '<div class="row" style="margin-top:16px"><button class="btn tonal" id="openWeb"><i class="bi bi-box-arrow-up-right"></i>Otvoriť Cloud v prehliadači</button><button class="btn text" id="openStorage">Čo zaberá miesto</button></div></div>' : '')
          + '<div class="card">' + (S.accounts || []).map((x) => '<div class="accrow">' + avatar(x, 'lg') + '<div class="tx"><div class="trunc">' + esc(x.name || x.email)
            + (x.current ? '<span class="tag">Aktívny</span>' : '') + (x.sync ? '<span class="tag">Zálohy</span>' : '') + '</div><div class="mute small trunc">' + esc(x.email) + ' · ' + esc(x.host) + '</div></div>'
            + (!x.current ? '<button class="btn text" data-switch="' + esc(x.key) + '">Prepnúť</button>' : '')
            + (!x.sync ? '<button class="btn text" data-syncacc="' + esc(x.key) + '">Zálohovať sem</button>' : '')
            + '<button class="btn text danger" data-logout="' + esc(x.key) + '">Odhlásiť</button></div>').join('') + '</div>'
          + '<button class="btn fill" id="addAcc"><i class="bi bi-person-plus"></i>Pridať účet</button>';
      }
      case 'drive': {
        const d = S.drive || {};
        const st = d.busy ? '<span class="chip busy"><i class="bi bi-arrow-repeat spin"></i>Pripájam…</span>'
          : d.connected ? '<span class="chip ok"><i class="bi bi-check2"></i>Pripojené ako ' + esc(d.letter) + ':</span>'
          : d.enabled ? '<span class="chip err"><i class="bi bi-exclamation-circle"></i>Nepripojené</span>' : '';
        return '<h1>Cloud v Prieskumníkovi</h1><p class="lead">Celý Môj disk ako jednotka v počítači (napr. <b>G:</b>) – súbory otváraš, ukladáš a presúvaš priamo v Prieskumníkovi, Worde či Exceli, bez sťahovania.</p>'
          + '<div class="card pad"><div class="row" style="align-items:flex-start;gap:16px"><div class="fi" style="width:48px;height:48px;border-radius:14px;background:var(--acc-soft);color:var(--on-soft);font-size:24px"><i class="bi bi-hdd-network"></i></div>'
          + '<div style="flex:1;min-width:0"><div style="font-weight:500">' + (d.enabled ? 'Cloud (' + esc(d.letter) + ':)' : 'Jednotka nie je pripojená') + '</div><div class="chips">' + st + '</div>'
          + (d.status ? '<div class="err-msg" style="margin-top:8px">' + esc(d.status) + '</div>' : '')
          + (d.enabled && !d.mine ? '<div class="mute small" style="margin-top:6px">Jednotka patrí inému účtu – odpoj ju a pripoj znova.</div>' : '') + '</div></div>'
          + '<div class="row" style="margin-top:16px;flex-wrap:wrap">'
          + (d.enabled
            ? '<button class="btn fill" id="drOpen"' + (d.busy ? ' disabled' : '') + '><i class="bi bi-folder2-open"></i>Otvoriť ' + esc(d.letter) + ':</button><button class="btn outline" id="drRe"' + (d.busy ? ' disabled' : '') + '><i class="bi bi-arrow-repeat"></i>Pripojiť znova</button><button class="btn text danger" id="drOff"' + (d.busy ? ' disabled' : '') + '>Odpojiť</button>'
            : '<label class="row" style="gap:8px"><span class="mute">Písmeno</span><select class="inp" id="drLetter" style="width:90px">' + (d.letters || []).map((l) => '<option' + (l === 'G' ? ' selected' : '') + '>' + l + '</option>').join('') + '</select></label><button class="btn fill" id="drOn"' + (d.busy ? ' disabled' : '') + '><i class="bi bi-plug"></i>Pripojiť Cloud ako jednotku</button>')
          + '</div></div>'
          + '<div class="card pad"><h3 style="margin-top:0">Dobré vedieť</h3><ul class="mute" style="margin:0;padding-left:18px;line-height:1.7">'
          + '<li>Heslo pre sieťový disk si aplikácia vytvorí sama (nájdeš ho vo webe v Môj účet → Sieťový disk ako „' + esc('Windows · počítač') + '“). Odpojením sa zruší.</li>'
          + '<li>Server musí byť na <b>https</b> s platným certifikátom – Windows cez http heslo neposiela.</li>'
          + '<li>Windows pri sieťovom disku štandardne nedovolí súbory väčšie ako 50 MB – veľké súbory nahrávaj cez zálohovanie zložiek alebo Odoslať do.</li>'
          + '<li>Pripojenie zabezpečuje služba Windows <b>WebClient</b>. Ak pripojenie hlási, že služba nebeží, spusti ju v Službách (nastav Automaticky).</li>'
          + '<li>Súbory sa nesťahujú do počítača – bez internetu jednotka nefunguje. Na prácu offline použi zálohovanie zložiek.</li></ul></div>';
      }
      case 'shots':
        return '<h1>Screenshoty</h1><p class="lead">Po stlačení <b>PrtScn</b>, <b>Win+Shift+S</b> alebo v Nástroji na vystrihovanie sa snímka otvorí na plátne – označíš, orežeš, rozmažeš a pošleš ďalej.</p>'
          + '<div class="card">' + sw('ShotsEnabled', 'Zachytávať screenshoty', 'Otvorí ich na plátne Cloudu', s.ShotsEnabled)
          + '<label class="sw"><div class="tx">Čo zachytávať<small>Iba screenshoty alebo každý obrázok skopírovaný do schránky</small></div><select class="inp" style="width:220px" data-key="ShotsMode"' + (s.ShotsEnabled ? '' : ' disabled') + '>'
          + '<option value="0"' + (s.ShotsMode === 0 ? ' selected' : '') + '>Iba screenshoty</option><option value="1"' + (s.ShotsMode === 1 ? ' selected' : '') + '>Každý obrázok v schránke</option></select></label>'
          + sw('ShotsOpen', 'Plátno otvoriť hneď', 'Inak sa zobrazí len upozornenie pri hodinách', s.ShotsOpen, !s.ShotsEnabled)
          + sw('ShotsFolder', 'Sledovať zložku Snímky obrazovky', 'Win+PrtScn ukladá snímky do Obrázky\\Snímky obrazovky', s.ShotsFolder, !s.ShotsEnabled)
          + sw('ShotsAutoUpload', 'Každý screenshot hneď nahrať do Cloudu', 'Pôvodná snímka sa uloží do zvolenej zložky', s.ShotsAutoUpload, !s.ShotsEnabled)
          + '<label class="sw"><div class="tx">Zložka pre screenshoty<small>Sem nahrá aj tlačidlo Nahrať na plátne</small></div><select class="inp" style="width:260px" data-key="ShotsUploadFolder"' + (s.ShotsEnabled ? '' : ' disabled') + '>' + folderOptions(s.ShotsUploadFolder) + '</select></label></div>'
          + '<div class="card">' + '<label class="sw"><div class="tx">Skratka pre výrez obrazovky<small>' + (S.snip && S.snip.error ? '<span style="color:var(--err)">Skratku ' + esc(S.snip.error) + ' používa iný program – vyber inú</span>' : 'Vyberieš oblasť myšou a otvorí sa rovno na plátne') + '</small></div><select class="inp" style="width:180px" data-key="SnipHotkey">'
          + ((S.snip && S.snip.options) || []).map((o) => '<option value="' + esc(o) + '"' + ((S.snip.hotkey || '') === o ? ' selected' : '') + '>' + (o ? esc(o) : 'Vypnutá') + '</option>').join('') + '</select></label></div>'
          + '<div class="row"><button class="btn tonal" id="openCanvas"><i class="bi bi-camera"></i>Otvoriť plátno</button><button class="btn outline" id="doSnip"><i class="bi bi-bounding-box"></i>Výrez teraz</button></div>';
      case 'general':
        return '<h1>Všeobecné</h1><p class="lead">Cloud beží v lište pri hodinách. Kliknutím naň otvoríš tento panel s aktivitou.</p>'
          + '<div class="card">' + sw('Autostart', 'Spúšťať Cloud po prihlásení do Windows', '', s.Autostart)
          + sw('SendTo', 'Odoslať do → Cloud', 'Pravým tlačidlom na súbore alebo zložke ich nahráš do Cloudu', s.SendTo)
          + sw('Notify', 'Upozornenia z Cloudu', 'Zdieľanie, komentáre, nové prihlásenia…', s.Notify)
          + sw('AutoUpdate', 'Automaticky kontrolovať aktualizácie', '', s.AutoUpdate) + '</div>'
          + '<div class="card pad"><div class="row"><div style="flex:1"><div>Cloud pre Windows ' + esc(S.version) + '</div><div class="mute small">' + (S.update ? 'Dostupná verzia ' + esc(S.update) : 'Aplikácia sa aktualizuje sama') + '</div></div>'
          + (S.update ? '<button class="btn fill" id="instUpd">Aktualizovať</button>' : '<button class="btn outline" id="chkUpd">Skontrolovať aktualizácie</button>') + '</div></div>'
          + '<div class="row"><button class="btn text" id="dataDir"><i class="bi bi-folder2"></i>Zložka s dátami aplikácie</button></div>';
      case 'log':
        return '<h1>Denník</h1><p class="lead">Čo aplikácia nahrala a čo sa nepodarilo.</p><div class="card pad log" id="logBox">' + logHtml() + '</div>'
          + '<div class="row"><button class="btn outline" id="requeue"><i class="bi bi-arrow-clockwise"></i>Znova nahrať chybné</button><button class="btn text" id="logFile">Otvoriť súbor denníka</button></div>';
    }
    return '';
  }

  function pairHtml(p, i) {
    const chips = [];
    chips.push('<span class="chip"><i class="bi bi-stopwatch"></i>' + esc(sec(p.delay)) + '</span>');
    if (p.subfolders) chips.push('<span class="chip"><i class="bi bi-diagram-3"></i>s podzložkami</span>');
    if (p.deleteAfter) chips.push('<span class="chip"><i class="bi bi-trash3"></i>po nahratí do Koša</span>');
    if (!p.enabled) chips.push('<span class="chip">pozastavené</span>');
    else if (p.lastError || p.errors) chips.push('<span class="chip err"><i class="bi bi-exclamation-circle"></i>' + esc(p.lastError || ('chyby: ' + p.errors)) + '</span>');
    else if (p.pending) chips.push('<span class="chip busy"><i class="bi bi-hourglass-split"></i>čaká ' + p.pending + '</span>');
    else chips.push('<span class="chip ok"><i class="bi bi-check2"></i>zálohované ' + p.done + '</span>');
    return '<div class="pair ' + (p.enabled ? '' : 'off') + '"><div class="fi"><i class="bi bi-folder-fill"></i></div><div class="tx"><div class="n trunc" title="' + esc(p.local) + '">' + esc(p.name) + '</div>'
      + '<div class="mute small trunc">' + esc(p.local) + ' <i class="bi bi-arrow-right"></i> ' + esc(p.remotePath) + '</div><div class="chips">' + chips.join('') + '</div></div>'
      + '<input type="checkbox" class="tg" data-pair-toggle="' + i + '"' + (p.enabled ? ' checked' : '') + ' title="Zapnuté"><button class="ibtn" data-pair-menu="' + i + '"><i class="bi bi-three-dots-vertical"></i></button></div>';
  }

  function logHtml() {
    const l = S.log || [];
    if (!l.length) return '<div class="mute">Zatiaľ prázdny.</div>';
    return l.map((e) => '<div class="' + (e.ok ? '' : 'e') + '"><span>' + esc(e.ts) + '</span>' + esc(e.msg) + '</div>').join('');
  }

  function bindSection() {
    $$('[data-key]', app).forEach((el) => (el.onchange = () => {
      const v = el.type === 'checkbox' ? el.checked : el.tagName === 'SELECT' && el.dataset.key !== 'SnipHotkey' ? Number(el.value) : el.value;
      S.settings[el.dataset.key] = v; send('set', { key: el.dataset.key, value: v });
      if (el.dataset.key === 'ShotsEnabled') renderPrefs();
    }));
    const on = (id, f) => { const el = document.getElementById(id); if (el) el.onclick = f; };
    on('addPair', () => editPair(null));
    on('syncNow', () => { send('sync-now'); toast('Kontrolujem zložky…'); });
    on('addAcc', () => send('add-account'));
    on('openWeb', () => send('open-web'));
    on('openStorage', () => send('open-web', { link: 'index.php#storage' }));
    on('openCanvas', () => send('open-canvas'));
    on('doSnip', () => send('snip'));
    on('drOn', () => { send('drive-connect', { letter: $('#drLetter').value }); S.drive.busy = true; renderPrefs(); });
    on('drRe', () => { send('drive-connect', { letter: S.drive.letter }); S.drive.busy = true; renderPrefs(); });
    on('drOff', () => confirmBox('Odpojiť jednotku?', 'Cloud zmizne z Prieskumníka. Súbory v Cloude ostanú.', 'Odpojiť', () => send('drive-disconnect')));
    on('drOpen', () => send('drive-open'));
    on('chkUpd', () => { send('check-update'); toast('Kontrolujem…'); });
    on('instUpd', () => send('install-update'));
    on('dataDir', () => send('open-data'));
    on('requeue', () => { send('requeue-all'); toast('Chybné súbory sa nahrajú znova'); });
    on('logFile', () => send('open-logfile'));
    $$('[data-switch]', app).forEach((b) => (b.onclick = () => send('switch-account', { key: b.dataset.switch })));
    $$('[data-syncacc]', app).forEach((b) => (b.onclick = () => send('set', { key: 'SyncOwner', value: b.dataset.syncacc })));
    $$('[data-logout]', app).forEach((b) => (b.onclick = () => confirmBox('Odhlásiť účet?', 'Zálohovanie do tohto účtu sa zastaví. Súbory v Cloude ani v počítači sa nezmažú.', 'Odhlásiť', () => send('logout', { key: b.dataset.logout }))));
    $$('[data-pair-toggle]', app).forEach((t) => (t.onchange = () => send('pair-toggle', { id: S.pairs[+t.dataset.pairToggle].id, value: t.checked })));
    $$('[data-pair-menu]', app).forEach((b) => (b.onclick = () => {
      const p = S.pairs[+b.dataset.pairMenu];
      menu(b, [
        { icon: 'bi-pencil', text: 'Upraviť', run: () => editPair(p) },
        { icon: 'bi-folder2-open', text: 'Otvoriť v Prieskumníkovi', run: () => send('open-local', { path: p.local }) },
        { icon: 'bi-arrow-clockwise', text: 'Znova nahrať chybné', run: () => send('requeue', { id: p.id }) },
        '-',
        { icon: 'bi-x-circle', text: 'Prestať zálohovať', run: () => confirmBox('Prestať zálohovať zložku?', p.local + '\nSúbory v počítači ani v Cloude sa nezmažú.', 'Prestať', () => send('pair-remove', { id: p.id })) },
      ]);
    }));
    if (ui.wantAdd) { ui.wantAdd = false; editPair(null); }
  }

  function confirmBox(title, text, ok, run) {
    openModal('<h2>' + esc(title) + '</h2><div class="sub" style="white-space:pre-line">' + esc(text) + '</div><div class="foot"><button class="btn text" id="cNo">Zrušiť</button><button class="btn fill" id="cOk">' + esc(ok) + '</button></div>', (d) => {
      $('#cNo', d).onclick = closeModal; $('#cOk', d).onclick = () => { closeModal(); run(); };
    });
  }

  function editPair(p, draft) {
    const e = ui.edit = draft || (p ? Object.assign({}, p) : { id: '', local: '', remoteId: 0, remotePath: '', delay: 10, subfolders: true, deleteAfter: false, includeExisting: false, isNew: true });
    if (!folders) send('folders');
    openModal('<h2>' + (e.isNew ? 'Pridať zložku' : 'Upraviť zložku') + '</h2><div class="sub">Zálohovať zložku z počítača do Cloudu</div>'
      + '<label class="fld"><span>Zložka v počítači</span><div class="row"><input class="inp" id="eLocal" value="' + esc(e.local) + '" placeholder="Vyber zložku…" readonly><button class="btn outline" id="ePick">Vybrať…</button></div></label>'
      + '<label class="fld"><span>Zložka v Cloude</span><div class="row"><select class="inp" id="eRemote">' + folderOptions(e.remoteId) + '</select><button class="ibtn" id="eNew" title="Nová zložka"><i class="bi bi-folder-plus"></i></button></div></label>'
      + '<label class="fld"><span id="eDelayL">Počkať pred nahratím: ' + sec(e.delay) + '</span><input type="range" id="eDelay" min="1" max="250" value="' + e.delay + '"></label>'
      + '<div class="mute small" style="margin:-8px 0 8px">Nový alebo zmenený súbor sa nahrá až po tomto čase. Ak ho medzitým zmažeš (napr. nepodarený screenshot), nenahrá sa vôbec.</div>'
      + '<label class="chk"><input type="checkbox" id="eSub"' + (e.subfolders ? ' checked' : '') + '><div>Vrátane podzložiek</div></label>'
      + '<label class="chk"><input type="checkbox" id="eDel"' + (e.deleteAfter ? ' checked' : '') + '><div>Po nahratí presunúť do Koša<small>Uvoľní miesto v počítači – súbor ostane v Cloude</small></div></label>'
      + (e.isNew ? '<label class="chk"><input type="checkbox" id="eEx"><div>Nahrať aj súbory, ktoré už v zložke sú<small>Inak sa budú nahrávať len nové</small></div></label>' : '')
      + '<div class="err-msg" id="eErr"></div><div class="foot"><button class="btn text" id="eNo">Zrušiť</button><button class="btn fill" id="eOk">' + (e.isNew ? 'Pridať' : 'Uložiť') + '</button></div>', (d) => {
      $('#ePick', d).onclick = () => send('pick-folder', { path: $('#eLocal', d).value });
      $('#eDelay', d).oninput = (ev) => { e.delay = +ev.target.value; $('#eDelayL', d).textContent = 'Počkať pred nahratím: ' + sec(e.delay); };
      $('#eNew', d).onclick = () => {
        e.local = $('#eLocal', d).value; e.subfolders = $('#eSub', d).checked; e.deleteAfter = $('#eDel', d).checked;
        newFolder(+$('#eRemote', d).value, (id) => { e.remoteId = id; editPair(p, e); });
      };
      $('#eNo', d).onclick = closeModal;
      $('#eOk', d).onclick = () => {
        e.local = $('#eLocal', d).value.trim();
        if (!e.local) { $('#eErr', d).textContent = 'Vyber zložku v počítači.'; return; }
        const sel = $('#eRemote', d); if (!folders) { $('#eErr', d).textContent = 'Zložky v Cloude sa ešte načítavajú.'; return; }
        e.remoteId = +sel.value; e.remotePath = sel.options[sel.selectedIndex].text;
        e.subfolders = $('#eSub', d).checked; e.deleteAfter = $('#eDel', d).checked; e.includeExisting = !!($('#eEx', d) && $('#eEx', d).checked);
        send('pair-save', { pair: e });
      };
    });
  }
  // ======================================================================
  // PRIHLÁSENIE
  // ======================================================================
  function renderLogin() {
    const L = ui.login, hist = (S && S.servers) || [];
    app.innerHTML = '<div class="login"><div class="box"><img src="logo.png" alt=""><h1>Prihlásenie</h1><p>Pripoj tento počítač k svojmu Cloudu.</p>'
      + '<label class="fld"><span>Adresa servera</span><input class="inp" id="lServer" list="lHist" placeholder="napr. cloud.mojadomena.sk" value="' + esc(L.server || hist[0] || '') + '"><datalist id="lHist">' + hist.map((h) => '<option value="' + esc(h) + '">').join('') + '</datalist></label>'
      + '<button class="btn fill" id="lSso" style="width:100%;margin:6px 0 2px"><i class="bi bi-fingerprint"></i>Spoločné prihlásenie</button>'
      + '<div class="err-msg" id="lSsoInfo" style="color:inherit;opacity:.7;text-align:center">' + (L.ssoWait ? 'Dokonči prihlásenie v prehliadači…' : 'alebo e-mailom a heslom') + '</div>'
      + '<label class="fld"><span>E-mail</span><input class="inp" id="lEmail" type="email" value="' + esc(L.email || '') + '"></label>'
      + '<label class="fld"><span>Heslo</span><input class="inp" id="lPass" type="password"></label>'
      + '<label class="fld" id="lCodeF"' + (L.needCode ? '' : ' hidden') + '><span>Overovací kód (z aplikácie alebo záložný kód)</span><input class="inp" id="lCode" inputmode="numeric" autocomplete="one-time-code"></label>'
      + '<div class="err-msg" id="lErr">' + esc(L.error || '') + '</div>'
      + '<div class="foot">' + (S && S.accounts && S.accounts.length ? '<button class="btn text" id="lNo">Zrušiť</button>' : '') + '<button class="btn fill" id="lGo">Prihlásiť sa</button></div></div></div>';
    const go = () => {
      const server = $('#lServer').value.trim(), email = $('#lEmail').value.trim(), password = $('#lPass').value, code = L.needCode ? $('#lCode').value.trim() : '';
      if (!server || !email || !password) { $('#lErr').textContent = 'Vyplň adresu servera, e-mail aj heslo.'; return; }
      Object.assign(L, { server, email, error: '' });
      $('#lGo').disabled = true; $('#lGo').innerHTML = '<i class="bi bi-arrow-repeat spin"></i>Prihlasujem…'; $('#lErr').textContent = '';
      send('login', { server, email, password, code });
    };
    $('#lGo').onclick = go;
    $('#lSso').onclick = () => {
      const server = $('#lServer').value.trim();
      if (!server) { $('#lErr').textContent = 'Vyplň adresu servera.'; $('#lServer').focus(); return; }
      Object.assign(L, { server, error: '' }); $('#lErr').textContent = '';
      $('#lSso').disabled = true; $('#lSsoInfo').textContent = 'Otváram prehliadač…';
      send('sso-login', { server });
    };
    $$('.inp', app).forEach((i) => (i.onkeydown = (e) => { if (e.key === 'Enter') go(); }));
    if ($('#lNo')) $('#lNo').onclick = () => send('close');
    setTimeout(() => { const f = L.needCode ? $('#lCode') : !$('#lServer').value ? $('#lServer') : !$('#lEmail').value ? $('#lEmail') : $('#lPass'); f.focus(); }, 50);
  }

  // ======================================================================
  // správy od hostiteľa
  // ======================================================================
  function render() { if ($('#menu')) { pending = true; return; } if (view === 'prefs') renderPrefs(); else if (view === 'login') renderLogin(); else renderPanel(); }

  function onMessage(m) {
    switch (m.type) {
      case 'state': {
        const first = !S;
        const json = JSON.stringify(m.state);
        if (!first && json === lastState) return; // nič sa nezmenilo – neprekresľovať (ponuka a posun ostanú)
        lastState = json; S = m.state;
        if (!first && $('#menu')) { pending = true; return; } // otvorená ponuka – prekreslí sa po jej zavretí
        if (view === 'login' && !first) return;
        if (view === 'prefs' && !first && !modal.hidden) { if (ui.section === 'log') { const b = $('#logBox'); if (b) b.innerHTML = logHtml(); } return; }
        if (first && m.section) ui.section = m.section;
        if (first && m.add) ui.wantAdd = true;
        render();
        if (first && view === 'prefs' && (ui.section === 'shots')) send('folders');
        break;
      }
      case 'section': ui.section = m.section || ui.section; ui.wantAdd = !!m.add; closeModal(); if (S) render(); break;
      case 'folders':
        folders = m.list || [];
        if (!modal.hidden) { const r = $('#eRemote', modal) || $('#uFolder', modal); if (r) { const v = ui.edit ? ui.edit.remoteId : ui.upload ? ui.upload.folder : +r.value; r.innerHTML = folderOptions(v); } }
        if (view === 'prefs' && ui.section === 'shots' && modal.hidden) renderPrefs();
        break;
      case 'mkdir': {
        if (!m.ok) { const e = $('#nfErr', modal); if (e) e.textContent = m.error || 'Zložku sa nepodarilo vytvoriť'; const b = $('#nfOk', modal); if (b) b.disabled = false; return; }
        folders = m.list || folders;
        const done = ui.mkdirDone; ui.mkdirDone = null; if (done) done(m.id);
        break;
      }
      case 'picked': if (ui.edit && m.path) { ui.edit.local = m.path; const l = $('#eLocal', modal); if (l) l.value = m.path; } break;
      case 'pair-saved': if (m.ok) { closeModal(); toast(m.msg || 'Uložené'); } else { const e = $('#eErr', modal); if (e) e.textContent = m.error || 'Chyba'; } break;
      case 'upload': ui.upload = { files: m.files || [], folder: m.folder || 0 }; if (!folders) send('folders'); uploadDialog(); break;
      case 'sso-wait': {
        ui.login.ssoWait = true;
        const i = $('#lSsoInfo'); if (i) i.textContent = 'Dokonči prihlásenie v prehliadači…';
        const s = $('#lSso'); if (s) s.disabled = false;
        break;
      }
      case 'login-result': {
        const L = ui.login;
        if (m.ok) { L.error = ''; return; }
        L.ssoWait = false;
        { const s = $('#lSso'); if (s) s.disabled = false; const i = $('#lSsoInfo'); if (i) i.textContent = 'alebo e-mailom a heslom'; }
        L.error = m.error || 'Prihlásenie zlyhalo';
        $('#lErr').textContent = L.error;
        const b = $('#lGo'); b.disabled = false; b.textContent = 'Prihlásiť sa';
        if (m.needCode && !L.needCode) { L.needCode = true; $('#lCodeF').hidden = false; }
        (L.needCode ? $('#lCode') : $('#lPass')).focus();
        break;
      }
      case 'toast': toast(m.msg); break;
      case 'tab': ui.tab = m.tab || 'activity'; if (S) renderPanel(); break;
    }
  }
  host.addEventListener('message', (e) => onMessage(e.data || {}));
  window.cloudUi = { onMessage, state: () => S, ui };

  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape') { if ($('#menu')) closeMenu(); else if (!modal.hidden) closeModal(); else if (view === 'panel') send('hide'); }
  });
  document.addEventListener('contextmenu', (e) => { if (!e.target.closest('input,textarea')) e.preventDefault(); });
  // relatívne časy v paneli sa obnovia každú minútu
  setInterval(() => { if (view === 'panel' && S && !$('#menu') && modal.hidden) renderPanel(); }, 60000);

  render();
  send('ready', { view });
})();
