// Test rozhrania klienta Cloud pre Windows (windows/Ui/app.html) v Chromiu so simulovaným hostiteľom.
// node tests/win-ui.mjs [out-dir] [dark]
import { chromium } from 'playwright';
import { fileURLToPath, pathToFileURL } from 'url';
import path from 'path';
const page0 = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../windows/Ui/app.html');
const out = process.argv[2] || '';
const dark = process.argv[3] === 'dark';
const now = Date.now(), min = 60000;
const STATE = {
  version: '1.0.9', update: null, servers: ['https://cloud.demo.sk'],
  account: { name: 'Jana Nováková', email: 'jana@demo.sk', host: 'cloud.demo.sk' },
  accounts: [{ key: 'a', name: 'Jana Nováková', email: 'jana@demo.sk', host: 'cloud.demo.sk', current: true, sync: true },
             { key: 'b', name: 'Peter Demo', email: 'peter@demo.sk', host: 'cloud.demo.sk', current: false, sync: false }],
  quota: { used: 3.4e9, quota: 10e9, used_h: '3,4 GB', quota_h: '10 GB' },
  sync: { enabled: true, pairs: 2, pending: 0, errors: 0, queue: 2, last: now - 2 * min,
          uploading: { name: 'Prezentácia jeseň.pptx', pct: 42 }, active: [{ name: 'Prezentácia jeseň.pptx', folder: 'Môj disk / Dokumenty', pct: 42, size: 8.2e6 }, { name: 'IMG_2041.jpg', folder: 'Môj disk / Fotky', pct: 0, size: 3.1e6 }] },
  activity: [
    { name: 'Screenshot 2026-12-11 11.58.02.png', folder: 'Môj disk / Screenshoty', time: now - 3 * min, kind: 'shot', local: 'C:\\Users\\Jana\\Pictures\\Screenshots\\a.png' },
    { name: 'Faktúra 2026-118.pdf', folder: 'Môj disk / Dokumenty', time: now - 18 * min, kind: 'up', local: 'C:\\Users\\Jana\\Documents\\Faktúra 2026-118.pdf' },
    { name: 'Rozpočet domácnosti.xlsx', folder: 'Môj disk / Dokumenty', time: now - 50 * min, kind: 'ver', local: 'C:\\x.xlsx' },
    { name: 'video_dovolenka.mp4', folder: 'Môj disk / Videá', time: now - 26 * 60 * min, kind: 'err', msg: 'Nedostatok miesta v Cloude' },
    { name: 'Poznámky.txt', folder: 'Môj disk', time: now - 27 * 60 * min, kind: 'up' },
  ],
  notifications: [
    { title: 'Peter Demo s tebou zdieľal zložku', body: 'Výlet Tatry', icon: 'bi-share', date: new Date(now - 30 * min).toISOString(), read: false, link: 'index.php#shared' },
    { title: 'Nové prihlásenie', body: 'Windows · PC-JANA', icon: 'bi-shield-check', date: new Date(now - 300 * min).toISOString(), read: true, link: 'profile.php#sessions' },
  ],
  pairs: [
    { id: 'p1', name: 'Dokumenty', local: 'C:\\Users\\Jana\\Documents', remoteId: 2, remotePath: 'Môj disk / Dokumenty', delay: 10, subfolders: true, deleteAfter: false, enabled: true, done: 412, pending: 1, errors: 0 },
    { id: 'p2', name: 'Screenshots', local: 'C:\\Users\\Jana\\Pictures\\Screenshots', remoteId: 3, remotePath: 'Môj disk / Screenshoty', delay: 30, subfolders: false, deleteAfter: true, enabled: true, done: 57, pending: 0, errors: 0 },
  ],
  drive: { enabled: false, letter: '', connected: false, busy: false, status: '', letters: ['G', 'H', 'K', 'Z'], mine: true },
  snip: { hotkey: 'Ctrl+Shift+X', error: null, options: ['Ctrl+Shift+X', 'Ctrl+Alt+X', 'Ctrl+Shift+Q', 'Ctrl+Alt+S', 'PrtScn', ''] },
  settings: { SyncEnabled: true, UnmeteredOnly: false, IntervalMin: 15, Autostart: true, SendTo: true, Notify: true, AutoUpdate: true, ShotsEnabled: true, ShotsMode: 0, ShotsOpen: true, ShotsFolder: true, ShotsAutoUpload: false, ShotsUploadFolder: 3 },
  log: [{ ts: '11:58:04', msg: 'Screenshots/a.png → Môj disk / Screenshoty (nahraté)', ok: true }, { ts: 'včera 9:12', msg: 'video_dovolenka.mp4: Nedostatok miesta v Cloude', ok: false }],
};
const FOLDERS = [{ id: 0, path: 'Môj disk' }, { id: 2, path: 'Môj disk / Dokumenty' }, { id: 3, path: 'Môj disk / Screenshoty' }, { id: 4, path: 'Môj disk / Fotky' }];

