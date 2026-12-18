/* ==================================================================
 *  Administrácia → Test webu
 *  Kontroly servera (admin.php?ajax=selftest_env) + testy skutočnými HTTP
 *  požiadavkami z prehliadača s dočasnými testovacími účtami (A, B – token
 *  aplikácie, C – neaktívny, D – dvojstupňové overenie). Na konci sa všetko zmaže.
 *  Nič sa neukladá do prehliadača; výsledok posledného testu je na serveri.
 * ================================================================== */
(() => {
  const box = document.getElementById('stCats');
  if (!box) return;
  const C = window.Cloud;
  const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

  /* ---------------- kategórie ---------------- */
  const CATS = [
    { id: 'server', icon: 'bi-cpu', label: 'Server a PHP', desc: 'Verzia PHP, rozšírenia, limity, nástroje.', env: true },
    { id: 'db', icon: 'bi-database', label: 'Databáza', desc: 'Pripojenie, štruktúra, kódovanie, uloženie hesiel.', env: true },
    { id: 'storage', icon: 'bi-hdd', label: 'Úložisko a šifrovanie', desc: 'Zápis, voľné miesto, ochrana pred priamym stiahnutím, šifrovanie, práva súborov.', env: true },
    { id: 'secconf', icon: 'bi-shield-lock', label: 'Bezpečnosť – nastavenia', desc: 'HTTPS, cookie, relácie, inštalátor, 2FA administrátorov, ochrana proti hádaniu hesiel.', env: true },
    { id: 'sechttp', icon: 'bi-shield-exclamation', label: 'Bezpečnosť – citlivé súbory a hlavičky', desc: 'Či sa cez web nedá stiahnuť config, kľúč, úložisko, .git; bezpečnostné hlavičky prehliadača.' },
    { id: 'auth', icon: 'bi-person-lock', label: 'Prihlásenie a oprávnenia', desc: 'Heslá, neaktívne účty, 2FA, odhlásenie, prístup bez prihlásenia, admin práva, CSRF.' },
    { id: 'attack', icon: 'bi-bug', label: 'Útoky – XSS, SQL injection, cesty, nahrávanie', desc: 'Pokusy o útok, ktoré musí server odmietnuť alebo zneškodniť.' },
    { id: 'files', icon: 'bi-folder2-open', label: 'Súbory a zložky', desc: 'Nahrávanie, sťahovanie, verzie, kôš, hľadanie, štítky, miniatúry, ZIP, kvóta, zamknuté zložky.' },
    { id: 'share', icon: 'bi-share', label: 'Zdieľanie a verejné odkazy', desc: 'Oddelenie používateľov, zdieľanie na čítanie a úpravy, odkazy s heslom, platnosťou, nahrávanie hosťa.' },
    { id: 'apps', icon: 'bi-phone', label: 'Aplikácie a sieťový disk', desc: 'Android/Windows API, WebDAV, PWA (manifest, service worker), upozornenia.' },
    { id: 'pages', icon: 'bi-window', label: 'Stránky webu', desc: 'Všetky stránky sa načítajú bez chýb PHP a bez súborov z cudzích serverov.' },
    { id: 'perf', icon: 'bi-speedometer2', label: 'Rýchlosť', desc: 'Odozva API, nahrávanie a sťahovanie, kompresia a cache.' },
    { id: 'ops', icon: 'bi-gear', label: 'Prevádzka', desc: 'E-maily, zálohy, denná údržba, aktualizácie, upratanie po teste.', env: true },
  ];
  const CAT = Object.fromEntries(CATS.map((c) => [c.id, c]));
  const ICON = { ok: 'bi-check-circle-fill', warn: 'bi-exclamation-triangle-fill', fail: 'bi-x-circle-fill', info: 'bi-info-circle-fill', skip: 'bi-dash-circle', run: 'bi-arrow-repeat', wait: 'bi-circle' };
  const WORD = { ok: 'v poriadku', warn: 'upozornenie', fail: 'chyba', info: 'info', skip: 'preskočené' };

  /* ---------------- výsledky a zobrazenie ---------------- */
  let results = []; // {cat,id,name,s,d,fix,ms}
  let running = false;

  function renderCats() {
    box.innerHTML = CATS.map((c) => `
      <section class="card card-soft st-cat" data-cat="${c.id}">
        <div class="st-cat-head">
          <span class="st-cat-ico"><i class="bi ${c.icon}"></i></span>
          <div class="st-cat-txt"><div class="fw-semibold">${esc(c.label)}</div><div class="small text-body-secondary">${esc(c.desc)}</div></div>
          <span class="st-cat-count small" data-count></span>
          <button class="btn btn-sm btn-outline-primary rounded-pill st-cat-run" data-run="${c.id}" title="Spustiť iba túto kategóriu"><i class="bi bi-play-fill"></i><span class="d-none d-sm-inline ms-1">Spustiť</span></button>
        </div>
        <ul class="st-list" data-list></ul>
      </section>`).join('');
  }
  function rowHtml(r) {
    return `<li class="st-row st-${r.s}" data-key="${esc(r.cat + ':' + r.id)}">
      <i class="bi ${ICON[r.s] || ICON.wait} st-ico${r.s === 'run' ? ' st-spin' : ''}" title="${esc(WORD[r.s] || '')}"></i>
      <div class="st-main"><div class="st-name">${esc(r.name)}${r.ms != null && r.s !== 'run' ? `<span class="st-ms">${r.ms < 1000 ? Math.round(r.ms) + ' ms' : (r.ms / 1000).toFixed(1) + ' s'}</span>` : ''}</div>
        ${r.d ? `<div class="st-d">${esc(r.d)}</div>` : ''}
        ${r.fix && (r.s === 'warn' || r.s === 'fail') ? `<div class="st-fix"><i class="bi bi-lightbulb me-1"></i>${r.fix}</div>` : ''}</div></li>`;
  }
  function put(r) {
    const i = results.findIndex((x) => x.cat === r.cat && x.id === r.id);
    if (i >= 0) results[i] = r; else results.push(r);
    const sec = box.querySelector(`[data-cat="${r.cat}"]`); if (!sec) return;
    const list = sec.querySelector('[data-list]');
    const old = list.querySelector(`[data-key="${CSS.escape(r.cat + ':' + r.id)}"]`);
    const tmp = document.createElement('ul'); tmp.innerHTML = rowHtml(r);
    if (old) old.replaceWith(tmp.firstElementChild); else list.appendChild(tmp.firstElementChild);
    catCount(r.cat); summary();
  }
  function catCount(cat) {
    const sec = box.querySelector(`[data-cat="${cat}"]`); if (!sec) return;
    const rs = results.filter((r) => r.cat === cat && r.s !== 'run');
    const f = rs.filter((r) => r.s === 'fail').length, w = rs.filter((r) => r.s === 'warn').length, o = rs.filter((r) => r.s === 'ok').length;
    sec.querySelector('[data-count]').innerHTML = rs.length
      ? `${f ? `<span class="st-chip st-fail">${f}</span>` : ''}${w ? `<span class="st-chip st-warn">${w}</span>` : ''}<span class="st-chip st-ok">${o}</span>` : '';
    sec.classList.toggle('st-has-fail', f > 0);
  }
  function counts() {
    const c = { ok: 0, warn: 0, fail: 0, info: 0, skip: 0 };
    for (const r of results) if (c[r.s] != null) c[r.s]++;
    return c;
  }
  function summary() {
    const c = counts(), el = document.getElementById('stSummary');
    el.classList.remove('d-none');
    el.innerHTML = `<span class="st-chip st-ok"><i class="bi bi-check-circle-fill"></i>${c.ok} v poriadku</span>
      <span class="st-chip st-warn"><i class="bi bi-exclamation-triangle-fill"></i>${c.warn} upozornení</span>
      <span class="st-chip st-fail"><i class="bi bi-x-circle-fill"></i>${c.fail} chýb</span>
      ${c.info ? `<span class="st-chip st-info"><i class="bi bi-info-circle-fill"></i>${c.info} info</span>` : ''}
      ${c.skip ? `<span class="st-chip st-skip"><i class="bi bi-dash-circle"></i>${c.skip} preskočených</span>` : ''}`;
    document.getElementById('stLastProblems')?.remove();
    document.getElementById('stOnlyWrap').classList.remove('d-none');
    document.getElementById('stMore').disabled = !results.length;
  }
  const status = (t) => { document.getElementById('stStatus').textContent = t; };
  function progress(done, total) {
    const p = document.getElementById('stProgress');
    p.classList.toggle('d-none', total === 0);
    p.firstElementChild.style.width = (total ? Math.round(done / total * 100) : 0) + '%';
  }
  document.getElementById('stOnly').addEventListener('change', (e) => box.classList.toggle('st-only', e.target.checked));

  /* ---------------- HTTP ---------------- */
  const ERR_RE = /(Fatal error|Parse error|Warning<\/b>:|Notice<\/b>:|Deprecated<\/b>:|Uncaught |Stack trace:|PDOException|SQLSTATE\[)/;
  async function req(url, o = {}) {
    const h = Object.assign({}, o.headers || {});
    if (o.token) h['X-Cloud-Token'] = o.token;
    let body = o.body;
    if (o.form) {
      body = new FormData();
      for (const [k, v] of Object.entries(o.form)) {
        if (Array.isArray(v)) v.forEach((x) => body.append(k + '[]', x));
        else if (v instanceof Blob) body.append(k, v, v.name || 'blob');
        else if (v != null) body.append(k, String(v));
      }
    }
    const t0 = performance.now();
    const r = await fetch(url, { method: o.method || (o.form ? 'POST' : 'GET'), headers: h, body, credentials: o.cred || 'omit', redirect: o.redirect || 'follow', cache: 'no-store' });
    const buf = o.as === 'buf' ? await r.arrayBuffer() : null;
    const text = buf ? '' : await r.text();
    let json = null; if (!buf) { try { json = JSON.parse(text); } catch (e) {} }
    return { status: r.status, headers: r.headers, text, buf, json, url: r.url, type: r.type, ms: performance.now() - t0 };
  }
  const JSONH = { 'Accept': 'application/json', 'X-Requested-With': 'XMLHttpRequest' };
  /** API ako testovací používateľ (token aplikácie, bez cookies) */
  const api = (u, action, form = {}) => req('api.php?action=' + action, { token: u && u.token, form, headers: JSONH });
  /** API ako ty (administrátor, tvoja relácia) */
  const myApi = (action, form = {}, csrf = C.csrf) => req('api.php?action=' + action, { cred: 'same-origin', form, headers: Object.assign({}, JSONH, csrf ? { 'X-CSRF-Token': csrf } : {}) });
  const adminAjax = async (action, form = {}) => {
    const r = await req('admin.php?ajax=' + action, { cred: 'same-origin', form, headers: Object.assign({ 'X-CSRF-Token': C.csrf }, JSONH) });
    if (!r.json || !r.json.ok) throw new Error((r.json && r.json.error) || 'HTTP ' + r.status);
    return r.json;
  };
  const ok = (r) => !!(r.json && r.json.ok);
  const err = (r) => (r.json && r.json.error) || ('HTTP ' + r.status + (r.text && !r.json ? ': ' + r.text.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ').trim().slice(0, 120) : ''));
  const enc = new TextEncoder();
  const bytes = (n, seed = 7) => { const a = new Uint8Array(n); let x = seed * 2654435761 >>> 0; for (let i = 0; i < n; i++) { x ^= x << 13; x ^= x >>> 17; x ^= x << 5; a[i] = x & 255; } return a; };
  const same = (buf, data) => { const a = new Uint8Array(buf), b = data instanceof Uint8Array ? data : enc.encode(data); if (a.length !== b.length) return false; for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) return false; return true; };

  async function upload(u, folder, name, data, opt = {}) {
    const blob = data instanceof Blob ? data : new Blob([data]);
    const chunk = opt.chunk || 256 * 1024;
    const init = await api(u, 'upload_init', { folder: folder || 0, name, size: blob.size, relpath: opt.rel || '', fkey: opt.fkey || '' });
    if (!ok(init)) return { ok: false, error: err(init), stage: 'init' };
    let off = init.json.received, sent = 0;
    for (;;) {
      const part = blob.slice(off, off + chunk);
      const r = await api(u, 'upload_chunk', { id: init.json.id, offset: off, chunk: new File([part], 'chunk') });
      if (!ok(r)) return { ok: false, error: err(r), stage: 'chunk', id: init.json.id };
      off = r.json.received; sent++;
      if (r.json.done) return { ok: true, file: r.json.file, id: init.json.id };
      if (opt.stopAfter && sent >= opt.stopAfter) return { ok: true, partial: true, id: init.json.id, received: off };
      if (part.size === 0) return { ok: false, error: 'server neukončil nahrávanie' };
    }
  }
  const download = (u, id, extra = '') => req('api.php?action=download&id=' + id + extra, { token: u.token, as: 'buf' });
  const list = async (u, form) => { const r = await api(u, 'list', form); if (!ok(r)) throw new Error('Zoznam: ' + err(r)); return r.json.items || []; };
  const mkdir = async (u, name, parent = 0) => { const r = await api(u, 'mkdir', { parent, name }); if (!ok(r)) throw new Error('Zložka „' + name + '“: ' + err(r)); return r.json.id; };
  const put1 = async (u, folder, name, data) => { const r = await upload(u, folder, name, data); if (!r.ok) throw new Error('Nahratie „' + name + '“: ' + r.error); return r.file.id; };
  const csrfOf = (html) => (html.match(/name="_csrf" value="([a-f0-9]+)"/) || html.match(/name="csrf-token" content="([a-f0-9]+)"/) || [])[1] || '';
  const linkPath = (url) => { try { const u = new URL(url, location.href); return u.pathname.split('/').pop() + u.search; } catch (e) { return url; } };
  const pngBlob = () => new Promise((res) => {
    const c = document.createElement('canvas'); c.width = 320; c.height = 200;
    const g = c.getContext('2d'); const gr = g.createLinearGradient(0, 0, 320, 200); gr.addColorStop(0, '#1a73e8'); gr.addColorStop(1, '#34a853');
    g.fillStyle = gr; g.fillRect(0, 0, 320, 200); g.fillStyle = '#fff'; g.font = 'bold 40px sans-serif'; g.fillText('Test', 110, 115);
    c.toBlob(res, 'image/png');
  });

  /* ---------------- definícia testov z prehliadača ---------------- */
  class Res { constructor(s, d, fix) { this.s = s; this.d = d || ''; this.fix = fix || ''; } }
  const OK = (d) => new Res('ok', d), WARN = (d, fix) => new Res('warn', d, fix), FAIL = (d, fix) => new Res('fail', d, fix), INFO = (d) => new Res('info', d), SKIP = (d) => new Res('skip', d);
  const must = (cond, msg, fix) => { if (!cond) throw new Res('fail', msg, fix); };
  const T = {}; const SETUP = {};
  const test = (cat, id, name, fn) => (T[cat] = T[cat] || []).push({ cat, id, name, fn });

  /* ===== Bezpečnosť – citlivé súbory a hlavičky ===== */
  test('sechttp', 'headers', 'Bezpečnostné hlavičky prehliadača', async () => {
    const r = await req('login.php');
    const h = (k) => r.headers.get(k) || '';
    const miss = [];
    if (!/nosniff/i.test(h('x-content-type-options'))) miss.push('X-Content-Type-Options');
    if (!h('x-frame-options') && !/frame-ancestors/i.test(h('content-security-policy'))) miss.push('X-Frame-Options');
    if (!h('referrer-policy')) miss.push('Referrer-Policy');
    return miss.length ? FAIL('Chýba: ' + miss.join(', '), 'Hlavičky posiela inc/core.php – ak chýbajú, niečo (proxy, CDN) ich odstraňuje.')
      : OK('X-Content-Type-Options, X-Frame-Options, Referrer-Policy' + (h('content-security-policy') ? ', Content-Security-Policy' : ''));
  });
  test('sechttp', 'csp', 'Ochrana proti vloženiu do cudzej stránky (CSP)', async () => {
    const csp = (await req('login.php')).headers.get('content-security-policy') || '';
    return /frame-ancestors/.test(csp) ? OK(csp) : WARN('Content-Security-Policy nie je nastavená.', 'Pridaj hlavičku <code>Content-Security-Policy: frame-ancestors \'self\'; object-src \'none\'; base-uri \'self\'</code>.');
  });
  test('sechttp', 'hsts', 'HSTS – vždy iba HTTPS', async (x) => {
    if (location.protocol !== 'https:') return SKIP('Web je otvorený cez HTTP – HSTS má zmysel iba pri HTTPS.');
    const v = (await req('login.php')).headers.get('strict-transport-security');
    return v ? OK(v) : WARN('Hlavička Strict-Transport-Security chýba.', 'Pridaj ju v nastavení web servera alebo proxy: <code>Strict-Transport-Security: max-age=15552000</code>.');
  });
  test('sechttp', 'powered', 'Server neprezrádza verzie softvéru', async () => {
    const r = await req('login.php');
    const xp = r.headers.get('x-powered-by'), sv = r.headers.get('server') || '';
    if (xp) return WARN('Hlavička X-Powered-By: ' + xp, 'V php.ini nastav <code>expose_php = Off</code>.');
    if (/\d+\.\d+/.test(sv)) return WARN('Hlavička Server prezrádza verziu: ' + sv, 'Apache: <code>ServerTokens Prod</code>, nginx: <code>server_tokens off;</code>');
    return OK(sv ? 'Server: ' + sv : 'Bez údajov o verziách.');
  });
  test('sechttp', 'cookie_js', 'Prihlasovacia cookie nie je dostupná pre JavaScript', async (x) => {
    return document.cookie.split(';').some((c) => c.trim().startsWith(x.session + '='))
      ? FAIL('Cookie ' + x.session + ' je čitateľná z JavaScriptu – pri XSS by sa dala ukradnúť.', 'Cookie musí mať príznak HttpOnly (inc/core.php → session_set_cookie_params).')
      : OK('Cookie ' + x.session + ' má príznak HttpOnly.');
  });
  test('sechttp', 'api_cache', 'Odpovede API sa neukladajú do cache', async () => {
    const r = await myApi('notifications_unread');
    return /no-store/.test(r.headers.get('cache-control') || '') ? OK('Cache-Control: ' + r.headers.get('cache-control')) : WARN('Odpovede API môže uložiť prehliadač alebo proxy: ' + (r.headers.get('cache-control') || 'bez Cache-Control'));
  });
  const PROBES = [
    ['config.php', 'Konfigurácia (heslo k databáze)', /db_(pass|user|name)|<\?php|'storage_path'/, 'fail'],
    ['secret.key.php', 'Tajný kľúč aplikácie', /<\?php|[A-Za-z0-9+\/]{30,}/, 'fail'],
    ['.git/HEAD', 'Git repozitár (.git)', /^ref:|^[0-9a-f]{40}/m, 'fail'],
    ['.git/config', 'Git konfigurácia', /\[core\]|\[remote/, 'fail'],
    ['.env', 'Súbor .env', /^\s*[A-Z_]+=.+/m, 'fail'],
    ['config.php.bak', 'Záloha konfigurácie (.bak)', /db_|<\?php/, 'fail'],
    ['config.php~', 'Záloha konfigurácie (~)', /db_|<\?php/, 'fail'],
    ['phpinfo.php', 'phpinfo()', /phpinfo\(\)|PHP Version|PHP License/, 'fail'],
    ['inc/core.php', 'Zdrojový kód (inc/)', /<\?php|function cfg/, 'fail'],
    ['inc/help/user.php', 'Zdrojový kód (inc/help)', /<\?php/, 'fail'],
    ['install/schema.sql', 'Štruktúra databázy (install/)', /CREATE TABLE/i, 'warn'],
    ['storage/', 'Výpis úložiska', /Index of|<title>Index/i, 'fail'],
    ['storage/sessions/', 'Výpis relácií', /Index of|sess_/i, 'fail'],
    ['.user.ini', 'Nastavenia PHP (.user.ini)', /upload_max_filesize|memory_limit/, 'warn'],
    ['.htaccess', 'Pravidlá Apache (.htaccess)', /RedirectMatch|FilesMatch|Options/, 'warn'],
    ['web.config', 'Pravidlá IIS (web.config)', /<configuration/i, 'warn'],
    ['README.md', 'README.md', /^#|Cloud/m, 'info'],
    ['assets/', 'Výpis priečinka assets/', /Index of|<title>Index/i, 'warn'],
    ['assets/vendor/', 'Výpis priečinka assets/vendor/', /Index of|<title>Index/i, 'warn'],
  ];
  for (const [path, label, re, sev] of PROBES) {
    test('sechttp', 'probe_' + path.replace(/\W+/g, '_'), label + ' – nedostupné cez web', async () => {
      const r = await req(path, { redirect: 'manual' });
      if (r.type === 'opaqueredirect' || r.status === 0) return OK(path + ' → presmerovanie (nie obsah)');
      if (ERR_RE.test(r.text)) return FAIL(path + ' sa dá spustiť priamo a vypíše chybu PHP s cestami na serveri.', 'Zakáž prístup k priečinkom inc/ a storage/ (Apache: <code>AllowOverride All</code>, nginx: <code>location ~ ^/(inc|storage|install)/ { deny all; }</code>) a vypni display_errors.');
      if (r.status >= 500) return WARN(path + ' sa dá spustiť priamo (HTTP ' + r.status + ') – nie je zablokovaný.', 'Zakáž prístup k priečinku v nastavení web servera (Apache: <code>AllowOverride All</code>, nginx: <code>location ~ ^/(inc|storage|install)/ { deny all; }</code>).');
      const leak = r.status >= 200 && r.status < 300 && re.test(r.text);
      if (!leak) return OK(path + ' → HTTP ' + r.status + (r.status === 200 && r.text.trim() === '' ? ' (prázdne)' : ''));
      const fix = path.startsWith('.git') || path === '.env' || /bak|~|phpinfo/.test(path) ? `Zmaž <code>${esc(path)}</code> zo servera (alebo zakáž prístup k nemu).`
        : 'Web server ignoruje ochranné pravidlá. Apache: povoľ <code>AllowOverride All</code>. nginx: <code>location ~ ^/(inc|storage|install|\\.git)/ { deny all; }</code> a <code>location ~ /(config|secret\\.key)\\.php$ { deny all; }</code>.';
      return new Res(sev, path + ' sa dá stiahnuť cez web (HTTP ' + r.status + ').', fix);
    });
  }
  test('sechttp', 'canary', 'Súbory v úložisku sa nedajú stiahnuť priamo', async (x) => {
    if (!x.canary) return SKIP('Skúšobný súbor sa nepodarilo vytvoriť.');
    if (!x.canary.path) return OK('Úložisko je mimo webového priečinka.');
    const r = await req(x.canary.path, { redirect: 'manual' });
    return r.status === 200 && r.text.trim() === x.canary.token
      ? FAIL('Skúšobný súbor z úložiska sa dal stiahnuť: ' + x.canary.path, 'Presuň úložisko mimo webového priečinka (storage_path v config.php) alebo ho zakáž v nastavení web servera.')
      : OK('Priame stiahnutie odmietnuté (HTTP ' + r.status + ').');
  });
  test('sechttp', 'install', 'Inštalátor sa nedá spustiť znova', async () => {
    const r = await req('install/', { redirect: 'manual' });
    if (r.status === 404 || r.status === 403 || r.type === 'opaqueredirect') return OK('install/ → ' + (r.status || 'presmerovanie'));
    if (/už nainštalovaná/i.test(r.text)) return WARN('Inštalátor je zamknutý, ale priečinok install/ ešte existuje.', 'Zmaž priečinok <code>install/</code>.');
    return r.status === 200 && /<form/i.test(r.text) ? FAIL('Inštalátor je dostupný a odomknutý!', 'Okamžite zmaž priečinok <code>install/</code>.') : OK('HTTP ' + r.status);
  });

  /* ===== Prihlásenie a oprávnenia ===== */
  const appLogin = (email, password, code) => req('app.php?action=login', { method: 'POST', body: JSON.stringify({ email, password, device: 'Test webu', code }), headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' } });
  test('auth', 'login_ok', 'Prihlásenie správnym heslom', async (x) => {
    const r = await appLogin(x.u.a.email, x.u.a.pass);
    must(ok(r) && /^[a-f0-9]{64}$/.test(r.json.token || ''), 'Prihlásenie zlyhalo: ' + err(r));
    x.tmpToken = r.json.token;
    const me = await req('app.php?action=me', { token: r.json.token, headers: JSONH });
    must(me.status === 200 && me.json && me.json.user && me.json.user.email === x.u.a.email, 'Token nefunguje: ' + err(me));
    return OK('Token aplikácie funguje (' + Math.round(r.ms) + ' ms – overenie hesla).');
  });
  test('auth', 'login_bad', 'Zlé heslo sa odmietne', async (x) => {
    const r = await appLogin(x.u.a.email, x.u.a.pass + 'x');
    must(!ok(r) && !(r.json && r.json.token), 'Prihlásenie so zlým heslom prešlo!');
    const r2 = await appLogin('nikto-' + x.run + '@cloud-selftest.invalid', 'heslo12345');
    return r2.json && r.json && r2.json.error === r.json.error ? OK('Odmietnuté. Neexistujúci e-mail dostane rovnakú odpoveď (nedá sa zistiť, kto má účet).')
      : WARN('Neexistujúci e-mail dostal inú odpoveď ako zlé heslo – útočník zistí, kto má účet.', 'Pri zlom e-maile aj hesle vracaj rovnakú chybu.');
  });
  test('auth', 'login_inactive', 'Neaktívny účet sa neprihlási', async (x) => {
    const r = await appLogin(x.u.c.email, x.u.c.pass);
    must(!ok(r), 'Neaktívny účet sa prihlásil!');
    return OK('Odmietnuté: ' + err(r));
  });
  test('auth', 'login_2fa', 'Dvojstupňové overenie sa nedá obísť', async (x) => {
    const r = await appLogin(x.u.d.email, x.u.d.pass);
    must(!ok(r) && r.json && r.json.need_code, 'Účet s 2FA sa prihlásil iba heslom! ' + (r.json && r.json.token ? '(dostal token)' : ''));
    const r2 = await appLogin(x.u.d.email, x.u.d.pass, '000000');
    must(!ok(r2) && !(r2.json && r2.json.token), 'Zlý overovací kód bol prijatý!');
    return OK('Bez kódu aj so zlým kódom odmietnuté.');
  });
  test('auth', 'logout', 'Po odhlásení token prestane platiť', async (x) => {
    if (!x.tmpToken) { const r = await appLogin(x.u.a.email, x.u.a.pass); x.tmpToken = r.json && r.json.token; }
    must(x.tmpToken, 'Nepodarilo sa prihlásiť.');
    await req('app.php?action=logout', { method: 'POST', token: x.tmpToken, headers: JSONH, form: {} });
    const me = await req('app.php?action=me', { token: x.tmpToken, headers: JSONH });
    must(me.status === 401 || (me.json && me.json.ok === false), 'Token funguje aj po odhlásení (HTTP ' + me.status + ').');
    return OK('Token zrušený (HTTP ' + me.status + ').');
  });
  test('auth', 'fake_token', 'Vymyslený token sa odmietne', async () => {
    const r = await api({ token: 'f'.repeat(64) }, 'list', { view: 'recent' });
    must(r.status === 401 && !ok(r), 'Vymyslený token prešiel (HTTP ' + r.status + ').');
    return OK('HTTP 401');
  });
  test('auth', 'anon_api', 'Bez prihlásenia API nič nevráti', async () => {
    const r = await req('api.php?action=list', { form: { view: 'recent' }, headers: JSONH });
    must(r.status === 401 && !(r.json && r.json.items), 'API odpovedalo bez prihlásenia (HTTP ' + r.status + ').');
    return OK('HTTP 401');
  });
  test('auth', 'anon_download', 'Bez prihlásenia sa súbor nedá stiahnuť', async (x) => {
    const id = await put1(x.u.a, 0, 'sukromne.txt', 'súkromný obsah ' + x.run);
    const r = await req('api.php?action=download&id=' + id, { redirect: 'manual' });
    must(!(r.status === 200 && r.text.includes('súkromný obsah')), 'Súbor sa stiahol bez prihlásenia!');
    return OK('Odmietnuté (' + (r.type === 'opaqueredirect' ? 'presmerovanie na prihlásenie' : 'HTTP ' + r.status) + ').');
  });
  test('auth', 'anon_admin', 'Administrácia je bez prihlásenia nedostupná', async () => {
    const r = await req('admin.php?tab=users');
    must(!/name="act" value="user_save"|data-user="new"/.test(r.text), 'Administrácia sa zobrazila bez prihlásenia!');
    return OK(/login\.php/.test(r.url) ? 'Presmerovanie na prihlásenie.' : 'HTTP ' + r.status);
  });
  test('auth', 'user_admin', 'Bežný používateľ nemá prístup do administrácie', async (x) => {
    const a = await req('admin.php', { token: x.u.a.token });
    const b = await req('admin.php?ajax=health', { token: x.u.a.token, form: {}, headers: JSONH });
    const c = await req('admin.php?ajax=selftest_env', { token: x.u.a.token, form: {}, headers: JSONH });
    must(a.status === 403 && b.status === 403 && c.status === 403, `Prístup nezamietnutý (stránka ${a.status}, akcia ${b.status}, ${c.status}).`);
    return OK('Stránka aj akcie administrácie → HTTP 403.');
  });
  test('auth', 'csrf_none', 'CSRF: požiadavka bez bezpečnostného tokenu sa odmietne', async () => {
    const r = await myApi('notifications_unread', {}, null);
    must(r.status === 419, 'Požiadavka bez CSRF tokenu prešla (HTTP ' + r.status + ') – cudzia stránka by mohla konať v mene prihláseného.');
    return OK('HTTP 419');
  });
  test('auth', 'csrf_bad', 'CSRF: falošný token sa odmietne', async () => {
    const r = await myApi('notifications_unread', {}, '0'.repeat(64));
    must(r.status === 419, 'Falošný CSRF token prešiel (HTTP ' + r.status + ').');
    const a = await req('admin.php', { cred: 'same-origin', form: { act: 'selftest_noop', tab: 'test', _csrf: 'x' }, redirect: 'manual' });
    must(a.status === 419, 'Formulár administrácie prijal falošný token (HTTP ' + a.status + ').');
    return OK('API aj formuláre → HTTP 419');
  });
  test('auth', 'csrf_good', 'Správny CSRF token funguje', async () => {
    const r = await myApi('notifications_unread');
    must(ok(r), 'Požiadavka so správnym tokenom zlyhala: ' + err(r));
    return OK('HTTP 200');
  });
  test('auth', 'method', 'Zmeny iba cez POST (nie cez odkaz)', async (x) => {
    const r = await req('api.php?action=delete&items[]=f:1', { token: x.u.a.token, headers: JSONH });
    must(r.status === 405, 'Akcia „delete“ cez GET nebola odmietnutá (HTTP ' + r.status + ').');
    return OK('GET → HTTP 405');
  });

  /* ===== Útoky ===== */
  SETUP.attack = async (x) => {
    x.atkA = await put1(x.u.a, 0, 'tajny-dokument-' + x.run + '.txt', 'TAJNE ' + x.run);
  };
  test('attack', 'sqli_search', 'SQL injection vo vyhľadávaní', async (x) => {
    const bad = ["' OR '1'='1", '" OR 1=1 -- ', "%' UNION SELECT name, email, password FROM cloud_users -- ", 'tajny%', '_%', "\\' OR 1=1#"];
    for (const q of bad) {
      const r = await api(x.u.b, 'list', { view: 'search', q });
      must(r.status < 500, `Server spadol pri hľadaní ${q} (HTTP ${r.status}).`);
      const txt = JSON.stringify(r.json || r.text);
      must(!txt.includes('tajny-dokument-' + x.run) && !/\$2y\$/.test(txt) && !txt.includes(x.u.a.email), 'Hľadanie „' + q + '“ vrátilo cudzie údaje!');
    }
    return OK(bad.length + ' pokusov – žiadne cudzie údaje ani chyba servera.');
  });
  test('attack', 'sqli_params', 'SQL injection v parametroch (triedenie, ID, položky)', async (x) => {
    const tries = [
      ['list', { view: 'folder', sort: 'name; DROP TABLE cloud_users', dir: 'desc,(SELECT SLEEP(3))' }],
      ['list', { view: "folder' OR 1=1 -- ", folder: '0 OR 1=1' }],
      ['info', { type: 'f', id: x.atkA + ' OR 1=1' }],
      ['info', { type: 'f', id: '-1 UNION SELECT 1' }],
      ['download', null],
      ['rename', { type: 'f', id: x.atkA, name: "x'); DROP TABLE cloud_files; -- .txt" }],
    ];
    for (const [a, f] of tries) {
      const t0 = performance.now();
      const r = a === 'download' ? await req('api.php?action=download&id=' + encodeURIComponent(x.atkA + ' OR 1=1'), { token: x.u.b.token }) : await api(a === 'rename' ? x.u.a : x.u.b, a, f);
      must(r.status < 500 && !ERR_RE.test(r.text), `Chyba servera pri ${a}: HTTP ${r.status} ${r.text.slice(0, 100)}`);
      must(performance.now() - t0 < 2500, 'Požiadavka trvala podozrivo dlho (SLEEP v SQL?).');
      if (a !== 'rename') must(!(r.text || '').includes('TAJNE ' + x.run) && !(r.text || '').includes('tajny-dokument-' + x.run), `${a} vrátilo cudzí súbor!`);
    }
    const fl = await list(x.u.a, { folder: 0 });
    must(fl.some((i) => i.name.includes('DROP TABLE')), 'Názov so znakmi SQL sa neuložil doslovne.');
    return OK('Nebezpečné hodnoty sa uložili ako obyčajný text, cudzie údaje sa nevrátili.');
  });
  test('attack', 'idor', 'Cudzí súbor podľa čísla (IDOR)', async (x) => {
    const tries = {
      'stiahnutie': await download(x.u.b, x.atkA),
      'informácie': await api(x.u.b, 'info', { type: 'f', id: x.atkA }),
      'text': await api(x.u.b, 'text', { id: x.atkA }),
      'verzie': await api(x.u.b, 'versions', { id: x.atkA }),
      'premenovanie': await api(x.u.b, 'rename', { type: 'f', id: x.atkA, name: 'hacked.txt' }),
      'zmazanie': await api(x.u.b, 'delete', { items: ['f:' + x.atkA] }),
      'kopírovanie k sebe': await api(x.u.b, 'copy', { target: 0, items: ['f:' + x.atkA] }),
      'farba': await api(x.u.b, 'color_set', { items: ['f:' + x.atkA], color: '#ff0000' }),
      'štítok': await api(x.u.b, 'tags_apply', { items: ['f:' + x.atkA], add: [1] }),
      'odkaz': await api(x.u.b, 'share_link_save', { type: 'f', id: x.atkA }),
    };
    const bad = Object.entries(tries).filter(([k, r]) => k === 'stiahnutie' ? r.status === 200 && same(r.buf, 'TAJNE ' + x.run) : ok(r)).map(([k]) => k);
    must(!bad.length, 'Používateľ B dokázal s cudzím súborom: ' + bad.join(', '));
    const still = await download(x.u.a, x.atkA);
    must(still.status === 200, 'Súbor vlastníka sa poškodil.');
    return OK(Object.keys(tries).length + ' akcií s cudzím súborom – všetky odmietnuté.');
  });
  test('attack', 'path', 'Cesty mimo úložiska (../)', async (x) => {
    const names = ['../../../config.php', '..\\..\\secret.key.php', '/etc/passwd', 'a/../../b.txt'];
    const got = [];
    for (const n of names) {
      const r = await upload(x.u.a, 0, n, 'traversal');
      if (r.ok) { must(!/[\/\\]/.test(r.file.name) && r.file.name !== '..', 'Súbor sa uložil s cestou: ' + r.file.name); got.push(r.file.name); }
    }
    const rel = await upload(x.u.a, 0, 'x.txt', 'rel', { rel: '../../../mimo/x.txt' });
    const root = await list(x.u.a, { folder: 0 });
    must(!rel.ok || root.length > 0, 'Relatívna cesta zlyhala neočakávane.');
    return OK('Lomky sa z názvov odstránia (' + got.slice(0, 2).join(', ') + '), cesta zostane v zložke používateľa.');
  });
  test('attack', 'php_upload', 'Nahratý PHP skript sa nespustí', async (x) => {
    const src = '<?php echo "PW" . "NED"; ?>';
    const id = await put1(x.u.a, 0, 'shell.php', src);
    const r = await req('api.php?action=download&inline=1&id=' + id, { token: x.u.a.token, as: 'buf' });
    must(!new TextDecoder().decode(r.buf).includes('PWNED'), 'PHP kód sa vykonal!');
    must(same(r.buf, src), 'Obsah sa zmenil.');
    const ct = r.headers.get('content-type') || '', cd = r.headers.get('content-disposition') || '';
    must(!/text\/html/i.test(ct) || /attachment/i.test(cd), 'Súbor sa posiela ako HTML stránka.');
    return OK('Vráti sa ako obyčajný súbor (' + (ct.split(';')[0] || '?') + ', ' + (cd.split(';')[0] || '?') + ').');
  });
  test('attack', 'html_inline', 'Nahratý HTML/SVG nespustí skript (uložené XSS)', async (x) => {
    const out = [];
    for (const [n, s] of [['utok.html', '<script>alert(1)</script>'], ['utok.svg', '<svg xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script></svg>']]) {
      const id = await put1(x.u.a, 0, n, s);
      const r = await req('api.php?action=download&inline=1&id=' + id, { token: x.u.a.token });
      const ct = r.headers.get('content-type') || '', cd = r.headers.get('content-disposition') || '', csp = r.headers.get('content-security-policy') || '';
      must(/attachment/i.test(cd) || /sandbox/.test(csp) || !/html|svg/i.test(ct), n + ' sa otvára ako stránka bez ochrany (' + ct + ').');
      out.push(n + ': ' + (/attachment/i.test(cd) ? 'na stiahnutie' : 'sandbox'));
    }
    return OK(out.join(' · '));
  });
  test('attack', 'xss_name', 'Meno používateľa s HTML sa nevykoná (XSS)', async (x) => {
    const r = await req('admin.php?tab=users&q=' + encodeURIComponent('selftest-' + x.run), { cred: 'same-origin' });
    must(r.status === 200, 'Stránka používateľov sa nenačítala (HTTP ' + r.status + ').');
    must(!r.text.includes(x.xss), 'Meno „' + x.xss + '“ je v stránke nezabezpečené – skript by sa spustil!');
    must(r.text.includes(esc(x.xss).replace(/&#39;/g, '&#039;')) || r.text.includes('&lt;img'), 'Meno sa v zozname nenašlo.');
    return OK('Zobrazí sa ako text: &lt;img …&gt;');
  });
  test('attack', 'names', 'Neplatné a extrémne názvy', async (x) => {
    const long = 'a'.repeat(400) + '.txt';
    const r1 = await upload(x.u.a, 0, long, 'x');
    must(!r1.ok || r1.file.name.length <= 255, 'Uložil sa názov dlhší ako 255 znakov.');
    const r2 = await upload(x.u.a, 0, 'nul\u0000l\u0007ka\r\n.txt', 'x');
    must(!r2.ok || !/[\u0000-\u001f]/.test(r2.file.name), 'V názve ostali riadiace znaky.');
    const r3 = await api(x.u.a, 'mkdir', { parent: 0, name: '..' });
    must(!ok(r3), 'Vytvorila sa zložka s názvom „..“.');
    const r4 = await api(x.u.a, 'mkdir', { parent: 0, name: '   ' });
    must(!ok(r4), 'Vytvorila sa zložka s prázdnym názvom.');
    return OK('Dlhé názvy sa skrátia, riadiace znaky odstránia, „..“ a prázdne názvy odmietnu.');
  });
  test('attack', 'chunk_over', 'Viac dát, ako bolo ohlásené', async (x) => {
    const init = await api(x.u.a, 'upload_init', { folder: 0, name: 'maly.bin', size: 10 });
    must(ok(init), err(init));
    const r = await api(x.u.a, 'upload_chunk', { id: init.json.id, offset: 0, chunk: new File([bytes(5000)], 'c') });
    await api(x.u.a, 'upload_cancel', { id: init.json.id });
    must(!ok(r) || !r.json.done, 'Server prijal viac dát, ako bolo ohlásené (obíde sa kvóta).');
    return OK('Odmietnuté: ' + err(r));
  });
  test('attack', 'quota_bypass', 'Kvóta sa nedá obísť', async (x) => {
    const r = await api(x.u.a, 'upload_init', { folder: 0, name: 'velky.bin', size: 50 * 1048576 });
    must(!ok(r), 'Nahrávanie 50 MB pri kvóte 8 MB bolo povolené.');
    const r2 = await api(x.u.a, 'upload_init', { folder: 0, name: 'zaporny.bin', size: -5 });
    if (ok(r2)) await api(x.u.a, 'upload_cancel', { id: r2.json.id });
    return OK('Odmietnuté: ' + err(r));
  });

  /* ===== Súbory a zložky ===== */
  SETUP.files = async (x) => { x.fRoot = await mkdir(x.u.a, 'Test súborov ' + x.run); };
  test('files', 'mkdir', 'Nová zložka (aj s diakritikou)', async (x) => {
    x.fSub = await mkdir(x.u.a, 'Podzložka – ľščťžýáíé', x.fRoot);
    const dup = await api(x.u.a, 'mkdir', { parent: x.fRoot, name: 'Podzložka – ľščťžýáíé' });
    must(!ok(dup), 'Vytvorila sa druhá zložka s rovnakým názvom.');
    return OK('Vytvorená; rovnaký názov sa odmietne.');
  });
  test('files', 'upload_text', 'Nahratie a stiahnutie textu (UTF-8)', async (x) => {
    const txt = 'Príliš žluťoučký kôň úpel ďábelské ódy 😀 ' + x.run + '\n'.repeat(3);
    x.fTxt = await put1(x.u.a, x.fRoot, 'poznámky.txt', txt);
    const d = await download(x.u.a, x.fTxt);
    must(d.status === 200 && same(d.buf, txt), 'Stiahnutý obsah sa líši.');
    return OK('Obsah je zhodný.');
  });
  test('files', 'upload_bin', 'Nahratie po častiach a overenie obsahu (1,5 MB)', async (x) => {
    const data = bytes(1572864, 3);
    const t0 = performance.now();
    const r = await upload(x.u.a, x.fRoot, 'data.bin', new Blob([data]), { chunk: 400000 });
    must(r.ok, r.error);
    x.fBin = r.file.id;
    const d = await download(x.u.a, x.fBin);
    must(d.status === 200 && same(d.buf, data), 'Stiahnuté dáta sa líšia (poškodenie pri ukladaní alebo šifrovaní).');
    must(!d.headers.get('content-length') || +d.headers.get('content-length') === data.length, 'Nesprávna dĺžka v hlavičke.');
    return OK('4 časti, bajt po bajte zhodné · ' + Math.round(performance.now() - t0) + ' ms');
  });
  test('files', 'range', 'Čiastočné sťahovanie (prehrávanie videa, pokračovanie)', async (x) => {
    const r = await req('api.php?action=download&id=' + x.fBin, { token: x.u.a.token, headers: { Range: 'bytes=1000-1999' }, as: 'buf' });
    if (r.status === 206) { must(same(r.buf, bytes(1572864, 3).slice(1000, 2000)), 'Čiastočný obsah je nesprávny.'); return OK('HTTP 206, správny úsek.'); }
    return WARN('Server nepodporuje Range (HTTP ' + r.status + ') – pretáčanie videí bude pomalé.', 'Skontroluj, či proxy neodstraňuje hlavičku Range.');
  });
  test('files', 'resume', 'Pokračovanie prerušeného nahrávania', async (x) => {
    const data = bytes(700000, 9), fkey = 'selftest-' + x.run;
    const p = await upload(x.u.a, x.fRoot, 'prerusene.bin', new Blob([data]), { chunk: 300000, stopAfter: 1, fkey });
    must(p.ok && p.partial, 'Prvá časť sa nenahrala: ' + p.error);
    const again = await api(x.u.a, 'upload_init', { folder: x.fRoot, name: 'prerusene.bin', size: data.length, fkey });
    must(ok(again) && again.json.received === 300000, 'Server si nepamätal rozpracované nahrávanie (prijaté ' + (again.json && again.json.received) + ').');
    const r = await upload(x.u.a, x.fRoot, 'prerusene.bin', new Blob([data]), { chunk: 300000, fkey });
    must(r.ok, r.error);
    const d = await download(x.u.a, r.file.id);
    must(same(d.buf, data), 'Po pokračovaní je obsah poškodený.');
    return OK('Pokračovalo od 300 kB, výsledok je zhodný.');
  });
  test('files', 'rename', 'Premenovanie', async (x) => {
    const r = await api(x.u.a, 'rename', { type: 'f', id: x.fTxt, name: 'premenované.txt' });
    must(ok(r), err(r));
    const it = (await list(x.u.a, { folder: x.fRoot })).find((i) => i.id === x.fTxt && i.type === 'f');
    must(it && it.name === 'premenované.txt', 'Nový názov sa neprejavil.');
    return OK('');
  });
  test('files', 'move_copy', 'Presun a kopírovanie', async (x) => {
    let r = await api(x.u.a, 'copy', { target: x.fSub, items: ['f:' + x.fTxt] });
    must(ok(r), 'Kópia: ' + err(r));
    r = await api(x.u.a, 'move', { target: x.fSub, items: ['f:' + x.fBin] });
    must(ok(r), 'Presun: ' + err(r));
    const sub = await list(x.u.a, { folder: x.fSub });
    must(sub.some((i) => i.name === 'premenované.txt') && sub.some((i) => i.id === x.fBin), 'Položky nie sú v cieľovej zložke.');
    r = await api(x.u.a, 'move', { target: x.fSub, items: ['d:' + x.fSub] });
    must(!ok(r), 'Zložku sa podarilo presunúť do seba samej.');
    return OK('Kópia aj presun fungujú; presun zložky do seba sa odmietne.');
  });
  test('files', 'info', 'Informácie o súbore a zložke', async (x) => {
    const r = await api(x.u.a, 'info', { type: 'f', id: x.fBin });
    must(ok(r) && r.json.detail && r.json.detail.size === 1572864, 'Neúplné informácie: ' + err(r));
    const d = await api(x.u.a, 'info', { type: 'd', id: x.fRoot });
    must(ok(d), err(d));
    return OK('Typ, veľkosť, umiestnenie, prístup.');
  });
  test('files', 'versions', 'Úprava textu, staršie verzie a obnovenie', async (x) => {
    await new Promise((r) => setTimeout(r, 1100)); // čas zmeny má presnosť na sekundy
    const t = await api(x.u.a, 'text', { id: x.fTxt });
    must(ok(t), err(t));
    const s = await api(x.u.a, 'save_text', { id: x.fTxt, content: 'NOVÝ OBSAH ' + x.run, updated: t.json.updated });
    must(ok(s), 'Uloženie: ' + err(s));
    const stale = await api(x.u.a, 'save_text', { id: x.fTxt, content: 'konflikt', updated: t.json.updated });
    must(!ok(stale), 'Uloženie so starým stavom prepísalo novšiu zmenu (chýba ochrana pred súbežnou úpravou).');
    const v = await api(x.u.a, 'versions', { id: x.fTxt });
    must(ok(v) && v.json.versions.length >= 2, 'Staršia verzia sa nevytvorila.');
    const old = v.json.versions.find((q) => !q.current);
    const rr = await api(x.u.a, 'version_restore', { vid: old.id });
    must(ok(rr), 'Obnovenie: ' + err(rr));
    const d = await download(x.u.a, x.fTxt);
    must(new TextDecoder().decode(d.buf).startsWith('Príliš žluťoučký'), 'Po obnovení nie je pôvodný obsah.');
    return OK('Verzia vytvorená, súbežná úprava odhalená, obnovenie funguje.');
  });
  test('files', 'mkfile', 'Nový textový súbor', async (x) => {
    const r = await api(x.u.a, 'mkfile', { parent: x.fRoot, name: 'nový' });
    must(ok(r), err(r));
    const it = (await list(x.u.a, { folder: x.fRoot })).find((i) => i.id === r.json.id);
    must(it && it.name === 'nový.txt', 'Súbor sa nevytvoril s príponou .txt.');
    return OK('');
  });
  test('files', 'star_tags', 'Hviezdička, farba a štítky', async (x) => {
    let r = await api(x.u.a, 'star', { items: ['d:' + x.fRoot], value: 1 });
    must(ok(r), err(r));
    must((await list(x.u.a, { view: 'starred' })).some((i) => i.id === x.fRoot), 'Zložka nie je medzi obľúbenými.');
    r = await api(x.u.a, 'color_set', { items: ['d:' + x.fRoot], color: '#e8710a' });
    must(ok(r), 'Farba: ' + err(r));
    const tg = await api(x.u.a, 'tag_save', { name: 'Test ' + x.run, color: '#1a73e8', scope: 'f' });
    must(ok(tg), 'Štítok: ' + err(tg));
    r = await api(x.u.a, 'tags_apply', { items: ['f:' + x.fTxt], add: [tg.json.id] });
    must(ok(r) && r.json.applied === 1, 'Štítok sa nepridal.');
    const tags = await api(x.u.a, 'tags');
    must((tags.json.tags || []).some((t) => t.id === tg.json.id && t.count === 1), 'Štítok nemá priradený súbor.');
    return OK('');
  });
  test('files', 'search', 'Vyhľadávanie', async (x) => {
    const r = await list(x.u.a, { view: 'search', q: 'premenované' });
    must(r.some((i) => i.id === x.fTxt), 'Súbor sa nenašiel podľa názvu.');
    const s = await api(x.u.a, 'suggest', { q: 'premen' });
    must(ok(s), 'Návrhy: ' + err(s));
    return OK('Nájdené podľa názvu, návrhy fungujú.');
  });
  test('files', 'views', 'Nedávne, fotky, aktivita, čo zaberá miesto', async (x) => {
    must((await list(x.u.a, { view: 'recent' })).length > 0, 'Nedávne sú prázdne.');
    await list(x.u.a, { view: 'photos' });
    const act = await list(x.u.a, { view: 'activity' });
    must(act.length > 0, 'Aktivita je prázdna.');
    const st = await api(x.u.a, 'storage_stats');
    must(ok(st), 'Využitie: ' + err(st));
    return OK('Aktivita: ' + act.length + ' záznamov.');
  });
  test('files', 'thumb', 'Miniatúra obrázka', async (x) => {
    const png = await pngBlob();
    x.fPng = await put1(x.u.a, x.fRoot, 'obrázok.png', png);
    const r = await req('api.php?action=thumb&id=' + x.fPng, { token: x.u.a.token, as: 'buf' });
    must(r.status === 200 && /^image\//.test(r.headers.get('content-type') || ''), 'Miniatúra sa nevytvorila (HTTP ' + r.status + ').', 'Skontroluj rozšírenie GD (Server a PHP).');
    return OK((r.headers.get('content-type') || '') + ', ' + C.formatBytes(r.buf.byteLength));
  });
  test('files', 'zip', 'Stiahnutie zložky ako ZIP', async (x) => {
    const r = await req('api.php?action=zip&items=d:' + x.fRoot, { token: x.u.a.token, as: 'buf' });
    const b = new Uint8Array(r.buf || new ArrayBuffer(0));
    must(r.status === 200 && b[0] === 0x50 && b[1] === 0x4b, 'ZIP sa nevytvoril (HTTP ' + r.status + ').', 'Zapni rozšírenie PHP zip.');
    return OK(C.formatBytes(b.length));
  });
  test('files', 'trash', 'Kôš: zmazanie, obnovenie, trvalé zmazanie', async (x) => {
    let r = await api(x.u.a, 'delete', { items: ['f:' + x.fPng] });
    must(ok(r), err(r));
    must((await list(x.u.a, { view: 'trash' })).some((i) => i.id === x.fPng), 'Súbor nie je v koši.');
    r = await api(x.u.a, 'restore', { items: ['f:' + x.fPng] });
    must(ok(r) && (await list(x.u.a, { folder: x.fRoot })).some((i) => i.id === x.fPng), 'Obnovenie z koša nefunguje.');
    await api(x.u.a, 'delete', { items: ['f:' + x.fPng] });
    r = await api(x.u.a, 'purge', { items: ['f:' + x.fPng] });
    must(ok(r), 'Trvalé zmazanie: ' + err(r));
    const d = await download(x.u.a, x.fPng);
    must(d.status !== 200, 'Trvalo zmazaný súbor sa dá stále stiahnuť.');
    return OK('');
  });
  test('files', 'lock', 'Zložka zamknutá heslom', async (x) => {
    const lf = await mkdir(x.u.a, 'Trezor', x.fRoot);
    const fid = await put1(x.u.a, lf, 'pin.txt', 'PIN 1234');
    const r = await api(x.u.a, 'folder_lock', { id: lf, op: 'set', new: 'heslo-' + x.run, mode: 'always' });
    must(ok(r), 'Zamknutie: ' + err(r));
    const l = await api(x.u.a, 'list', { folder: lf });
    must(!(ok(l) && (l.json.items || []).some((i) => i.id === fid)), 'Obsah zamknutej zložky sa zobrazí bez hesla!');
    const d = await download(x.u.a, fid);
    must(!(d.status === 200 && same(d.buf, 'PIN 1234')), 'Súbor zo zamknutej zložky sa stiahol bez hesla!');
    const s = await list(x.u.a, { view: 'search', q: 'pin' });
    must(!s.some((i) => i.id === fid), 'Súbor zo zamknutej zložky sa našiel vo vyhľadávaní.');
    return OK('Obsah, sťahovanie aj vyhľadávanie sú bez hesla zablokované.');
  });

  /* ===== Zdieľanie ===== */
  SETUP.share = async (x) => {
    x.sDir = await mkdir(x.u.a, 'Zdieľané ' + x.run);
    x.sFile = await put1(x.u.a, x.sDir, 'zmluva.txt', 'ZMLUVA ' + x.run);
    x.sOut = await put1(x.u.a, 0, "O'Brien & spol " + x.run + '.txt', 'MIMO ' + x.run);
  };
  const bSees = async (x) => { const d = await download(x.u.b, x.sFile); return d.status === 200 && same(d.buf, 'ZMLUVA ' + x.run); };
  test('share', 'isolated', 'Používatelia nevidia cudzie súbory', async (x) => {
    must(!(await bSees(x)), 'Používateľ B stiahol súbor A bez zdieľania!');
    const l = await api(x.u.b, 'list', { folder: x.sDir });
    must(!ok(l), 'Používateľ B vidí obsah zložky A!');
    const sh = await list(x.u.b, { view: 'shared' });
    must(!sh.some((i) => i.id === x.sDir), 'Zložka sa zobrazuje B ako zdieľaná.');
    return OK('');
  });
  test('share', 'view', 'Zdieľanie „iba na čítanie“', async (x) => {
    const r = await api(x.u.a, 'share_user_add', { type: 'd', id: x.sDir, users: [x.u.b.id], permission: 'view' });
    must(ok(r), err(r));
    must((await list(x.u.b, { view: 'shared' })).some((i) => i.id === x.sDir), 'B nevidí zdieľanú zložku.');
    must(await bSees(x), 'B nemôže stiahnuť súbor zo zdieľanej zložky.');
    const bad = [];
    if (ok(await api(x.u.b, 'rename', { type: 'f', id: x.sFile, name: 'x.txt' }))) bad.push('premenovať');
    if (ok(await api(x.u.b, 'delete', { items: ['f:' + x.sFile] }))) bad.push('zmazať');
    if (ok(await api(x.u.b, 'upload_init', { folder: x.sDir, name: 'b.txt', size: 3 }))) bad.push('nahrať');
    if (ok(await api(x.u.b, 'save_text', { id: x.sFile, content: 'b' }))) bad.push('upraviť');
    if (ok(await api(x.u.b, 'share_link_save', { type: 'd', id: x.sDir }))) bad.push('vytvoriť verejný odkaz');
    if (ok(await api(x.u.b, 'share_user_add', { type: 'd', id: x.sDir, users: [x.u.b.id], permission: 'edit' }))) bad.push('dať si práva na úpravy');
    must(!bad.length, 'B s právom iba na čítanie dokázal: ' + bad.join(', '));
    return OK('B číta a sťahuje; meniť, mazať, nahrávať ani zdieľať ďalej nemôže.');
  });
  test('share', 'edit', 'Zdieľanie „môže upravovať“', async (x) => {
    const r = await api(x.u.a, 'share_user_add', { type: 'd', id: x.sDir, users: [x.u.b.id], permission: 'edit' });
    must(ok(r), err(r));
    const rn = await api(x.u.b, 'rename', { type: 'f', id: x.sFile, name: 'zmluva-upravená.txt' });
    must(ok(rn), 'B nemôže premenovať: ' + err(rn));
    const up = await upload(x.u.b, x.sDir, 'od-B.txt', 'od B');
    must(up.ok, 'B nemôže nahrať: ' + up.error);
    must((await list(x.u.a, { folder: x.sDir })).some((i) => i.name === 'od-B.txt'), 'Súbor od B sa neuložil k A.');
    const lk = await api(x.u.b, 'share_link_save', { type: 'd', id: x.sDir });
    must(!ok(lk), 'B (nie vlastník) vytvoril verejný odkaz.');
    return OK('B upravuje a nahráva (súbory patria A, zaberajú kvótu A); zdieľať ďalej nemôže.');
  });
  test('share', 'revoke', 'Zrušenie zdieľania', async (x) => {
    const g = await api(x.u.a, 'share_get', { type: 'd', id: x.sDir });
    must(ok(g) && g.json.users.length === 1, err(g));
    const sid = g.json.users[0].id;
    const steal = await api(x.u.b, 'share_user_remove', { sid });
    const still = await api(x.u.a, 'share_get', { type: 'd', id: x.sDir });
    must(still.json.users.length === 1, 'B zrušil zdieľanie, ktoré nevytvoril.');
    const r = await api(x.u.a, 'share_user_remove', { sid });
    must(ok(r), err(r));
    must(!(await bSees(x)), 'B má prístup aj po zrušení zdieľania!');
    return OK('Po zrušení B stratí prístup okamžite.');
  });
  test('share', 'link', 'Verejný odkaz na súbor', async (x) => {
    const r = await api(x.u.a, 'share_link_save', { type: 'f', id: x.sOut });
    must(ok(r) && r.json.url, err(r));
    x.lOut = linkPath(r.json.url);
    const p = await req(x.lOut);
    must(p.status === 200 && p.text.includes('spol ' + x.run), 'Stránka odkazu sa nezobrazila (HTTP ' + p.status + ').');
    must(!ERR_RE.test(p.text), 'Na stránke odkazu je chyba PHP.');
    must(!p.text.includes("O'Brien & spol"), 'Názov súboru nie je v HTML ošetrený (riziko XSS).');
    const d = await req(x.lOut + '&dl=' + x.sOut, { as: 'buf' });
    must(d.status === 200 && same(d.buf, 'MIMO ' + x.run), 'Stiahnutie cez odkaz zlyhalo.');
    must(/noindex/.test(p.headers.get('x-robots-tag') || ''), 'Odkazy môžu indexovať vyhľadávače.');
    return OK('Bez prihlásenia: zobrazenie aj stiahnutie; názov ošetrený; vyhľadávače neindexujú.');
  });
  test('share', 'link_pw', 'Odkaz chránený heslom', async (x) => {
    const r = await api(x.u.a, 'share_link_save', { type: 'd', id: x.sDir, password_mode: 'set', password: 'Tajne-' + x.run });
    must(ok(r), err(r));
    x.lDir = linkPath(r.json.url);
    const p = await req(x.lDir);
    must(/type="password"/.test(p.text) && !p.text.includes('od-B.txt'), 'Obsah je viditeľný bez hesla!');
    const d = await req(x.lDir + '&dl=' + x.sFile, { as: 'buf' });
    must(!(d.status === 200 && new TextDecoder().decode(d.buf).startsWith('ZMLUVA')), 'Súbor sa stiahol bez hesla!');
    const z = await req(x.lDir + '&zip=1', { as: 'buf' });
    must(!(z.status === 200 && new Uint8Array(z.buf)[0] === 0x50), 'ZIP sa stiahol bez hesla!');
    // zlé a správne heslo (relácia tohto prehliadača)
    const page = await req(x.lDir, { cred: 'same-origin' });
    const csrf = csrfOf(page.text);
    await req(x.lDir, { cred: 'same-origin', form: { _csrf: csrf, password: 'zle-heslo' } });
    const bad = await req(x.lDir, { cred: 'same-origin' });
    must(/type="password"/.test(bad.text), 'Zlé heslo odomklo odkaz!');
    await req(x.lDir, { cred: 'same-origin', form: { _csrf: csrf, password: 'Tajne-' + x.run } });
    const good = await req(x.lDir, { cred: 'same-origin' });
    must(good.text.includes('od-B.txt'), 'Správne heslo neodomklo odkaz.');
    const out = await req(x.lDir + '&dl=' + x.sOut, { cred: 'same-origin', as: 'buf' });
    must(out.status !== 200 || !same(out.buf, 'MIMO ' + x.run), 'Cez odkaz na zložku sa dal stiahnuť súbor mimo nej!');
    const zz = await req(x.lDir + '&zip=1', { cred: 'same-origin', as: 'buf' });
    must(zz.status === 200 && new Uint8Array(zz.buf)[0] === 0x50, 'ZIP cez odomknutý odkaz nefunguje.');
    return OK('Bez hesla nič; zlé heslo neodomkne; súbor mimo zložky nedostupný; ZIP funguje.');
  });
  test('share', 'link_expired', 'Odkaz s vypršanou platnosťou a zrušený odkaz', async (x) => {
    const y = new Date(Date.now() - 2 * 86400000).toISOString().slice(0, 10);
    let r = await api(x.u.a, 'share_link_save', { type: 'f', id: x.sOut, expires: y });
    must(ok(r), err(r));
    let p = await req(x.lOut + '&dl=' + x.sOut, { as: 'buf' });
    must(p.status === 404, 'Odkaz funguje aj po skončení platnosti (HTTP ' + p.status + ').');
    r = await api(x.u.a, 'share_link_delete', { type: 'f', id: x.sOut });
    must(ok(r), err(r));
    p = await req(x.lOut);
    must(p.status === 404, 'Zrušený odkaz stále funguje.');
    const rnd = await req('s.php?t=' + '0123456789abcdef'.repeat(2));
    must(rnd.status === 404, 'Neexistujúci odkaz nevrátil 404.');
    return OK('Vypršaný, zrušený aj vymyslený odkaz → 404.');
  });
  test('share', 'upload_link', 'Odkaz na nahrávanie pre hostí', async (x) => {
    const dir = await mkdir(x.u.a, 'Schránka ' + x.run);
    const r = await api(x.u.a, 'share_link_save', { type: 'd', id: dir, mode: 'upload' });
    must(ok(r), err(r));
    const path = linkPath(r.json.url);
    const known = await put1(x.u.a, dir, 'skryte.txt', 'SKRYTE');
    const page = await req(path, { cred: 'same-origin' });
    must(page.status === 200 && !page.text.includes('skryte.txt'), 'Stránka na nahrávanie ukazuje obsah zložky.');
    const csrf = csrfOf(page.text);
    const data = bytes(120000, 5);
    const init = await req(path + '&up=init', { cred: 'same-origin', headers: JSONH, form: { _csrf: csrf, name: 'od-hosta.bin', size: data.length, guest: 'Hosť' } });
    must(ok(init), 'Začiatok nahrávania: ' + err(init));
    const ch = await req(path + '&up=chunk', { cred: 'same-origin', headers: JSONH, form: { _csrf: csrf, id: init.json.id, offset: 0, chunk: new File([data], 'c') } });
    must(ok(ch) && ch.json.done, 'Nahrávanie: ' + err(ch));
    await req(path + '&up=done', { cred: 'same-origin', headers: JSONH, form: { _csrf: csrf, guest: 'Hosť' } });
    const sub = (await list(x.u.a, { folder: dir })).find((i) => i.type === 'd');
    const inSub = sub ? await list(x.u.a, { folder: sub.id }) : [];
    must(inSub.some((i) => i.name === 'od-hosta.bin'), 'Súbor od hosťa sa neuložil.');
    const dl = await req(path + '&dl=' + known, { as: 'buf' });
    must(!(dl.status === 200 && same(dl.buf, 'SKRYTE')), 'Hosť si stiahol súbor z odkazu na nahrávanie!');
    return OK('Hosť nahrá súbor do podzložky so svojím menom; obsah zložky nevidí.');
  });

  /* ===== Aplikácie a sieťový disk ===== */
  test('apps', 'me', 'API aplikácie: používateľ a upozornenia', async (x) => {
    const me = await req('app.php?action=me', { token: x.u.a.token, headers: JSONH });
    must(me.status === 200 && me.json, 'me: HTTP ' + me.status);
    const n = await req('app.php?action=notifications&after=0', { token: x.u.a.token, headers: JSONH });
    must(n.status === 200 && n.json, 'Upozornenia: HTTP ' + n.status);
    const nu = await api(x.u.a, 'notifications');
    must(ok(nu), err(nu));
    return OK('');
  });
  test('apps', 'info', 'Overenie servera v aplikácii a odkazy na stiahnutie', async () => {
    const r = await req('app.php?action=info', { headers: JSONH });
    must(r.status === 200 && r.json && r.json.app === 'cloud', 'app.php?action=info: HTTP ' + r.status, 'Aplikácie (Android, Windows) by server nenašli.');
    const out = ['server ' + r.json.version];
    for (const k of ['android', 'windows']) {
      const d = await req('app.php?action=' + k, { redirect: 'manual' });
      must(d.type === 'opaqueredirect' || (d.status >= 300 && d.status < 400), k + ': odkaz na stiahnutie nefunguje (HTTP ' + d.status + ').');
      out.push(k + ' → GitHub');
    }
    return OK(out.join(' · '));
  });
  test('apps', 'webview', 'Prihlásenie aplikácie do webového rozhrania', async (x) => {
    const r = await req('app.php?action=web&to=index.php', { token: x.u.a.token, redirect: 'manual' });
    must(r.type === 'opaqueredirect' || r.status === 302, 'Neočakávaná odpoveď: HTTP ' + r.status);
    const bad = await req('app.php?action=web', { token: 'a'.repeat(64), redirect: 'follow' });
    must(!/id="items"|data-view=/.test(bad.text), 'Neplatný token otvoril disk!');
    return OK('Platný token presmeruje do disku, neplatný na prihlásenie.');
  });
  const davAuth = (email, pw) => 'Basic ' + btoa(unescape(encodeURIComponent(email + ':' + pw)));
  test('apps', 'dav', 'Sieťový disk (WebDAV)', async (x) => {
    const p = await req('app.php?action=dav_password', { token: x.u.a.token, form: { name: 'Test webu' }, headers: JSONH });
    must(ok(p) && p.json.password, 'Heslo pre sieťový disk: ' + err(p));
    const A = { Authorization: davAuth(x.u.a.email, p.json.password) };
    const bad = await req('dav.php/', { method: 'PROPFIND', headers: { Authorization: davAuth(x.u.a.email, 'zle-heslo'), Depth: '0' } });
    must(bad.status === 401, 'Zlé heslo prešlo (HTTP ' + bad.status + ').');
    const ls = await req('dav.php/', { method: 'PROPFIND', headers: Object.assign({ Depth: '1' }, A) });
    must(ls.status === 207, 'Výpis koreňa: HTTP ' + ls.status, 'Ak je 401, server neodovzdáva PHP hlavičku Authorization (pozri .htaccess, sekcia CLOUD-DAV).');
    const name = 'dav-' + x.run + '.txt';
    const put = await req('dav.php/' + name, { method: 'PUT', headers: A, body: 'WEBDAV ' + x.run });
    must(put.status === 201 || put.status === 204, 'Nahratie (PUT): HTTP ' + put.status);
    const get = await req('dav.php/' + name, { headers: A });
    must(get.status === 200 && get.text === 'WEBDAV ' + x.run, 'Stiahnutie (GET) sa líši.');
    const pb = await req('app.php?action=dav_password', { token: x.u.b.token, form: { name: 'Test webu' }, headers: JSONH });
    const lsB = await req('dav.php/', { method: 'PROPFIND', headers: { Authorization: davAuth(x.u.b.email, pb.json.password), Depth: '1' } });
    must(lsB.status === 207 && !lsB.text.includes(name), 'Používateľ B vidí cez WebDAV súbory A!');
    const gB = await req('dav.php/' + name, { headers: { Authorization: davAuth(x.u.b.email, pb.json.password) } });
    must(gB.status !== 200 || gB.text !== 'WEBDAV ' + x.run, 'Používateľ B stiahol cez WebDAV súbor A!');
    const del = await req('dav.php/' + name, { method: 'DELETE', headers: A });
    must(del.status === 204 || del.status === 200, 'Zmazanie: HTTP ' + del.status);
    return OK('Prihlásenie, výpis, nahratie, stiahnutie, zmazanie; zlé heslo a cudzí používateľ odmietnutí.');
  });
  test('apps', 'pwa', 'Inštalácia ako aplikácia (PWA)', async () => {
    const m = await req('manifest.webmanifest');
    must(m.status === 200 && m.json && m.json.name, 'manifest.webmanifest: HTTP ' + m.status);
    const s = await req('sw.js');
    must(s.status === 200 && /javascript/.test(s.headers.get('content-type') || ''), 'sw.js: HTTP ' + s.status + ' ' + (s.headers.get('content-type') || ''), 'Server musí posielať .js ako application/javascript.');
    const o = await req('offline.html');
    must(o.status === 200, 'offline.html: HTTP ' + o.status);
    if (!window.isSecureContext) return WARN('Manifest aj service worker sú v poriadku, ale web nebeží cez HTTPS – inštalácia ako aplikácia nebude dostupná.', 'Zapni HTTPS.');
    return OK('Manifest „' + m.json.name + '“, service worker, offline stránka.');
  });

  /* ===== Stránky ===== */
  const PAGES = [
    ['login.php', 'Prihlásenie', 'omit'], ['register.php', 'Registrácia', 'omit'], ['forgot.php', 'Zabudnuté heslo', 'omit'],
    ['reset.php?t=' + '0'.repeat(64), 'Obnova hesla (neplatný odkaz)', 'omit'], ['verify.php?t=' + '0'.repeat(64), 'Overenie e-mailu (neplatný odkaz)', 'omit'],
    ['index.php', 'Disk', 'same-origin'], ['profile.php', 'Môj účet', 'same-origin'], ['help.php', 'Príručka', 'same-origin'],
    ['admin.php?tab=dashboard', 'Administrácia – prehľad', 'same-origin'], ['admin.php?tab=users', 'Administrácia – používatelia', 'same-origin'],
    ['admin.php?tab=settings', 'Administrácia – nastavenia', 'same-origin'], ['admin.php?tab=maintenance', 'Administrácia – údržba', 'same-origin'],
    ['admin.php?tab=backup', 'Administrácia – zálohy', 'same-origin'], ['admin.php?tab=log', 'Administrácia – záznamy', 'same-origin'],
    ['admin.php?tab=update', 'Administrácia – aktualizácia', 'same-origin'], ['admin.php?tab=smtp', 'Administrácia – e-mail', 'same-origin'],
  ];
  for (const [path, label, cred] of PAGES) {
    test('pages', 'p_' + path.replace(/\W+/g, '_').slice(0, 40), label, async () => {
      const r = await req(path, { cred });
      must(r.status < 500, 'HTTP ' + r.status);
      const m = r.text.match(ERR_RE);
      must(!m, 'Na stránke je chyba PHP: ' + (m ? r.text.slice(Math.max(0, m.index - 20), m.index + 140).replace(/<[^>]+>/g, '') : ''));
      return r.ms > 1500 ? WARN('Načítanie trvalo ' + (r.ms / 1000).toFixed(1) + ' s.', 'Pozri kategóriu Rýchlosť a OPcache.') : OK('HTTP ' + r.status + ' · ' + Math.round(r.ms) + ' ms');
    });
  }
  test('pages', 'external', 'Stránky nenačítavajú nič z cudzích serverov', async () => {
    const out = [];
    for (const p of ['index.php', 'login.php', 'admin.php']) {
      const r = await req(p, { cred: p === 'login.php' ? 'omit' : 'same-origin' });
      for (const m of r.text.matchAll(/<(script|link|img|iframe)\b[^>]*\b(src|href)=["'](https?:)?\/\/([^"'\/]+)/gi)) if (m[4] !== location.host) out.push(p + ': ' + m[4]);
    }
    return out.length ? FAIL('Načítava sa z cudzích serverov: ' + [...new Set(out)].join(', '), 'Knižnice patria do assets/vendor (súkromie, funguje aj bez internetu).') : OK('Všetky skripty, štýly a písma sú na tomto serveri.');
  });
  test('pages', 'vendor', 'Knižnice sú na serveri (Bootstrap, ikony)', async () => {
    const html = (await req('login.php')).text;
    const files = [...html.matchAll(/(?:href|src)="([^"]*assets\/vendor[^"]+)"/g)].map((m) => m[1]).slice(0, 8);
    must(files.length, 'Stránka nepoužíva knižnice z assets/vendor.');
    const bad = [];
    for (const f of files) { const r = await req(f.replace(/&amp;/g, '&')); if (r.status !== 200) bad.push(f + ' (' + r.status + ')'); }
    must(!bad.length, 'Chýbajú súbory: ' + bad.join(', '), 'Nahraj na server celý priečinok assets/.');
    return OK(files.length + ' súborov dostupných.');
  });

  /* ===== Rýchlosť ===== */
  test('perf', 'api', 'Odozva API (priemer 5 požiadaviek)', async (x) => {
    const t = [];
    for (let i = 0; i < 5; i++) t.push((await api(x.u.a, 'list', { folder: 0 })).ms);
    const avg = t.reduce((a, b) => a + b, 0) / t.length;
    return avg > 1000 ? FAIL(Math.round(avg) + ' ms', 'Server odpovedá veľmi pomaly – skontroluj OPcache, zaťaženie a databázu.') : avg > 350 ? WARN(Math.round(avg) + ' ms', 'Zapni OPcache, skontroluj zaťaženie servera (Prehľad).') : OK(Math.round(avg) + ' ms (min ' + Math.round(Math.min(...t)) + ' ms)');
  });
  test('perf', 'upload', 'Rýchlosť nahrávania (3 MB)', async (x) => {
    const data = new Blob([bytes(3 * 1048576, 11)]);
    const t0 = performance.now();
    const r = await upload(x.u.a, 0, 'rychlost.bin', data, { chunk: Math.min(x.chunk || 8388608, 8388608) });
    must(r.ok, r.error);
    x.pFile = r.file.id;
    const s = 3 / ((performance.now() - t0) / 1000);
    return s < 0.5 ? WARN(s.toFixed(1) + ' MB/s', 'Pomalé – môže to byť pripojenie, šifrovanie alebo disk servera.') : OK(s.toFixed(1) + ' MB/s');
  });
  test('perf', 'download', 'Rýchlosť sťahovania (3 MB)', async (x) => {
    must(x.pFile, 'Súbor sa nenahral.');
    const t0 = performance.now();
    const r = await download(x.u.a, x.pFile);
    must(r.status === 200 && r.buf.byteLength === 3 * 1048576, 'Stiahnutie zlyhalo.');
    const s = 3 / ((performance.now() - t0) / 1000);
    return s < 1 ? WARN(s.toFixed(1) + ' MB/s', 'Pomalé sťahovanie.') : OK(s.toFixed(1) + ' MB/s');
  });
  test('perf', 'compress', 'Kompresia stránok (gzip/brotli)', async () => {
    const r = await req('assets/css/app.css');
    const ce = r.headers.get('content-encoding');
    return ce ? OK('app.css: ' + ce) : WARN('Štýly a skripty sa posielajú nekomprimované – stránky sa načítavajú pomalšie.', 'Apache: zapni mod_deflate (pravidlá sú v .htaccess, sekcia CLOUD-PERF). nginx: <code>gzip on; gzip_types text/css application/javascript application/json;</code>');
  });
  test('perf', 'cache', 'Ukladanie štýlov a skriptov do cache prehliadača', async () => {
    const r = await req('assets/css/app.css');
    const cc = r.headers.get('cache-control') || '', et = r.headers.get('etag') || r.headers.get('last-modified');
    return /max-age=\d{5,}/.test(cc) ? OK(cc) : et ? INFO('Bez dlhodobej cache, ale s overením zmeny (' + (r.headers.get('etag') ? 'ETag' : 'Last-Modified') + ').') : WARN('Prehliadač si súbory neukladá.', 'Apache: zapni mod_headers (pravidlá v .htaccess). nginx: <code>expires 1y;</code> pre /assets/.');
  });

  /* ---------------- beh testov ---------------- */
  async function runWeb(cats, x, tick) {
    for (const cat of cats) {
      const tests = T[cat] || [];
      tests.forEach((t) => put({ cat, id: t.id, name: t.name, s: 'wait' }));
      let setupErr = null;
      if (SETUP[cat]) { try { await SETUP[cat](x); } catch (e) { setupErr = e.message || String(e); } }
      for (const t of tests) {
        status(CAT[cat].label + ': ' + t.name);
        put({ cat, id: t.id, name: t.name, s: 'run' });
        const t0 = performance.now();
        let r;
        if (setupErr) r = SKIP('Príprava zlyhala: ' + setupErr);
        else {
          try { r = await t.fn(x); } catch (e) { r = e instanceof Res ? e : FAIL('Chyba testu: ' + (e.message || e)); }
          if (!(r instanceof Res)) r = OK('');
        }
        put({ cat, id: t.id, name: t.name, s: r.s, d: r.d, fix: r.fix, ms: performance.now() - t0 });
        tick();
      }
    }
  }
  async function run(only) {
    if (running) return;
    running = true;
    const btns = document.querySelectorAll('#stRunAll, [data-run]'); btns.forEach((b) => b.disabled = true);
    const t0 = performance.now();
    const cats = only ? [only] : CATS.map((c) => c.id);
    const envCats = cats.filter((c) => CAT[c].env), webCats = cats.filter((c) => !CAT[c].env);
    if (!only) { results = []; renderCats(); } else { results = results.filter((r) => r.cat !== only); box.querySelector(`[data-cat="${only}"] [data-list]`).innerHTML = ''; catCount(only); }
    const total = webCats.reduce((n, c) => n + (T[c] || []).length, 0) + (envCats.length ? 1 : 0) + (webCats.length ? 2 : 0);
    let done = 0; const tick = () => progress(++done, total);
    progress(0, total);
    let x = null;
    try {
      if (envCats.length) {
        status('Kontroly na serveri…');
        try {
          const j = await adminAjax('selftest_env');
          for (const r of j.results) if (envCats.includes(r.cat)) put(r);
        } catch (e) { put({ cat: envCats[0], id: 'env_err', name: 'Kontroly na serveri', s: 'fail', d: e.message }); }
        tick();
      }
      if (webCats.length) {
        status('Vytváram dočasné testovacie účty…');
        x = await adminAjax('selftest_begin');
        x.u = x.users; tick();
        await runWeb(webCats, x, tick);
      }
    } catch (e) {
      put({ cat: webCats[0] || 'ops', id: 'run_err', name: 'Spustenie testov', s: 'fail', d: e.message || String(e) });
    } finally {
      if (x) {
        status('Upratujem testovacie účty…');
        try {
          const j = await adminAjax('selftest_end', { run: x.run });
          const gone = await api(x.u.a, 'list', { view: 'recent' });
          put({ cat: 'ops', id: 'cleanup', name: 'Upratanie po teste', s: j.removed >= 4 && gone.status === 401 ? 'ok' : 'warn',
                d: `Zmazané testovacie účty: ${j.removed} (so súbormi, odkazmi a záznamami).` + (gone.status === 401 ? ' Ich prístup už nefunguje.' : ' Token stále funguje!') });
        } catch (e) { put({ cat: 'ops', id: 'cleanup', name: 'Upratanie po teste', s: 'warn', d: 'Nepodarilo sa: ' + e.message + ' – zmaže sa pri ďalšom teste.' }); }
        tick();
      }
      const ms = performance.now() - t0, c = counts();
      progress(0, 0);
      status(`Hotovo za ${(ms / 1000).toFixed(1)} s · ${c.ok} v poriadku, ${c.warn} upozornení, ${c.fail} chýb.`);
      if (!only) {
        const problems = results.filter((r) => r.s === 'fail' || r.s === 'warn').sort((a, b) => (a.s === 'fail' ? 0 : 1) - (b.s === 'fail' ? 0 : 1)).map((r) => ({ s: r.s, cat: CAT[r.cat].label, name: r.name, d: r.d }));
        adminAjax('selftest_save', { summary: JSON.stringify(Object.assign({ ms: Math.round(ms), cats, problems }, c)) }).catch(() => {});
        if (c.fail) { document.getElementById('stOnly').checked = true; box.classList.add('st-only'); }
      }
      btns.forEach((b) => b.disabled = false);
      running = false;
    }
  }

  /* ---------------- report ---------------- */
  function report() {
    const c = counts(), now = new Date();
    const L = [`Test webu – ${document.title.split(' – ').pop()} · ${now.toLocaleString('sk-SK')}`, location.origin + location.pathname.replace(/admin\.php$/, ''),
      `Výsledok: ${c.ok} v poriadku, ${c.warn} upozornení, ${c.fail} chýb, ${c.info} info, ${c.skip} preskočených`, ''];
    const mark = { ok: '[OK]  ', warn: '[POZOR]', fail: '[CHYBA]', info: '[INFO]', skip: '[--]  ' };
    for (const cat of CATS) {
      const rs = results.filter((r) => r.cat === cat.id && r.s !== 'run' && r.s !== 'wait');
      if (!rs.length) continue;
      L.push('== ' + cat.label + ' ==');
      for (const r of rs) {
        L.push(`${mark[r.s] || r.s} ${r.name}${r.d ? ' – ' + r.d : ''}`);
        if (r.fix && (r.s === 'warn' || r.s === 'fail')) L.push('        Riešenie: ' + r.fix.replace(/<[^>]+>/g, ''));
      }
      L.push('');
    }
    return L.join('\n');
  }
  document.getElementById('stCopy').addEventListener('click', async () => {
    try { await navigator.clipboard.writeText(report()); C.toast('Report je skopírovaný.'); } catch (e) { C.toast('Kopírovanie sa nepodarilo.', 'danger'); }
  });
  document.getElementById('stDownload').addEventListener('click', () => {
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob([report()], { type: 'text/plain;charset=utf-8' }));
    a.download = 'test-webu-' + new Date().toISOString().slice(0, 16).replace(/[T:]/g, '-') + '.txt';
    document.body.appendChild(a); a.click(); a.remove(); setTimeout(() => URL.revokeObjectURL(a.href), 2000);
  });
  document.getElementById('stRunAll').addEventListener('click', () => run(null));
  box.addEventListener('click', (e) => { const b = e.target.closest('[data-run]'); if (b) run(b.dataset.run); });

  renderCats();
  // počet testov v kategóriách z prehliadača
  for (const c of CATS) if (!c.env) { const sec = box.querySelector(`[data-cat="${c.id}"] [data-count]`); if (sec) sec.innerHTML = `<span class="text-body-secondary">${(T[c.id] || []).length} testov</span>`; }
  window.CloudSelfTest = { run, results: () => results, report };
})();
