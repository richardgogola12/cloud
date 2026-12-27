// Test plátna aplikácie Cloud pre Windows (windows/Canvas) v Chromiu – bez hostiteľa WebView2.
// node tests/win-canvas.mjs [out-dir]
import { chromium } from 'playwright';
import { fileURLToPath, pathToFileURL } from 'url';
import path from 'path';
const dir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../windows/Ui/canvas.html');
const out = process.argv[2] || '';
const b = await chromium.launch();
const p = await b.newPage({ viewport: { width: 1200, height: 760 } });
const errs = []; p.on('pageerror', (e) => errs.push(e.message)); p.on('console', (m) => m.type() === 'error' && errs.push(m.text()));
await p.goto(pathToFileURL(dir).href);
const ok = (c, m) => { if (!c) { console.error('FAIL', m); process.exitCode = 1; } else console.log('ok', m); };
ok(await p.isVisible('#empty'), 'prázdny stav');
// syntetický "screenshot"
const data = await p.evaluate(() => { const c = document.createElement('canvas'); c.width = 1600; c.height = 900; const x = c.getContext('2d');
  const g = x.createLinearGradient(0, 0, 1600, 900); g.addColorStop(0, '#dbeafe'); g.addColorStop(1, '#fef3c7'); x.fillStyle = g; x.fillRect(0, 0, 1600, 900);
  x.fillStyle = '#fff'; x.fillRect(100, 100, 1400, 700); x.fillStyle = '#111'; x.font = '40px sans-serif'; x.fillText('Faktúra 2026-118 · demo@demo.sk', 160, 200);
  for (let i = 0; i < 8; i++) { x.fillStyle = i % 2 ? '#e5e7eb' : '#f3f4f6'; x.fillRect(160, 260 + i * 60, 1280, 50); x.fillStyle = '#374151'; x.font = '24px sans-serif'; x.fillText('Položka ' + (i + 1) + '   ' + (i * 13 + 7) + ',00 €', 180, 295 + i * 60); }
  return c.toDataURL('image/png'); });