const b = await chromium.launch();
let fails = 0;
const ok = (c, m) => { console.log((c ? 'ok   ' : 'FAIL ') + m); if (!c) fails++; };
async function open(view, w, h, extra = '') {
  const p = await b.newPage({ viewport: { width: w, height: h }, colorScheme: dark ? 'dark' : 'light' });
  const errs = []; p.on('pageerror', (e) => errs.push(e.message)); p.on('console', (m) => m.type() === 'error' && errs.push(m.text()));
  await p.addInitScript(([state, folders]) => {
    window.__sent = [];
    const ls = [];
    const push = (m) => setTimeout(() => ls.forEach((f) => f({ data: m })), 0);
    window.__push = push;
    window.__cloudHost = {
      addEventListener: (t, f) => ls.push(f),
      postMessage: (m) => {
        window.__sent.push(m);
        if (m.type === 'ready') push({ type: 'state', state });
        if (m.type === 'folders') push({ type: 'folders', list: folders });
        if (m.type === 'pick-folder') push({ type: 'picked', path: 'C:\\Users\\Jana\\Desktop' });
        if (m.type === 'mkdir') { folders.push({ id: 9, path: 'Môj disk / ' + m.name }); push({ type: 'mkdir', ok: true, id: 9, list: folders }); }
        if (m.type === 'pair-save') push({ type: 'pair-saved', ok: true, msg: 'Zložka pridaná' });
        if (m.type === 'login') push({ type: 'login-result', ok: false, needCode: true, error: 'Zadaj overovací kód z aplikácie (alebo záložný kód).' });
      },
    };
  }, [STATE, FOLDERS]);
  await p.goto(pathToFileURL(page0).href + '?view=' + view + extra);
  await p.waitForTimeout(250);
  return { p, errs };
}
const sent = (p, type) => p.evaluate((t) => window.__sent.filter((m) => m.type === t), type);
const shot = (p, n) => out && p.screenshot({ path: out + '/' + n + (dark ? '-dark' : '') + '.png' });

// ---- panel ----
let { p, errs } = await open('panel', 380, 600);
ok(await p.isVisible('text=Nahrávam 2 súbory'), 'panel: stav nahrávania');
ok(await p.isVisible('text=Faktúra 2026-118.pdf'), 'panel: aktivita');
ok(await p.isVisible('text=Využité 3,4 GB z 10 GB'), 'panel: úložisko');
await shot(p, 'panel');
await p.click('[data-tab=notif]');
ok(await p.isVisible('text=Peter Demo s tebou zdieľal zložku'), 'panel: upozornenia');
ok((await sent(p, 'notif-read')).length === 1, 'panel: upozornenia prečítané');
await shot(p, 'panel-upozornenia');
await p.click('#pMenu');
ok(await p.isVisible('text=Predvoľby'), 'panel: ponuka');
// hostiteľ posiela stav každú sekundu – ponuka nesmie zmiznúť
await p.evaluate((st) => { st.sync.uploading.pct = 77; window.__push({ type: 'state', state: st }); }, STATE);
await p.waitForTimeout(300);
ok(await p.isVisible('#menu'), 'panel: ponuka ostane otvorená pri novom stave');
await shot(p, 'panel-menu');
await p.click('text=Pozastaviť synchronizáciu');
ok((await sent(p, 'set')).some((m) => m.key === 'SyncEnabled' && m.value === false), 'panel: pozastavenie');
await p.click('#pAcc');
ok(await p.isVisible('text=peter@demo.sk · cloud.demo.sk'), 'panel: účty');
await p.click('text=peter@demo.sk · cloud.demo.sk');
ok((await sent(p, 'switch-account')).some((m) => m.key === 'b'), 'panel: prepnutie účtu');
// nahratie súborov (Odoslať do)
await p.evaluate(() => window.__push({ type: 'upload', files: [{ name: 'zmluva.pdf', path: 'C:\\zmluva.pdf', size: 120000 }, { name: 'Fotky', path: 'C:\\Fotky', dir: true }], folder: 2 }));
await p.waitForTimeout(200);
ok(await p.isVisible('text=Nahrať do Cloudu'), 'panel: dialóg nahratia');
await shot(p, 'panel-nahrat');
await p.click('#uGo');
const up = (await sent(p, 'upload-start'))[0];
ok(up && up.folder === 2 && up.files.length === 2, 'panel: nahratie do zvolenej zložky');
await p.click('#qSnip');
ok((await sent(p, 'snip')).length === 1, 'panel: výrez');
ok(errs.length === 0, 'panel: bez chýb ' + errs.join(' | '));
// prázdny stav
await p.evaluate((s) => window.__push({ type: 'state', state: Object.assign({}, s, { activity: [], sync: { enabled: true, pairs: 0 }, pairs: [] }) }), STATE);
await p.click('[data-tab=activity]');
await p.waitForTimeout(100);
ok(await p.isVisible('text=Žiadne zložky na zálohovanie'), 'panel: prázdny stav');
await shot(p, 'panel-prazdny');
await p.close();

