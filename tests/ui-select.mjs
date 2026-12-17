// Ovládanie myšou ako v Disku Google: klik vyberie, Ctrl/Shift+klik, dvojklik otvorí, skratky bez kontextového menu; dotyk otvára ťuknutím.
// Spúšťa sa v GitHub Actions po help-demo.php (používateľka jana@demo.sk).
import { chromium, devices } from 'playwright';
const base = 'http://127.0.0.1:8080/';
const browser = await chromium.launch();
let fails = 0;
const ok = (c, m) => { console.log((c ? '  ✔ ' : '  ✘ ') + m); if (!c) fails++; };
const wait = (p, ms = 500) => p.waitForTimeout(ms);
async function login(page) {
  await page.goto(base + 'login.php');
  await page.fill('#email', 'jana@demo.sk'); await page.fill('#password', 'Demo12345');
  await Promise.all([page.waitForURL(/index\.php/), page.click('form button.btn-primary')]);
  await wait(page, 1500);
  await page.evaluate(() => document.querySelectorAll('.modal.show').forEach(m => bootstrap.Modal.getInstance(m)?.hide()));
  await wait(page, 500);
}
const selCount = (p) => p.evaluate(() => document.querySelectorAll('#items [data-key].selected').length);
const ctxOpen = (p) => p.evaluate(() => !!document.querySelector('.ctx-menu.show, #ctxMenu.show'));
const modalOpen = (p) => p.evaluate(() => !!document.querySelector('.modal.show'));