await p.evaluate((d) => canvasLoad(d, 'Screenshot test'), data);
await p.waitForTimeout(200);
let s = await p.evaluate(() => canvasState());
ok(s.shots === 1 && s.w === 1600, 'screenshot načítaný ' + JSON.stringify(s));
const box = await p.locator('#cv').boundingBox();
const at = (fx, fy) => [box.x + box.width * fx, box.y + box.height * fy];
async function drag(tool, a, c) { await p.keyboard.press(tool); await p.mouse.move(...at(...a)); await p.mouse.down(); await p.mouse.move(...at((a[0] + c[0]) / 2, (a[1] + c[1]) / 2), { steps: 4 }); await p.mouse.move(...at(...c), { steps: 4 }); await p.mouse.up(); }
await drag('a', [0.7, 0.15], [0.45, 0.2]);
await drag('r', [0.08, 0.17], [0.6, 0.26]);
await drag('b', [0.6, 0.17], [0.95, 0.24]);
await drag('h', [0.12, 0.34], [0.5, 0.34]);
await p.keyboard.press('n'); await p.mouse.click(...at(0.07, 0.42)); await p.mouse.click(...at(0.07, 0.49));
await p.keyboard.press('t'); await p.mouse.click(...at(0.62, 0.55)); await p.keyboard.type('Skontrolovať sumu'); await p.keyboard.press('Enter');
s = await p.evaluate(() => canvasState());
ok(s.objs === 7, 'objekty nakreslené: ' + s.objs);
if (out) await p.screenshot({ path: out + '/canvas-annot.png' });
await p.keyboard.press('Control+z'); ok((await p.evaluate(() => canvasState())).objs === 6, 'späť');
await p.keyboard.press('Control+y'); ok((await p.evaluate(() => canvasState())).objs === 7, 'znova');
// výber a posun
await p.keyboard.press('v'); await p.mouse.move(...at(0.07, 0.42)); await p.mouse.down(); await p.mouse.move(...at(0.2, 0.7), { steps: 5 }); await p.mouse.up();
ok(!(await p.isDisabled('#del')), 'objekt vybraný');
await p.keyboard.press('Delete'); ok((await p.evaluate(() => canvasState())).objs === 6, 'zmazanie');
// orezanie
await drag('c', [0.05, 0.08], [0.96, 0.62]); await p.click('#cropok');
s = await p.evaluate(() => canvasState());
ok(s.w < 1600 && s.w > 1300 && s.h < 600, 'orezanie ' + s.w + 'x' + s.h);
const png = await p.evaluate(() => canvasExport());
ok(png.startsWith('data:image/png') && png.length > 20000, 'export PNG ' + png.length);
await p.keyboard.press('Control+z'); ok((await p.evaluate(() => canvasState())).w === 1600, 'späť orezania');
await p.keyboard.press('Control+y');
// druhý screenshot – lišta
await p.evaluate((d) => canvasLoad(d, 'Druhý'), data); await p.waitForTimeout(150);
ok((await p.locator('.shot').count()) === 2, 'lišta snímok');
await p.locator('.shot').nth(1).click(); ok((await p.evaluate(() => canvasState())).objs === 6, 'prepnutie zachová úpravy');
if (out) await p.screenshot({ path: out + '/canvas.png' });
// host bridge simulácia
await p.evaluate(() => canvasFolders([{ id: 1, path: '/' }, { id: 7, path: '/Screenshoty' }], 7));
ok((await p.inputValue('#folder')) === '7', 'zložky z hostiteľa');
// výber zložky s vyhľadávaním (bez ohľadu na diakritiku)
await p.evaluate(() => canvasFolders([{ id: 0, path: 'Môj disk' }, { id: 3, path: 'Môj disk / Dokumenty' }, { id: 7, path: 'Môj disk / Autoupload / Screenshoty' }, { id: 9, path: 'Môj disk / Hasiči / Súťaže 2026' }], 7));
ok((await p.textContent('#folderLbl')) === 'Screenshoty', 'tlačidlo ukazuje zložku');
await p.click('#folderBtn'); ok(await p.isVisible('#fq'), 'okno výberu sa otvorí');
ok(await p.isVisible('#flist li .n') && await p.isVisible('#folderLbl'), 'názvy zložiek sú viditeľné');
await p.fill('#fq', 'sutaze'); ok((await p.locator('#flist li').count()) === 1, 'hľadanie bez diakritiky');
ok((await p.innerHTML('#flist li')).includes('<mark>'), 'zvýraznenie nájdeného');
await p.keyboard.press('Enter');
ok((await p.inputValue('#folder')) === '9' && !(await p.isVisible('#fq')), 'výber Enterom');
await p.keyboard.press('Control+f'); await p.fill('#fq', 'dok');
await p.locator('#flist li').first().click();
ok((await p.inputValue('#folder')) === '3', 'výber kliknutím (Ctrl+F)');
await p.keyboard.press('Control+f'); await p.keyboard.press('Escape'); ok(!(await p.isVisible('#fq')), 'Esc zavrie');
// zamknutá zložka – heslo priamo na plátne (hostiteľa simuluje zachytenie postMessage)
await p.evaluate(() => { window.__posted = []; window.chrome = window.chrome || {}; });
await p.evaluate(() => canvasLocked({ id: 5, name: 'Trezor', err: '' })); await p.waitForTimeout(120);
ok(await p.isVisible('#lockdlg') && (await p.textContent('#lockname')) === 'Trezor', 'okno s heslom pre zamknutú zložku');
ok(await p.evaluate(() => document.activeElement.id === 'lockpw'), 'kurzor v poli hesla');
await p.keyboard.press('Enter'); ok(await p.isVisible('#lockdlg'), 'prázdne heslo sa neodošle');
await p.evaluate(() => canvasLocked({ id: 5, name: 'Trezor', err: 'Nesprávne heslo zložky.' }));
ok((await p.textContent('#lockerr')) === 'Nesprávne heslo zložky.' && await p.isVisible('#lockerr'), 'chyba pri zlom hesle');
await p.evaluate(() => canvasResult({ id: 5, op: 'upload', ok: true, msg: 'Nahraté do Cloudu' }));
ok(!(await p.isVisible('#lockdlg')), 'po nahratí sa okno zavrie');
await p.evaluate(() => canvasLocked({ id: 6, name: 'Trezor', err: '' })); await p.waitForTimeout(120);
await p.keyboard.press('Escape'); ok(!(await p.isVisible('#lockdlg')), 'Esc zruší zadávanie hesla');
if (out) { await p.evaluate(() => canvasLocked({ id: 7, name: 'Hasiči – súkromné', err: '' })); await p.waitForTimeout(120); await p.screenshot({ path: out + '/canvas-lock.png' }); await p.keyboard.press('Escape'); }
// užšie okno (do 1280 px) – názvy zložiek musia ostať viditeľné
await p.setViewportSize({ width: 1100, height: 700 });
await p.click('#folderBtn');
ok(await p.isVisible('#flist li .n') && (await p.locator('#flist li .n').first().boundingBox()).width > 20, 'užšie okno: názvy v zozname');
ok((await p.locator('#folderLbl').boundingBox() || { width: 0 }).width > 20, 'užšie okno: názov na tlačidle');
await p.keyboard.press('Escape');
ok(errs.length === 0, 'bez chýb v konzole ' + errs.join(' | '));
await b.close();
