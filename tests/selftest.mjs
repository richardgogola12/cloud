// Administrácia → Test webu: celý test z prehliadača (ako administrátor).
// Funkčné a bezpečnostné kategórie nesmú mať chybu; nastavenia servera v CI (vstavaný PHP server) sa iba vypíšu.
import { chromium } from 'playwright';
const base = process.env.CLOUD_URL || 'http://127.0.0.1:8080/';
const STRICT = ['Prihlásenie a oprávnenia', 'Útoky', 'Súbory a zložky', 'Zdieľanie a verejné odkazy', 'Aplikácie a sieťový disk', 'Stránky webu'];
const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1280, height: 900 }, locale: 'sk-SK' });
const errs = []; page.on('pageerror', (e) => errs.push(e.message));
await page.goto(base + 'login.php');
await page.fill('#email', 'admin@test.sk'); await page.fill('#password', 'Heslo1234');
await Promise.all([page.waitForURL(/index\.php/), page.click('form button.btn-primary')]);
await page.goto(base + 'admin.php?tab=test');
await page.click('#stRunAll');
await page.waitForFunction(() => /Hotovo/.test(document.getElementById('stStatus').textContent), null, { timeout: 300000 });
const report = await page.evaluate(() => CloudSelfTest.report());
console.log(report);
let bad = 0, cat = '';
for (const l of report.split('\n')) {
  if (l.startsWith('== ')) cat = l.slice(3, -3);
  if (l.startsWith('[CHYBA]') && STRICT.some((s) => cat.startsWith(s))) { bad++; console.log('✘ ' + cat + ': ' + l); }
  if (l.startsWith('[POZOR]') && cat.startsWith('Prevádzka') && l.includes('Upratanie')) { bad++; console.log('✘ upratanie: ' + l); }
}
const left = await page.evaluate(async () => (await fetch('admin.php?tab=users&q=selftest-', { credentials: 'same-origin' })).text());
if (/cloud-selftest\.invalid/.test(left)) { bad++; console.log('✘ testovacie účty ostali v databáze'); }
if (errs.length) { bad++; console.log('✘ chyby JavaScriptu: ' + errs.join(' | ')); }
// druhý beh jednej kategórie (samostatné spustenie)
await page.evaluate(() => { const o = document.getElementById('stOnly'); if (o.checked) o.click(); });
await page.click('[data-run="share"]');
await page.waitForFunction(() => /Hotovo/.test(document.getElementById('stStatus').textContent) && !document.getElementById('stRunAll').disabled, null, { timeout: 120000 });
const share = await page.evaluate(() => CloudSelfTest.results().filter((r) => r.cat === 'share'));
if (share.length < 8 || share.some((r) => r.s === 'fail')) { bad++; console.log('✘ samostatné spustenie kategórie Zdieľanie: ' + JSON.stringify(share.filter((r) => r.s !== 'ok'))); }
await browser.close();
console.log(bad ? `Test webu: ${bad} problémov` : 'Test webu: všetko v poriadku');
process.exit(bad ? 1 : 0);