{
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 800 }, locale: 'sk-SK' });
  const p = await ctx.newPage();
  const errs = []; p.on('pageerror', e => errs.push(e.message));
  await login(p);
  for (const layout of ['list', 'grid']) {
    await p.keyboard.press('Escape'); await wait(p, 200);
    const b = p.locator(`[data-view="${layout}"]`); if (await b.isVisible()) { await b.click(); await wait(p, 700); }
    const files = p.locator('#items [data-key^="f:"]');
    const n = await files.count();
    ok(n >= 3, `${layout}: súbory v zozname (${n})`);
    await files.nth(0).click(); await wait(p);
    ok((await selCount(p)) === 1 && !(await ctxOpen(p)) && !(await modalOpen(p)), `${layout}: klik vyberie súbor bez menu a bez otvorenia`);
    await p.keyboard.press('F2'); await wait(p, 700);
    ok(await modalOpen(p), `${layout}: F2 po kliknutí otvorí premenovanie`);
    await p.keyboard.press('Escape'); await wait(p, 600);
    await files.nth(0).click(); await wait(p, 300);
    await p.keyboard.press('Control+c'); await wait(p, 400);
    ok(await p.evaluate(() => /Skopírované/.test(document.body.innerText)), `${layout}: Ctrl+C po kliknutí`);
    await files.nth(1).click({ modifiers: ['Control'] }); await wait(p, 300);
    ok((await selCount(p)) === 2, `${layout}: Ctrl+klik pridá`);
    await files.nth(0).click(); await wait(p, 200);
    await files.nth(2).click({ modifiers: ['Shift'] }); await wait(p, 300);
    ok((await selCount(p)) === 3, `${layout}: Shift+klik rozsah (${await selCount(p)})`);
    await files.nth(1).click(); await wait(p, 300);
    ok((await selCount(p)) === 1, `${layout}: obyčajný klik nahradí výber`);
    await p.keyboard.press('Escape'); await wait(p, 300);
    ok((await selCount(p)) === 0, `${layout}: Esc zruší výber`);
    await files.nth(0).click(); await wait(p, 300);
    const box = await p.locator('.app-main').boundingBox();
    await p.evaluate(() => document.querySelectorAll('.toast').forEach(t => t.remove()));
    await p.mouse.click(box.x + 120, box.y + box.height - 80); await wait(p, 300);
    ok((await selCount(p)) === 0, `${layout}: klik na prázdne miesto zruší výber`);
  }
  // dvojklik na súbor otvorí náhľad, na zložku ju otvorí
  await p.locator('#items [data-key^="f:"]').nth(0).dblclick(); await wait(p, 1000);
  ok(await p.evaluate(() => document.querySelector('#previewModal')?.classList.contains('show') || location.hash.length > 1 || !!document.querySelector('.modal.show')), 'dvojklik otvorí súbor');
  await p.keyboard.press('Escape'); await wait(p, 600);
  await p.evaluate(() => document.querySelectorAll('.modal.show').forEach(m => bootstrap.Modal.getInstance(m)?.hide())); await wait(p, 400);
  await p.evaluate(() => { location.hash = '#'; }); await wait(p, 1000);
  const h0 = await p.evaluate(() => location.hash);
  const folder = p.locator('#items [data-key^="d:"]').first();
  if (await folder.count()) { await folder.dblclick(); await wait(p, 1000); ok((await p.evaluate(() => location.hash)) !== h0, 'dvojklik otvorí zložku'); }
  // voľba „jeden klik otvorí“
  await p.evaluate(() => CloudUI.set('dblopen', false)); await p.evaluate(() => { location.hash = '#'; }); await wait(p, 1000);
  if (await folder.count()) { const h1 = await p.evaluate(() => location.hash); await p.locator('#items [data-key^="d:"]').first().click(); await wait(p, 1000); ok((await p.evaluate(() => location.hash)) !== h1, 'vypnutá voľba: jeden klik otvorí zložku'); }
  await p.evaluate(() => CloudUI.set('dblopen', null, true)); await wait(p, 1200);
  ok(errs.length === 0, 'počítač: bez chýb JavaScriptu ' + errs.join(' | '));
  await ctx.close();
}
{
  // panel Podrobnosti (ako v Disku Google) a posúvanie ľavého menu na nízkom monitore
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 600 }, locale: 'sk-SK' });
  const p = await ctx.newPage();
  const errs = []; p.on('pageerror', e => errs.push(e.message));
  await login(p);
  await p.evaluate(() => { location.hash = '#'; }); await wait(p, 900);
  const sb = await p.evaluate(() => { const ob = document.querySelector('#sidebar .offcanvas-body'); ob.scrollTop = 1e5; const l = [...ob.querySelectorAll('a,button')].filter(e => e.offsetParent).pop().getBoundingClientRect(); return { sh: ob.scrollHeight, ch: ob.clientHeight, st: ob.scrollTop, bottom: l.bottom, ih: innerHeight }; });
  ok(sb.ch < sb.sh ? sb.st > 0 && sb.bottom <= sb.ih : true, `ľavé menu sa dá posunúť až na koniec (${JSON.stringify(sb)})`);
  const panel = () => p.evaluate(() => { const el = document.getElementById('infoPanel'); return el.hidden ? null : document.getElementById('ipTitle').textContent.trim(); });
  await p.locator('#items [data-key^="f:"]').first().click(); await wait(p, 300);
  const name = await p.locator('#items [data-key^="f:"]').first().evaluate(e => e.querySelector('.name, .item-name, [data-name]')?.textContent.trim() || '');
  await p.keyboard.press('i'); await wait(p, 1200);
  const t1 = await panel();
  ok(t1 && (!name || name.includes(t1) || t1.includes(name.slice(0, 8))), `kláves I otvorí panel Podrobnosti (${t1})`);
  ok(await p.evaluate(() => !!document.querySelector('#ipBody .ip-preview') && /Kto má prístup/.test(document.getElementById('ipBody').textContent) && /Umiestnenie/.test(document.getElementById('ipBody').textContent)), 'panel: náhľad/ikona, prístup a umiestnenie');
  await p.locator('#items [data-key^="d:"]').first().click(); await wait(p, 1200);
  ok(await p.evaluate(() => /Podrobnosti zložky/.test(document.getElementById('ipBody').textContent)), 'panel sa prepne na označenú zložku');
  await p.click('[data-ip-tab="a"]'); await wait(p, 1200);
  ok(await p.evaluate(() => !document.getElementById('ipAct').hidden), 'panel: karta Aktivita');
  await p.click('#ipClose'); await wait(p, 300);
  ok((await panel()) === null, 'panel sa zavrie krížikom');
  await p.keyboard.press('Escape'); await wait(p, 300); // zruší výber – inak lištu (i) prekrýva lišta výberu
  await p.click('#infoToggle'); await wait(p, 1000);
  ok((await panel()) !== null, 'tlačidlo (i) v hlavičke otvorí panel');
  await p.click('#infoToggle'); await wait(p, 300);
  await p.evaluate(() => CloudUI.set('infop', null, true)); await wait(p, 1000);
  ok(errs.length === 0, 'panel: bez chýb JavaScriptu ' + errs.join(' | '));
  await ctx.close();
}
{
  const ctx = await browser.newContext({ ...devices['Pixel 7'], locale: 'sk-SK' });
  const p = await ctx.newPage();
  const errs = []; p.on('pageerror', e => errs.push(e.message));
  await login(p);
  await p.evaluate(() => { location.hash = '#'; }); await wait(p, 1000);
  const folder = p.locator('#items [data-key^="d:"]').first();
  if (await folder.count()) { const h = await p.evaluate(() => location.hash); await folder.tap(); await wait(p, 1200); ok((await p.evaluate(() => location.hash)) !== h, 'mobil: ťuknutie otvorí zložku ako doteraz'); }
  // úzky mobil: lišta výberu sa zmestí
  await p.evaluate(() => { const c = document.querySelectorAll('#items .item-check'); c[c.length - 1].click(); }); await wait(p, 500);
  ok(await p.evaluate(() => [...document.querySelectorAll('#selBar button')].filter(b => b.offsetParent).every(b => b.getBoundingClientRect().right <= innerWidth)), 'mobil: všetky tlačidlá lišty výberu sú na obrazovke');
  await p.locator('#selBar [data-sel="info"]').tap(); await wait(p, 1200);
  ok(await p.evaluate(() => { const r = document.getElementById('infoPanel').getBoundingClientRect(); return !document.getElementById('infoPanel').hidden && r.width >= innerWidth - 1; }), 'mobil: Podrobnosti cez celú obrazovku');
  await p.locator('#ipClose').tap(); await wait(p, 300);
  ok(errs.length === 0, 'mobil: bez chýb JavaScriptu ' + errs.join(' | '));
  await ctx.close();
}
await browser.close();
console.log(fails ? `Ovládanie: ${fails} chýb` : 'Ovládanie: všetko v poriadku');
process.exit(fails ? 1 : 0);