// ---- predvoľby ----
({ p, errs } = await open('prefs', 960, 640));
ok(await p.isVisible('text=C:\\Users\\Jana\\Documents'), 'predvoľby: zložky');
await shot(p, 'predvolby');
await p.click('#addPair');
await p.waitForTimeout(150);
await p.click('#ePick');
await p.waitForTimeout(100);
ok((await p.inputValue('#eLocal')) === 'C:\\Users\\Jana\\Desktop', 'predvoľby: výber zložky v počítači');
await p.fill('#eDelay', '45');
await p.dispatchEvent('#eDelay', 'input');
ok(await p.isVisible('text=Počkať pred nahratím: 45 sekúnd'), 'predvoľby: posuvník oneskorenia');
await p.click('#eNew'); await p.waitForTimeout(100);
await p.fill('#nfName', 'Plocha'); await p.click('#nfOk'); await p.waitForTimeout(150);
ok((await p.inputValue('#eRemote')) === '9' && (await p.inputValue('#eLocal')) === 'C:\\Users\\Jana\\Desktop', 'predvoľby: nová zložka v Cloude, výber ostal');
await shot(p, 'predvolby-pridat');
await p.click('#eOk');
const ps = (await sent(p, 'pair-save'))[0];
ok(ps && ps.pair.local === 'C:\\Users\\Jana\\Desktop' && ps.pair.remoteId === 9 && ps.pair.delay === 45, 'predvoľby: uloženie zložky ' + JSON.stringify(ps && ps.pair));
await p.waitForTimeout(100);
ok(await p.isHidden('#modal'), 'predvoľby: dialóg zavretý');
await p.click('[data-pair-menu="1"]');
await p.click('text=Prestať zálohovať'); await p.click('#cOk');
ok((await sent(p, 'pair-remove')).some((m) => m.id === 'p2'), 'predvoľby: odstránenie zložky');
await p.click('[data-sec=drive]'); await p.waitForTimeout(150);
await p.selectOption('#drLetter', 'K'); await p.click('#drOn');
ok((await sent(p, 'drive-connect')).some((m) => m.letter === 'K'), 'predvoľby: pripojenie jednotky K:');
await p.evaluate((st) => window.__push({ type: 'state', state: Object.assign({}, st, { drive: { enabled: true, letter: 'K', connected: true, busy: false, status: '', letters: ['G', 'K'], mine: true } }) }), STATE);
await p.waitForTimeout(150);
ok(await p.isVisible('text=Pripojené ako K:'), 'predvoľby: jednotka pripojená');
await shot(p, 'predvolby-drive');
await p.click('[data-sec=shots]'); await p.waitForTimeout(120);
await p.selectOption('[data-key=SnipHotkey]', 'Ctrl+Alt+X');
ok((await sent(p, 'set')).some((m) => m.key === 'SnipHotkey' && m.value === 'Ctrl+Alt+X'), 'predvoľby: skratka výrezu');
for (const s of ['account', 'shots', 'general', 'log']) {
  await p.click('[data-sec=' + s + ']'); await p.waitForTimeout(150);
  await shot(p, 'predvolby-' + s);
}
await p.click('[data-sec=general]');
await p.click('[data-key=Autostart]');
ok((await sent(p, 'set')).some((m) => m.key === 'Autostart' && m.value === false), 'predvoľby: prepínač');
ok(errs.length === 0, 'predvoľby: bez chýb ' + errs.join(' | '));
await p.close();

// ---- prihlásenie ----
({ p, errs } = await open('login', 460, 620));
await p.fill('#lEmail', 'jana@demo.sk'); await p.fill('#lPass', 'heslo');
await p.click('#lGo'); await p.waitForTimeout(150);
ok(await p.isVisible('#lCode'), 'prihlásenie: dvojstupňový kód');
await shot(p, 'prihlasenie');
ok(errs.length === 0, 'prihlásenie: bez chýb ' + errs.join(' | '));
await b.close();
process.exit(fails ? 1 : 0);
