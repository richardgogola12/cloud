<?php if (!defined('APP_ROOT')) { http_response_code(404); exit; } // len cez include ?>
<?php /* Vývojárska príručka – iba pre administrátorov. */ ?>
<p class="lead">Táto príručka je pre administrátora a vývojára: ako je <?= $app ?> postavený, ako ho nainštalovať na Raspberry Pi,
Linux, Docker aj Windows, ako ho spravovať, zálohovať, aktualizovať a ako do neho pridávať nové funkcie.</p>

<?= h2('architektura', 'bi-diagram-3', 'Architektúra') ?>
<ul>
  <li><b>Server</b> – PHP 8.2+ bez frameworku, MySQL 8 / MariaDB 10.6+ (všetky tabuľky s prefixom, predvolene <code>cloud_</code>), Bootstrap 5, jQuery + Select2. Žiadne požiadavky na cudzie servery – knižnice sú v <code>assets/vendor</code>.</li>
  <li><b>Frontend</b> – jedna stránka disku (<code>index.php</code> + <code>assets/js/drive.js</code>), ktorá sa rozpráva s JSON API <code>api.php</code>. Ostatné stránky (účet, administrácia, príručka) sú klasické PHP stránky. PWA so <code>sw.js</code> (offline stránka, zdieľanie do aplikácie).</li>
  <li><b>Windows aplikácia</b> – klient v lište ako Disk Google pre počítač (C# + WebView2): zálohovanie zložiek, nahrávanie (Odoslať do), aktivita, upozornenia, samoaktualizácia a plátno na screenshoty.</li>
  <li><b>Android aplikácia</b> – Kotlin, WebView, ktorý zobrazuje ten istý web + natívne časti: prihlásenie, viac účtov, synchronizácia zložiek, nahrávanie na pozadí, zdieľanie do Cloudu, odtlačok prsta, upozornenia, samoaktualizácia.</li>
  <li><b>Úložisko</b> – súbory na disku servera v <code>storage/files/&lt;id používateľa&gt;/&lt;náhodný názov&gt;</code>, voliteľne šifrované AES-256-GCM. Názvy, zložky a metadáta sú v databáze.</li>
  <li><b>Aktualizácie</b> – vydania na GitHube (balík servera <code>cloud-server-X.Y.Z.zip</code> a <code>cloud-android.apk</code>); server sa aktualizuje z Administrácie jedným tlačidlom.</li>
</ul>
<h3>Priečinky</h3>
<table class="table table-sm">
  <tbody>
    <tr><td><code>server/*.php</code></td><td>Vstupné stránky: <code>index.php</code> (disk), <code>api.php</code> (JSON API), <code>app.php</code> (API Android aplikácie), <code>admin.php</code>, <code>profile.php</code>, <code>help.php</code>, <code>s.php</code> (verejné odkazy), <code>dav.php</code> (WebDAV), <code>login/register/forgot/reset/verify.php</code>, <code>passkey.php</code>, <code>switch.php</code> (viac účtov), <code>avatar.php</code>, <code>share-target.php</code></td></tr>
    <tr><td><code>server/inc/</code></td><td>Logika (cez web nedostupná): <code>core.php</code> (štart, DB, session, prihlásenie, načítanie modulov), <code>files.php</code> (úložisko, prístupy, miniatúry, údržba), <code>crypto.php</code>, <code>migrate.php</code>, <code>search.php</code>, <code>lock.php</code>, <code>activity.php</code>, <code>photos.php</code>, <code>digest.php</code>, <code>totp.php</code> (dvojstupňové overenie), <code>backup.php</code> (zálohy), <code>report.php</code> (limit hostingu, mesačný report), <code>platform.php</code>, <code>maintenance.php</code>, <code>updater.php</code>, <code>mailer.php</code>, <code>notify.php</code>, <code>avatar.php</code>, <code>views/</code> (spoločné časti stránok), <code>help/</code> (táto príručka)</td></tr>
    <tr><td><code>server/assets/</code></td><td><code>js/</code> (drive.js, common.js, tour.js, admin-*.js, passkey.js, profile.js, sheet.js + lsheet.js + lsheet-io.js + lsheet-print.js – editor tabuliek, ldoc*.js – editor dokumentov, gmenu.js – ponuky oboch editorov), <code>css/app.css</code>, <code>vendor/</code> (knižnice), <code>help/</code> (snímky príručky), ikony</td></tr>
    <tr><td><code>server/install/</code></td><td>Inštalátor a <code>schema.sql</code> (základné tabuľky; novšie pridávajú migrácie)</td></tr>
    <tr><td><code>server/storage/</code></td><td>Predvolené úložisko (lepšie mimo webového priečinka – <code>storage_path</code>)</td></tr>
    <tr><td><code>android/</code></td><td>Projekt aplikácie (Gradle)</td></tr>
    <tr><td><code>windows/</code></td><td>Windows aplikácia (C# .NET 8 + WebView2) a plátno na screenshoty (<code>windows/Canvas</code>)</td></tr>
    <tr><td><code>tests/</code></td><td><code>e2e.php</code> (end-to-end testy), <code>screens.mjs</code> (snímky a kontroly v Playwright), <code>help-demo.php</code> + <code>help-shots.mjs</code> (snímky príručky), <code>setup.php</code>, <code>housekeeping.php</code></td></tr>
    <tr><td><code>.github/workflows/</code></td><td><code>tests.yml</code> (testy: MySQL, MariaDB ako na Pi, Windows, Android lint), <code>server.yml</code> (vydanie servera), <code>android.yml</code> (zostavenie APK), <code>windows.yml</code> (Windows aplikácia), <code>vendor.yml</code> (kontrola knižníc)</td></tr>
    <tr><td><code>tools/backup-decrypt.php</code></td><td>Rozšifruje zálohu databázy (<code>php tools/backup-decrypt.php záloha.sql.gz.enc</code>)</td></tr>
    <tr><td><code>tools/fetch-vendor.sh</code></td><td>Stiahne knižnice do <code>assets/vendor</code>; <code>tools/patch-luckysheet.py</code> + <code>luckysheet-sk.json</code> preložia Luckysheet do slovenčiny a odstránia odkazy na cudzie servery</td></tr>
    <tr><td><code>server/sheet.php</code></td><td>Editor tabuliek (Luckysheet v rámci nad diskom). Prevod súborov: <code>lsheet-io.js</code> (ExcelJS pre .xlsx, SheetJS pre .ods/.xls/.csv). Grafy, ktoré .xlsx neudrží, sú v tabuľke <code>cloud_sheet_extras</code> (platia iba pre verziu súboru, ku ktorej boli uložené).</td></tr>
  </tbody>
</table>

<?= h2('instalacia', 'bi-download', 'Inštalácia') ?>
<h3>Požiadavky</h3>
<ul>
  <li>PHP 8.2+ s rozšíreniami <code>pdo_mysql, gd, zip, mbstring, openssl, fileinfo, exif, curl</code>; odporúčaný <b>OPcache</b>.</li>
  <li>MySQL 8 alebo MariaDB 10.6+ (testované MySQL 8.4 a MariaDB 10.11).</li>
  <li>Webový server: Apache (pravidlá v <code>.htaccess</code>), IIS (pravidlá v <code>web.config</code>), nginx (pravidlá treba doplniť ručne – Prehľad v administrácii ukáže presné riadky), alebo LiteSpeed / Caddy.</li>
  <li>Voliteľne: <code>ffmpeg</code> (miniatúry a dátum videí), <code>pdftotext</code> z balíka poppler (hľadanie v PDF).</li>
</ul>
<h3>Postup</h3>
<ol class="steps">
  <li>Nahraj obsah priečinka <code>server/</code> (alebo rozbaľ balík z vydania) do webového priečinka, napr. <code>/var/www/html/cloud</code>.</li>
  <li>Skopíruj <code>config.sample.php</code> na <code>config.php</code> a vyplň databázu, <code>app_url</code>, <code>storage_path</code>, názov session a SMTP.</li>
  <li>Vytvor prázdnu databázu a používateľa s právami na ňu.</li>
  <li>Otvor <code>https://server/cloud/install/</code>, vytvor administrátora a potom priečinok <code>install/</code> zmaž.</li>
  <li>V <b>Administrácii → Prehľad</b> skontroluj kartu <b>Beží na</b> (ochrana úložiska, programy) a <b>Stav servera</b>.</li>
</ol>
<h3>Raspberry Pi (Docker / Portainer)</h3>
<p>Odporúčaná zostava: kontajner PHP-Apache (napr. vlastný obraz s rozšíreniami), <code>mariadb:10.11</code> a voliteľne phpMyAdmin. Úložisko daj na
<b>USB/SSD disk</b>, nie na SD kartu (Prehľad to sám zistí a upozorní). Programy sa inštalujú do kontajnera:</p>
<pre>docker exec -u 0 &lt;php-kontajner&gt; sh -c "apt-get update &amp;&amp; apt-get install -y ffmpeg poppler-utils"</pre>
<p>Po novom vytvorení kontajnera (update stacku) treba príkaz zopakovať – natrvalo ich pridaj do Dockerfile obrazu. Reštart Pi ani kontajnera ich nezmaže.
Prístup zvonku je najjednoduchší cez <b>Tailscale</b> (HTTPS certifikát z <code>*.ts.net</code>).</p>
<h3>Windows Server</h3>
<ul>
  <li><b>IIS</b>: nainštaluj PHP (FastCGI) a modul URL Rewrite je voliteľný; súbor <code>web.config</code> je súčasťou balíka (zakáže <code>inc/</code>, <code>storage/</code>, citlivé súbory, nastaví typy a limit nahrávania, vypne WebDAV modul IIS). Obslužnej rutine PHP povoľ všetky metódy (kvôli sieťovému disku).</li>
  <li><b>XAMPP / WAMP (Apache)</b>: stačí <code>.htaccess</code> a <code>AllowOverride All</code>.</li>
  <li>ffmpeg rozbaľ tak, aby bol <code>C:\ffmpeg\bin\ffmpeg.exe</code>, poppler do <code>C:\poppler\Library\bin</code> – Cloud ich nájde sám (aj v PATH). Iný priečinok nastavíš v <code>config.php</code>: <code>'tools_path' =&gt; 'D:\\nastroje\\ffmpeg\\bin'</code>.</li>
  <li>Stav servera (RAM, CPU, čas behu, typ disku) sa číta cez CIM/PowerShell; ak ho správca zakáže, údaje ostanú prázdne.</li>
</ul>
<h3>nginx</h3>
<pre>location ~ ^/(.*/)?(inc|storage)/ { deny all; return 404; }
location ~ /(config|secret\.key)\.php$ { deny all; }
client_max_body_size 520m;   # aspoň veľkosť jednej časti nahrávania</pre>

<?= h2('konfiguracia', 'bi-sliders', 'Konfigurácia') ?>
<h3>config.php</h3>
<table class="table table-sm">
  <thead><tr><th>Kľúč</th><th>Význam</th></tr></thead>
  <tbody>
    <tr><td><code>app_name</code>, <code>app_url</code></td><td>Názov a verejná adresa (bez lomky na konci) – pre e-maily a passkeys</td></tr>
    <tr><td><code>timezone</code></td><td>Časové pásmo (napr. Europe/Bratislava) – dôležité pre e-mailové súhrny</td></tr>
    <tr><td><code>db_host, db_name, db_user, db_pass, db_prefix</code></td><td>Databáza; prefix umožní zdieľať DB s inými webmi</td></tr>
    <tr><td><code>storage_path</code></td><td>Úložisko – ideálne mimo webového priečinka (napr. <code>/srv/cloud-data</code> alebo <code>D:\cloud-data</code>)</td></tr>
    <tr><td><code>session_name</code>, <code>session_lifetime</code></td><td>Vlastná session cookie (izolácia od iných webov na doméne)</td></tr>
    <tr><td><code>default_quota</code></td><td>Predvolená kvóta (v Administrácii sa dá prepísať)</td></tr>
    <tr><td><code>smtp_*</code></td><td>Odosielanie e-mailov (dá sa nastaviť aj v Administrácii → E-mail)</td></tr>
    <tr><td><code>encryption_key</code></td><td>Voliteľný hlavný kľúč šifrovania; inak sa vytvorí <code>secret.key.php</code></td></tr>
    <tr><td><code>tools_path</code></td><td>Voliteľné priečinky s ffmpeg / pdftotext (oddelené <code>;</code>)</td></tr>
    <tr><td><code>update_repo</code></td><td>GitHub repozitár s vydaniami v tvare <code>vlastník/repozitár</code></td></tr>
  </tbody>
</table>
<div class="warn"><code>config.php</code> a <code>secret.key.php</code> nikdy nedávaj do verejného repozitára (sú v .gitignore) a zálohuj ich.</div>
<h3>Nastavenia v Administrácii</h3>
<?= fig('a-nastavenia', 'Administrácia → Nastavenia.') ?>
<p>Verejná adresa, registrácia (otvorená / so schválením / vypnutá), predvolená kvóta, maximálna veľkosť súboru, overenie e-mailu, e-mail adminom pri registrácii,
upozornenie na nové zariadenie, počet dní v koši a počet verzií. Hodnoty sú v tabuľke <code>cloud_settings</code> (funkcie <code>setting()</code> / <code>setting_set()</code>).</p>

<?= h2('administracia', 'bi-shield-lock', 'Administrácia') ?>
<h3>Prehľad</h3>
<?= fig('a-prehlad', 'Prehľad: disk servera, platforma, stav servera, grafy využitia.') ?>
<p>Disk servera (zaplnenie diskov s úložiskom), karta <b>Beží na</b> – Cloud sám zistí systém (Raspberry Pi / Linux / Docker / Windows / macOS), webový server
(Apache / nginx / IIS / LiteSpeed / Caddy) a režim PHP, overí ochranu úložiska (skúšobný súbor sa pokúsi stiahnuť cez web; výsledok platí 6 hodín) a vypíše nájdené programy.</p>
<?= fig('a-platforma', 'Karta Beží na: platforma, webový server, ochrana úložiska, programy a čo sa prispôsobilo.') ?>
<?= fig('a-stav', 'Stav servera s odporúčaniami na zrýchlenie.') ?>
<h3>Používatelia</h3>
<?= fig('a-pouzivatelia', 'Správa používateľov.') ?>
<p>Schvaľovanie registrácií, rola (používateľ / administrátor), aktívny účet, kvóta (aj hromadne), nové heslo (voliteľne poslať e-mailom),
odhlásenie zo všetkých zariadení, aktivita a zmazanie používateľa so všetkými súbormi.</p>
<div class="note"><b>Verzie súborov:</b> administrátor v nastaveniach určuje <b>najväčší počet verzií</b> na súbor (<code>max_versions</code>, predvolene 10). Každý používateľ si navyše v Môj účet nastaví, <b>ako dlho</b> sa jeho verzie uchovávajú (<code>prefs.version_days</code>, 0 = bez limitu, inak 1–3650 dní od vzniku verzie). Platí to, čo nastane skôr. Verzie zaberajú miesto v kvóte používateľa.</div>
<h3>Bezpečnosť, limit hostingu a mesačný report (Nastavenia)</h3>
<ul>
  <li><b>Vyžadovať od administrátorov dvojstupňové overenie</b> – administrátor bez neho vidí na každej stránke výzvu, aby si ho zapol (Môj účet → Dvojstupňové overenie).
    Ak používateľ stratí telefón aj záložné kódy, v <b>Používatelia</b> → ponuka používateľa → <b>Vypnúť dvojstupňové overenie</b>.</li>
  <li><b>Limit úložiska hostingu</b> (GB) – koľko miesta dáva hosting. Cloud sčíta súbory, verzie a databázu, v Prehľade ukáže kartu <b>Limit hostingu</b> a pri 80 % a 95 % pošle
    administrátorom upozornenie aj e-mail (kontrola raz za hodinu). 0 = nesledovať.</li>
  <li><b>Mesačný report</b> – 1. deň v mesiaci (po 7:00) príde administrátorom e-mail za minulý mesiac: obsadené miesto a nárast, používatelia (noví, aktívni), nahraté súbory,
    neúspešné prihlásenia, prihlásenia z nových zariadení, administrátori s 2FA, stav zálohy, najväčší používatelia a upozornenia (disk, integrita). Tlačidlom ho pošleš hneď.</li>
</ul>
<h3>E-mail (SMTP)</h3>
<?= fig('a-smtp', 'Nastavenie SMTP a testovací e-mail.') ?>
<h3>Záznamy</h3>
<?= fig('a-zaznamy', 'Záznamy udalostí (prihlásenia, zmeny, chyby).') ?>
<h3>Zálohy</h3>
<p>Nočná šifrovaná záloha databázy a súborov – podrobne v kapitole <a href="#zalohy">Zálohy a obnova</a>.</p>
<h3>Údržba</h3>
<?= fig('a-udrzba', 'Údržba: šifrovanie, hľadanie v obsahu, kontrola integrity.') ?>
<ul>
  <li><b>Šifrovanie súborov</b> – zapnutie pre nové súbory, dávkové zašifrovanie existujúcich, stiahnutie kľúča (záloha!).</li>
  <li><b>Hľadanie v obsahu</b> – index textu dokumentov (<code>cloud_file_text</code>, FULLTEXT); dopĺňa sa na pozadí.</li>
  <li><b>Kontrola integrity</b> – súbory v DB bez dát na disku a „siroty“ na disku bez záznamu v DB (môžeš ich zmazať).</li>
</ul>
<h3 id="test-webu">Test webu</h3>
<?= fig('a-test', 'Administrácia → Test: výsledky po kategóriách s návodom na opravu.') ?>
<p><b>Administrácia → Test</b> (aj v menu <b>Nastavenia → Test webu</b>) otestuje celý web jedným tlačidlom – za pár sekúnd až desiatok sekúnd podľa servera.
Každú kategóriu môžeš spustiť aj samostatne. Pri každom upozornení a chybe je <b>návod na opravu</b>; prepínač <b>Zobraziť iba problémy</b> skryje všetko v poriadku.
Výsledok si skopíruješ alebo stiahneš ako textový <b>report</b>; posledný výsledok (dátum, počty, zoznam problémov) ostane na serveri a zobrazí sa pri ďalšom otvorení.</p>
<table class="table table-sm">
  <tr><th>Kategória</th><th>Čo overí</th></tr>
  <tr><td>Server a PHP</td><td>verzia PHP, rozšírenia, <code>display_errors</code>, <code>expose_php</code>, <code>allow_url_include</code>, limity nahrávania a pamäte, OPcache, ffmpeg/HEIC/pdftotext, formáty GD</td></tr>
  <tr><td>Databáza</td><td>pripojenie a odozva, verzia štruktúry, všetky tabuľky, InnoDB, utf8mb4, čas DB vs. PHP, heslá iba ako bcrypt/argon2, súbory bez vlastníka</td></tr>
  <tr><td>Úložisko a šifrovanie</td><td>zápis, dočasné súbory, voľné miesto, ochrana úložiska pred stiahnutím cez web, šifrovanie, práva súborov <code>config.php</code>, kľúča a relácií</td></tr>
  <tr><td>Bezpečnosť – nastavenia</td><td>HTTPS, príznaky cookie (HttpOnly, SameSite, Secure), strict mode relácií, inštalátor, zabudnuté súbory (phpinfo, .env, zálohy configu), 2FA administrátorov, registrácia, <b>blokovanie hádania hesiel</b> (overí sa s vymyslenou IP), neúspešné prihlásenia, IP za proxy</td></tr>
  <tr><td>Bezpečnosť – citlivé súbory a hlavičky</td><td>pokusy stiahnuť cez web <code>config.php</code>, <code>secret.key.php</code>, <code>.git</code>, <code>.env</code>, zdrojáky v <code>inc/</code>, výpisy priečinkov, skúšobný súbor z úložiska, inštalátor; hlavičky X-Frame-Options, nosniff, Referrer-Policy, CSP, HSTS, verzie servera; cookie nečitateľná z JavaScriptu</td></tr>
  <tr><td>Prihlásenie a oprávnenia</td><td>správne/zlé heslo, rovnaká odpoveď pre neexistujúci e-mail, neaktívny účet, 2FA bez kódu a so zlým kódom, odhlásenie zruší token, vymyslený token, API/sťahovanie/administrácia bez prihlásenia, bežný používateľ v administrácii (403), <b>CSRF</b> (bez tokenu, falošný token), zmeny iba cez POST</td></tr>
  <tr><td>Útoky</td><td><b>SQL injection</b> vo vyhľadávaní a parametroch (aj časový útok SLEEP), <b>IDOR</b> – 10 akcií s cudzím súborom, <b>path traversal</b> (<code>../</code>), nahratý PHP skript sa nespustí, HTML/SVG sa neotvorí ako stránka, <b>XSS</b> v mene používateľa, extrémne názvy, viac dát ako ohlásené, obídenie kvóty</td></tr>
  <tr><td>Súbory a zložky</td><td>zložky s diakritikou, nahrávanie po častiach a porovnanie bajt po bajte, Range, pokračovanie prerušeného nahrávania, premenovanie, presun, kópia, informácie, verzie a ochrana pred súbežnou úpravou, hviezdička, farba, štítky, hľadanie, aktivita, miniatúra, ZIP, kôš, zamknutá zložka</td></tr>
  <tr><td>Zdieľanie a verejné odkazy</td><td>oddelenie používateľov, „iba na čítanie“ (nemôže meniť, mazať, nahrávať, zdieľať ďalej), „môže upravovať“, zrušenie zdieľania, verejný odkaz, odkaz s heslom (zlé heslo, súbor mimo zložky, ZIP), vypršaný a zrušený odkaz, odkaz na nahrávanie pre hostí</td></tr>
  <tr><td>Aplikácie a sieťový disk</td><td>API Android/Windows, prihlásenie aplikácie do webu, WebDAV (zlé heslo, nahratie, stiahnutie, cudzí používateľ), manifest a service worker</td></tr>
  <tr><td>Stránky webu</td><td>všetky stránky bez chýb PHP a s časom načítania; nič z cudzích serverov; knižnice v <code>assets/vendor</code></td></tr>
  <tr><td>Rýchlosť</td><td>odozva API, rýchlosť nahrávania a sťahovania, kompresia, cache štýlov a skriptov</td></tr>
  <tr><td>Prevádzka</td><td>SMTP, denná údržba, zálohy, nová verzia, čakajúce účty, upratanie po teste</td></tr>
</table>
<div class="note"><b>Ako to funguje:</b> kontroly servera robí <code>inc/selftest.php</code> (<code>admin.php?ajax=selftest_env</code>). Ostatné testy idú <b>skutočnými HTTP požiadavkami z prehliadača</b>
(<code>assets/js/admin-test.js</code>) – takže overia aj nastavenie web servera, proxy či hostingu. Na to sa vytvoria 4 dočasné účty <code>selftest-…@cloud-selftest.invalid</code>
(A, B s tokenom aplikácie, C neaktívny, D s 2FA, kvóta 8 MB). Na doménu <code>.invalid</code> sa e-maily neposielajú. Po teste sa účty zmažú aj so súbormi, odkazmi, záznamami a pokusmi
o prihlásenie; ak test prerušíš (zavretá stránka), zvyšky staršie ako hodina zmaže ďalší test. Tvoje súbory sa nemenia – iba odomknutie skúšobného odkazu s heslom sa zapíše do tvojej relácie.</div>
<h3>Aktualizácia</h3>
<?= fig('a-aktualizacia', 'Aktualizácia servera a stav Android aplikácie.') ?>
<p>Server si raz denne overí nové vydanie na GitHube a upozorní administrátorov. Tlačidlo <b>Aktualizovať</b> stiahne balík, overí ho, urobí zálohu
(<code>storage/backups</code>, posledných 5), prepíše súbory a spustí migrácie. Nemení <code>config.php</code>, <code>secret.key.php</code>, <code>storage/</code>,
<code>install/</code> a existujúce <code>.htaccess</code>, <code>.user.ini</code>, <code>web.config</code>. Súbory, ktoré už v novej verzii nie sú, zmaže až migrácia.</p>

<?= h2('databaza', 'bi-database', 'Databáza a migrácie') ?>
<table class="table table-sm">
  <tbody>
    <tr><td><code>users</code></td><td>účty (rola, kvóta, <code>totp_secret</code> – kľúč dvojstupňového overenia zašifrovaný hlavným kľúčom, <code>totp_backup</code> – hashe záložných kódov, <code>totp_last</code> – posledný použitý krok proti opakovaniu kódu,
  <code>prefs</code> JSON – stĺpce, súhrn, sprievodca, <code>flash</code>/<code>flash_time</code>, <code>version_days</code>, <code>trash_days</code> – vlastná doba koša, <code>pins</code> – pripnuté zložky…)</td></tr>
    <tr><td><code>folders</code>, <code>files</code></td><td>strom zložiek a súbory (<code>stored_name</code>, <code>enc_key</code>, <code>sha256</code>, <code>taken_at</code>, <code>deleted_at</code>, farba, hviezdička, <code>lock_hash</code>/<code>lock_mode</code> pri zložkách)</td></tr>
    <tr><td><code>file_versions</code></td><td>staršie verzie súborov (<code>created_at</code> = dátum obsahu, <code>versioned_at</code> = kedy verzia vznikla – od neho sa ráta doba uchovania, <code>warned_at</code> = kedy prišlo upozornenie pred zmazaním)</td></tr>
    <tr><td><code>backup_files</code></td><td>ktoré uložené súbory už sú na vzdialenom disku zálohy</td></tr>
    <tr><td><code>sheet_extras</code></td><td>grafy z editora tabuliek, ktoré .xlsx neudrží (platia iba pre verziu súboru, ku ktorej boli uložené)</td></tr>
    <tr><td><code>shares</code>, <code>user_shares</code></td><td>verejné odkazy (token, heslo, platnosť, režim) a zdieľanie s používateľmi</td></tr>
    <tr><td><code>tags</code>, <code>item_tags</code></td><td>štítky</td></tr>
    <tr><td><code>albums</code>, <code>album_items</code></td><td>albumy fotiek</td></tr>
    <tr><td><code>activity</code></td><td>história zmien (pre Aktivitu a vrátenie zložky v čase)</td></tr>
    <tr><td><code>uploads</code></td><td>rozpracované nahrávania po častiach</td></tr>
    <tr><td><code>file_text</code></td><td>index obsahu dokumentov</td></tr>
    <tr><td><code>notifications</code>, <code>devices</code>, <code>sessions</code>, <code>tokens</code>, <code>webauthn</code>, <code>dav_passwords</code></td><td>upozornenia, zariadenia aplikácie, relácie, jednorazové tokeny (overenie, prepínanie účtov), passkeys, heslá sieťového disku</td></tr>
    <tr><td><code>settings</code>, <code>log</code>, <code>login_attempts</code>, <code>password_resets</code>, <code>usage_daily</code></td><td>nastavenia, záznamy, ochrana pred hádaním hesla, obnova hesla, štatistika pre graf</td></tr>
  </tbody>
</table>
<h3>Ako pridať migráciu</h3>
<ol class="steps">
  <li>V <code>inc/migrate.php</code> zvýš <code>SCHEMA_VERSION</code> (aktuálne <?= (int)SCHEMA_VERSION ?>).</li>
  <li>Pridaj riadok <code>if ($v &lt; N) migrate_vN();</code> a funkciu <code>migrate_vN()</code>. Používaj <code>add_col()</code>, <code>idx_exists()</code>, <code>CREATE TABLE IF NOT EXISTS</code> – migrácia musí byť opakovateľná.</li>
  <li>Migrácie sa spúšťajú samé pri prvej požiadavke po aktualizácii (so zámkom <code>migrate.lock</code>). Do <code>schema.sql</code> nové tabuľky nepridávaj – inštalátor po ňom volá <code>migrate()</code>.</li>
  <li>Ak treba zmazať starý súbor aplikácie, sprav to v migrácii (aktualizácia súbory sama nemaže).</li>
</ol>

<?= h2('bezpecnost-dev', 'bi-shield-lock-fill', 'Bezpečnosť') ?>
<ul>
  <li><b>Prihlásenie</b> – <code>password_hash</code>, limit pokusov podľa IP/e-mailu, passkeys (WebAuthn), „zapamätať si ma“ cez vlastné tokeny, vlastný názov session.</li>
  <li><b>CSRF</b> – každý POST nesie token (<code>csrf_field()</code>, hlavička <code>X-CSRF-Token</code> v <code>Cloud.api</code>); <code>csrf_check()</code>.</li>
  <li><b>Prístup k položkám</b> – vždy cez <code>folder_access()</code> / <code>file_access()</code> a <code>need($acc, 'view'|'edit'|'owner')</code>; zamknuté zložky stráži <code>lock_guard()</code> (výnimka <code>FolderLocked</code>) a <code>filter_locked()</code> v zoznamoch.</li>
  <li><b>Šifrovanie</b> – <code>crypto.php</code>: každý súbor má vlastný kľúč zašifrovaný hlavným kľúčom (envelope), AES-256-GCM po blokoch 64 KB s overením každého bloku – umožňuje čítanie od ľubovoľného miesta (video, Range).</li>
  <li><b>Nič v zariadení</b> – súbory, náhľady, miniatúry a avatary sa posielajú s <code>Cache-Control: private, no-store</code>; service worker drží iba súbory aplikácie.</li>
  <li><b>Hlavičky</b> – každá stránka posiela <code>X-Content-Type-Options: nosniff</code>, <code>X-Frame-Options: SAMEORIGIN</code>, <code>Referrer-Policy: same-origin</code>,
    <code>Content-Security-Policy: frame-ancestors 'self'; object-src 'none'; base-uri 'self'</code> a pri HTTPS <code>Strict-Transport-Security</code> (180 dní). Overíš ich v <a href="#test-webu">Teste webu</a>.</li>
  <li><b>Ochrana úložiska</b> – <code>.htaccess</code>/<code>web.config</code> v koreni aj v <code>storage/</code>; najlepšie je úložisko mimo webového priečinka.</li>
  <li><b>Dvojstupňové overenie</b> – <code>inc/totp.php</code> (RFC 6238, 6 číslic, 30 s, ±1 krok), kľúč zašifrovaný, záložné kódy ako hashe, kód sa nedá použiť dvakrát; neúspešné pokusy sa rátajú do ochrany pred hádaním hesla.</li>
  <li><b>Externé spojenia</b> – iba GitHub (aktualizácie), SMTP a voliteľne vzdialený disk zálohy (WebDAV). jsDelivr je len záloha, ak chýbajú súbory v <code>assets/vendor</code>.</li>
</ul>

<?= h2('api', 'bi-braces', 'API') ?>
<h3>Web – api.php</h3>
<p>Volanie: <code>POST api.php?action=&lt;akcia&gt;</code> (formulár), hlavičky <code>X-Requested-With: XMLHttpRequest</code> a <code>X-CSRF-Token</code>; odpoveď
<code>{"ok":true,…}</code> alebo <code>{"ok":false,"error":"…"}</code>. Vo frontende <code>Cloud.api(url, data)</code> (rieši aj odomknutie zamknutej zložky a opakovanie).</p>
<table class="table table-sm">
  <tbody>
    <tr><td>Zoznamy</td><td><code>list</code> (view: folder, recent, starred, trash, shared, byme, photos, album, tag, search, dupes, activity), <code>folders</code>, <code>info</code> (pole <code>detail</code> pre panel Podrobnosti: typ, veľkosť, umiestnenie, verzie, <code>access</code> – vlastník, ľudia, odkaz, tvoje oprávnenie), <code>suggest</code>, <code>search_meta</code></td></tr>
    <tr><td>Súbory</td><td><code>mkdir, mkfile, upload_init, upload_chunk, upload_cancel, rename, move, copy, delete, restore, purge, empty_trash, star, text, save_text</code>; GET <code>download, thumb, zip</code></td></tr>
    <tr><td>Verzie a história</td><td><code>versions, version_restore, version_delete, activity, folder_rewind</code></td></tr>
    <tr><td>Zdieľanie</td><td><code>share_get, share_link_save, share_link_delete, user_search, share_user_add, share_user_update, share_user_remove, share_leave</code></td></tr>
    <tr><td>Štítky a farby</td><td><code>tags, tag_save, tag_delete, tags_apply, color_set</code></td></tr>
    <tr><td>Fotky</td><td><code>albums, album_save, album_delete, album_add, album_remove, album_cover, memories</code></td></tr>
    <tr><td>Zámky</td><td><code>folder_lock</code> (op: set, change, mode, remove), <code>folder_unlock, folder_relock</code></td></tr>
    <tr><td>Účet</td><td><code>prefs_save</code> (columns, digest, flash, version_days, trash_days), <code>pin</code> (pripnuté zložky), <code>digest_preview, digest_test, tour, notifications*</code></td></tr>
    <tr><td>Dvojstupňové overenie</td><td><code>tfa_setup</code> (nový kľúč v relácii + otpauth adresa), <code>tfa_enable</code> (kód → zapnutie, vráti 10 záložných kódov), <code>tfa_disable</code> (heslo), <code>tfa_codes</code> (nové záložné kódy, heslo)</td></tr>
    <tr><td>Editory</td><td><code>save_binary</code> (tabuľky, dokumenty, fotky – nová verzia alebo nový súbor, voliteľne <code>extras</code> s grafmi), <code>mkfile</code> (aj prázdny .docx)</td></tr>
    <tr><td>Práca prehliadača</td><td><code>thumb_put</code> (náhľad videa, keď server nemá ffmpeg), <code>text_needed</code> + <code>text_put</code> (text z PDF pre hľadanie, keď nie je pdftotext)</td></tr>
  </tbody>
</table>
<h3>Aplikácie – app.php</h3>
<p><code>info</code> (overenie servera), <code>login</code> (vráti token; pri zapnutom dvojstupňovom overení bez kódu odpovie <b>HTTP 428</b> s <code>need_code</code> a aplikácia pošle prihlásenie znova s <code>code</code>), <code>web</code> (token → session pre WebView), <code>me</code>, <code>notifications</code>, <code>logout</code>,
<code>dav_password</code> / <code>dav_revoke</code> (heslo pre sieťový disk pre zariadenie – jedno na meno zariadenia, nové nahradí staré; Windows ním pripája jednotku),
<code>android</code> a <code>windows</code> (presmerovanie na stále aktuálny súbor vo vydaní <code>aplikacie</code>).
Windows aplikácia posiela User-Agent <code>CloudWindows/&lt;verzia&gt;</code> a web nepoužíva (otvára ho v prehliadači).
Aplikácia posiela token v hlavičke <code>X-Cloud-Token</code> a User-Agent <code>CloudAndroid/&lt;verzia&gt;</code>; WebView nastavuje cookie <code>cloud_app=1</code>
(service worker požiadavky nemajú vlastný User-Agent) – podľa toho <code>is_android_app()</code> ukáže natívne položky menu.</p>
<h3>WebDAV – dav.php</h3>
<p>Adresa <code>https://server/cloud/dav.php</code> (alebo <code>/dav/</code> pri prepise). Overenie Basic: e-mail + heslo pre sieťový disk z <code>dav_passwords</code>.
Podporuje PROPFIND, PROPPATCH, HEAD, GET (Range), PUT, MKCOL, MOVE, COPY, DELETE, LOCK/UNLOCK (pre Windows a macOS).</p>

<?= h2('frontend', 'bi-window', 'Frontend') ?>
<ul>
  <li><code>drive.js</code> – stav (<code>state</code>: view, folder, items, výber, zoradenie), smerovanie cez <code>location.hash</code> (<code>#folder/ID</code>, <code>#recent</code>, <code>#album/ID</code>…), vykresľovanie zoznamu/mriežky (postupne po 300 položkách), zoradenie v prehliadači pre zobrazenia mimo zložky, kontextová ponuka, dialógy, nahrávanie po častiach, náhľad, fotky, klávesové skratky.</li>
  <li>Cache zoznamov je <b>iba v pamäti</b> (<code>lcMem</code>), prednačítanie zložiek pri prejdení myšou.</li>
  <li>Rozloženie zoznam/mriežka sa pamätá pre každé miesto (<code>layouts</code>); podzložky dedia.</li>
  <li><b>Nastavenia vzhľadu a ovládania</b> sú v <code>users.prefs.ui</code> (nie v localStorage): <code>theme</code> (light/dark/auto), <code>accent</code>, <code>density</code>,
    <code>thumbs</code>, <code>anim</code>, <code>bnav</code>, <code>swipe</code>, <code>dblopen</code> (klik vyberie, dvojklik otvorí), <code>infop</code> (panel Podrobnosti otvorený), <code>layout</code>/<code>layouts</code>, <code>sort</code>/<code>dir</code>, <code>psort</code>/<code>pdir</code>/<code>playout</code>,
    <code>colw</code>, <code>side</code>, <code>notif</code>. Server ich čistí v <code>ui_clean()</code> (<code>inc/files.php</code>) a vkladá do stránky ako <code>window.CLOUD_UI</code>
    spolu s atribútmi <code>data-bs-theme</code>, <code>data-accent</code>, <code>data-density</code>, <code>data-thumbs</code>, <code>data-anim</code> na <code>&lt;html&gt;</code> (bez bliknutia).
    V JS <code>CloudUI.get(k, d)</code> / <code>CloudUI.set(k, v)</code> (<code>common.js</code>) – zmeny sa zlučujú a posielajú po 0,8 s cez <code>prefs_save</code> s <code>key=ui</code>
    (posiela sa iba zmenený kľúč, <code>null</code> ho zmaže; pri zatvorení stránky <code>sendBeacon</code>). Staré hodnoty z localStorage sa raz prenesú do účtu (<code>migrated</code>) a vymažú.
    Okno nastavení: <code>cloudAppearance()</code>; farby zvýraznenia sú premenné <code>--c-primary</code>, <code>--c-sel</code>, <code>--c-on-sel</code>, <code>--bs-primary(-rgb)</code> v <code>app.css</code>.</li>
  <li><b>Gestá</b> (<code>drive.js</code>): lasso myšou (<code>mousedown</code> mimo položiek v <code>.app-main</code>), po dlhom podržaní ťahanie prstom
    (<code>dragSel</code>, nepasívny <code>touchmove</code>, automatické posúvanie pri okraji, aplikácii sa vypne obnovenie potiahnutím), potiahnutie riadku
    (<code>.row-item</code>, kontrola práv, <code>toastUndo</code>), priblíženie v náhľade <code>pvZoom()</code> (pointer events, transform na <code>.pv-img img</code>,
    hranice podľa <code>object-fit: contain</code>). Potiahnutie menu v <code>common.js</code> ignoruje riadky okrem ľavého okraja.</li>
  <li><b>Obnovenie nahrávania</b>: klient posiela <code>fkey</code> (zložka|cesta|veľkosť|dátum zmeny), server uloží jeho SHA-1 do <code>uploads.fkey</code> (schéma v23)
    a pri ďalšom <code>upload_init</code> nájde rozpracované nahrávanie sám.</li>
  <li>Pozícia posúvania sa pamätá pre každé miesto iba v pamäti stránky (<code>scrollMem</code>). Pri návrate o úroveň vyššie sa zložka, z ktorej sa prišlo, posunie do viditeľnej časti a blikne (<code>flashLater()</code> / <code>ensureTarget()</code> – kontroluje po každom vykreslení, posúva bez plynulej animácie). Odkaz <code>#folder/ID?ver=FILE</code> otvorí okno Verzie daného súboru.</li>
  <li>Panel hromadných akcií (<code>#selBar</code>) prekryje riadok s cestou, takže sa pri výbere nič neposunie.</li>
  <li><code>sheet.php</code> + <code>lsheet.js</code> + <code>lsheet-io.js</code> – editor tabuliek (Luckysheet) v rámci nad diskom; <code>sheet.js</code> ho otvára a vymieňa si s ním správy (<code>postMessage</code>: <code>ready</code>, <code>saved</code>, <code>close</code>, <code>renamed</code>, <code>action</code> – zdieľať, presunúť, verzie, podrobnosti a aktivita otvorí disk nad editorom).
    <code>lsheet-print.js</code> skladá tlač (strany, mierka, opakované ukotvené riadky, hlavičky a päty) do samostatného rámu. Panel nástrojov dopĺňa tlačidlá vľavo; aby Luckysheet správne počítal tlačidlo „Viac“, <code>tools/patch-luckysheet.py</code> pridáva posun <code>window.LS_TB_OFFSET</code>.
    Ochrana hárka sa ukladá do <code>cloud_sheet_extras</code> a zároveň ako ochrana hárka v .xlsx.</li>
  <li><code>doc.php</code> + <code>ldoc-io.js</code> (prevod .docx ↔ HTML: štýly, zoznamy, tabuľky so zlúčenými bunkami, obrázky s obtekaním, záložky, obsah, hlavičky a päty s poľami PAGE/NUMPAGES, poznámky pod čiarou, komentáre, sledované zmeny, nastavenie strany),
    <code>ldoc.js</code> (jadro: otvorenie, ukladanie, formát, zoznamy, hľadanie, skratky), <code>ldoc-page.js</code> (stránkovanie – úseky sa posúvajú odsadením, dlhé odseky sa delia neviditeľným blokom <code>.gd-lb</code>, riadky tabuliek riadkom <code>tr.gd-pgrow</code>;
    pri tlači sa z nich stanú zlomy strán, takže výtlačok sedí s obrazovkou), <code>ldoc-more.js</code> (komentáre, navrhovanie, tabuľky, obrázky, odkazy) a <code>ldoc-x.js</code> (znaky, kreslenie, grafy cez Chart.js, export .odt/.rtf/.html/.epub/.md).
    Pomôcky editora sa pred uložením odstránia (<code>GD.cleanClone()</code>). Ponuky oboch editorov kreslí <code>gmenu.js</code> (podponuky, <kbd>Alt</kbd>+<kbd>/</kbd> hľadanie, paleta farieb), PHP pomocníci sú v <code>inc/views/gm.php</code>.</li>
  <li><b>Archívy ZIP</b> (<code>inc/files.php</code>, prefix <code>cz_</code> – názvy <code>zip_*</code> obsadzuje staré rozšírenie zip): <code>zip_list</code> (obsah, max. 20 000 položiek),
    <code>zip_entry</code> (GET, jeden súbor), <code>zip_extract</code> (do novej zložky alebo <code>into=here</code>), <code>zip_create</code> (<code>build_zip()</code> → <code>store_file</code>).
    Názvy bez príznaku UTF-8 sa prevádzajú z CP852; cesty s <code>..</code>, <code>__MACOSX</code> a systémové súbory sa vynechajú; pred rozbalením sa skontroluje kvóta a každá položka
    sa kopíruje najviac do veľkosti, ktorú hlási archív (ochrana proti „zip bombám“). Zaheslované archívy sa nerozbaľujú.</li>
  <li><b>Čo zaberá miesto</b>: <code>storage_stats</code> (<code>storage_stats()</code> – súčty podľa druhu, verzie, kôš, duplicity, 25 najväčších súborov, zložky s veľkosťou vrátane podzložiek),
    <code>versions_purge</code> (zmaže staré verzie vlastných súborov). Okno <code>storageDialog()</code> v <code>drive.js</code>, odkaz <code>index.php#storage</code>.</li>
  <li><b>HEIC/HEIF</b>: typ sa rozpozná aj podľa hlavičky <code>ftyp</code> (<code>sniff_heic()</code>, staršie libmagic) a prípony; staré záznamy opraví schéma v24.
    Dátum snímky číta <code>heic_exif()</code> (položka Exif z boxov meta/iinf/iloc, TIFF do <code>exif_read_data</code>). Náhľad robí server, ak Imagick HEIC naozaj otvorí (<code>heic_server()</code> to skúsi na <code>inc/heic-test.heic</code> a výsledok si pamätá 7 dní),
    inak prehliadač: <code>heic.js</code> + <code>heic-worker.js</code> (libheif-js 1.23 vo WebAssembly v <code>assets/vendor/libheif</code>, dekóduje vo Web Workeri) a pošle ho cez <code>thumb_put</code>
    (pri tom server doplní aj dátum snímky). Náhľad, úprava (uloží kópiu .jpg), „Stiahnuť ako JPG“ a zdieľaný odkaz používajú ten istý dekóder; Safari HEIC zobrazí sám.
    Súbory vytvorené v stránke ukladá <code>cloudSaveBlob()</code> – v aplikácii cez <code>CloudAndroid.saveFile</code> do Stiahnutých (WebView odkazy <code>blob:</code> nevie).
    Čo WebView nevie, dopĺňa most <code>CloudAndroid</code> a pomocné funkcie v <code>common.js</code>: <code>cloudPrint(okno)</code> → <code>printHtml</code> (kópia stránky do systémovej tlače, aj Uložiť ako PDF),
    <code>cloudShare()</code> → <code>share</code> (systémové zdieľanie), <code>cloudClipboardText()</code> → <code>clipboardText</code> (vloženie v editoroch),
    hlasové písanie v dokumentoch → <code>voice</code> (rozpoznávanie reči telefónu, výsledok cez <code>window.cloudVoiceText</code> aj vo vnorenom iframe),
    video na celú obrazovku cez <code>onShowCustomView</code>. Nová funkcia webu, ktorá používa API prehliadača, má mať takúto náhradu aj v aplikácii.</li>
  <li><b>Editor obrázkov</b>: <code>imgedit.js</code> (canvas) + knižnica tvarov <code>imgedit-shapes.js</code> (<code>window.IE_SHAPES</code>: každý tvar je funkcia
    <code>(w, h, p) → SVG cesta</code>, kreslí sa cez <code>Path2D</code> aj ako &lt;svg&gt; v ponuke; <code>p</code> = nastaviteľný parameter, <code>a</code> = predvolený pomer strán,
    <code>tb</code> = oblasť textu, <code>eo</code> = výplň evenodd, <code>line</code> = iba obrys). Stav <code>E.s</code> obsahuje aj <code>shapes</code> a <code>mask</code>;
    súradnice sú v pixeloch otočeného obrázka v plnej veľkosti, preto sedia pri orezaní aj zmenšení (<code>overlays()</code>) a pri otočení/zrkadlení sa prepočítajú (<code>xformObjs</code>).
    Náhľad drží upravenú fotku v cache a tvary/masku len dokresľuje. Späť/Znova = zásobník JSON stavov (<code>commit</code>, <code>histGo</code>). Maska s priehľadným okolím uloží PNG.</li>
  <li>Práca na pozadí v prehliadači (<code>bgMedia()</code> v drive.js): ak server nemá ffmpeg, video sa načíta do skrytého <code>&lt;video&gt;</code>, snímka sa nakreslí na canvas a pošle cez <code>thumb_put</code>; ak nemá pdftotext, PDF prečíta pdf.js (<code>assets/vendor/pdfjs</code>) a text pošle cez <code>text_put</code>. Po jednom, iba so stránkou otvorenou.</li>
  <li>Pripnuté zložky: <code>prefs.pins</code> (najviac 20), vykresľuje <code>user_pins()</code> v <code>layout_start.php</code> a <code>renderPins()</code> v drive.js.</li>
  <li><code>common.js</code> – <code>Cloud.api</code>, toasty, potvrdenia, menu účtov, gesto potiahnutia pre menu v mobile.</li>
  <li><code>tour.js</code> – rýchly sprievodca (10 krokov), <code>window.cloudTour()</code>; „Viac nezobrazovať“ uloží <code>prefs.tour = 'done'</code>.</li>
  <li>Texty sú po slovensky priamo v kóde; dizajn podľa Google Disku (premenné <code>--c-*</code> v <code>app.css</code>, tmavý režim cez <code>data-bs-theme</code>).</li>
</ul>

<?= h2('android-dev', 'bi-android2', 'Android aplikácia') ?>
<ul>
  <li><code>ui/MainActivity</code> – WebView s webom, JS most <code>CloudApp</code> (odtlačok pre zamknuté zložky: <code>hasFolderKey, unlockFolder, offerFolderKey, forgetFolderKey</code>; účty; blokovanie potiahnutia na obnovenie), odkazy <code>cloudapp://</code> na natívne obrazovky, otváranie súborov, sťahovanie, kamera. Pri studenom štarte maže HTTP cache WebView.</li>
  <li><code>ui/LoginActivity</code>, <code>Prefs</code> – viac účtov (<code>Prefs.Account</code>), kľúče zložiek <code>fk_&lt;účet&gt;_&lt;id&gt;</code> v Keystore.</li>
  <li><code>sync/</code> – <code>SyncEngine</code> (sledované zložky, jednosmerne telefón → Cloud), <code>SyncDb</code> (databáza pre každý účet), <code>UploadService</code>/<code>UploadQueue</code> (nahrávanie na pozadí po častiach), <code>NotifPoller</code>, <code>WatchdogWorker</code>, <code>BootReceiver</code>, <code>SyncWidget</code>.</li>
  <li><code>ui/ShareActivity</code> – „Zdieľať → Cloud“ z iných aplikácií; <code>ui/PdfActivity</code>, <code>ZoomImageView</code> – vstavaný náhľad.</li>
  <li><code>update/Updater</code> – kontrola vydaní na GitHube a inštalácia APK.</li>
  <li>Verzia: <code>MAJOR.MINOR</code> v <code>android/version.properties</code>, tretie číslo je poradové číslo zostavenia v GitHub Actions (<code>BUILD_NUMBER</code>); zostavenie a podpis robí workflow <code>android.yml</code>.</li>
</ul>

<?= h2('windows-dev', 'bi-windows', 'Windows aplikácia') ?>
<p>Priečinok <code>windows/</code>: C# .NET 8 WinForms + <b>WebView2</b>, jeden samostatný <code>Cloud.exe</code> (self-contained, single-file).
Je to <b>klient v lište</b> ako Disk Google pre počítač – bez webového rozhrania v okne; web sa otvára v prehliadači.
Používa to isté API ako Android (<code>app.php</code> + <code>api.php</code> s hlavičkou <code>X-Cloud-Token</code>, User-Agent <code>CloudWindows/&lt;verzia&gt;</code>).</p>
<p><b>Zamknuté zložky v aplikáciách:</b> aplikácia s tokenom nemá reláciu (cookies), preto <code>folder_unlock</code> pri požiadavke s <code>X-Cloud-Token</code> vráti aj
<code>ticket</code> (<code>id.exp.podpis</code>, HMAC z hlavného kľúča a hesla zložky). Aplikácia ho posiela v hlavičke <code>X-Cloud-Unlock</code> (viac lístkov oddelených čiarkou);
platí 30 min (<i>vždy</i>), 12 h (<i>po zatvorení</i>) alebo 30 dní (<i>po odhlásení</i>) a zmenou hesla zložky prestane platiť. Zlé heslá sa pri tokene počítajú
v <code>login_attempts</code> (IP + <code>lock:&lt;id&gt;</code>, 5 za 10 min). Odpoveď s <code>locked: {id, name}</code> Windows aplikácia rieši cez <code>Api.WithUnlock</code> – opýta sa na heslo a požiadavku zopakuje.</p>
<ul>
  <li><b>Rozhranie</b> – HTML/JS v <code>windows/Ui</code> (vložené do .exe, rozbalí sa do <code>%LOCALAPPDATA%\Cloud\ui\&lt;verzia&gt;</code>, virtuálny host <code>https://app.cloud</code>):
    <code>app.html?view=panel|prefs|login</code> a <code>canvas.html</code>. Hostiteľ posiela <code>state</code> (účet, úložisko, stav synchronizácie, aktivita, upozornenia, zložky, nastavenia, denník),
    stránka posiela príkazy (<code>set, pair-save, pair-remove, pair-toggle, pick-folder, folders, mkdir, upload-start, login, switch-account, logout, open-web, open-local…</code>).
    Test bez Windows: <code>tests/win-ui.mjs</code> (simulovaný hostiteľ) a <code>tests/win-canvas.mjs</code>.</li>
  <li><code>TrayApp</code> – ikona so stavom (odznak), <code>PanelForm</code> bez rámu pri hodinách (zavrie sa po kliknutí mimo), predvoľby a prihlásenie ako <code>UiForm</code>, fronta ručného nahrávania, upozornenia a úložisko každú minútu (<code>api.php?action=notifications</code>, <code>app.php?action=me</code>).</li>
  <li><code>Activity</code> – čo sa nahráva (priebeh) a posledných 100 nahratých súborov (<code>activity.json</code>).</li>
  <li><code>Program</code> – jedna inštancia (mutex + named pipe pre „Odoslať do“), prvé spustenie sa skopíruje do <code>%LOCALAPPDATA%\Programs\Cloud</code> (<code>Installer</code>: ponuka Štart, Odoslať do, spúšťanie po prihlásení, odinštalovanie v HKCU). Argumenty: <code>--upload súbory</code>, <code>--canvas</code>, <code>--minimized</code>, <code>--uninstall</code>, <code>--selftest</code>.</li>
  <li><code>Core</code> – nastavenia v <code>%APPDATA%\Cloud\settings.json</code>, tokeny šifrované <b>DPAPI</b>; <code>Api</code> – nahrávanie po častiach s pokračovaním, <code>Trust</code> = pripnutie SHA-256 odtlačku certifikátu s vlastným podpisom.</li>
  <li><code>SyncEngine</code> – <code>FileSystemWatcher</code> + pravidelná kontrola; stav súborov v JSON; nahratie až po <code>Seen + oneskorenie</code>, zmena odpočet resetuje; 5 pokusov; meraná sieť cez <code>NetworkInformation</code>.</li>
  <li><code>ScreenshotWatcher</code> – <code>AddClipboardFormatListener</code> + hook klávesnice (PrtScn, Win+Shift+S) alebo vlastník schránky (Nástroj na vystrihovanie, ShareX…), sledovanie zložky Screenshots; <code>CanvasForm</code> – plátno.</li>
  <li><code>Drive</code> – Cloud ako jednotka (napr. G:): heslo z <code>app.php?action=dav_password</code>, <code>net use X: https://server/dav.php /persistent:no</code> (pripája sa pri každom štarte, heslo v DPAPI),
    názov „Cloud“ cez <code>MountPoints2\##host@SSL#DavWWWRoot#…\_LabelFromReg</code>; chyby <code>net use</code> (67 WebClient, 53/5 http…) preložené do zrozumiteľnej vety.</li>
  <li><code>Snip</code> + <code>Hotkey</code> – výrez obrazovky: <code>RegisterHotKey</code> (predvolene Ctrl+Shift+X), snímka každého monitora a okno cez celý monitor na výber oblasti; výsledok ide na plátno.</li>
  <li><code>Updater</code> – vydania <code>windows-vX.Y.Z</code> so súborom <code>cloud-windows-X.Y.Z.exe</code>; výmena .exe po ukončení cez pomocný <code>.cmd</code>.</li>
  <li>Verzia: <code>MAJOR.MINOR</code> v <code>windows/version.properties</code> + číslo behu workflow <code>windows.yml</code>. Workflow otestuje rozhranie a plátno v Chromiu, zostaví .exe a spustí <code>Cloud.exe --selftest</code> proti serveru na Windows (prihlásenie, oneskorená synchronizácia, Kôš po nahratí, nahrávanie po častiach, aktivita, upozornenia, plátno, schránka, zložka Snímky obrazovky, panel a predvoľby); snímky okien ukladá do vetvy <code>win-screens</code>. Stiahnutie z webu: <code>app.php?action=windows</code>.</li>
</ul>

<?= h2('procesy', 'bi-gear-wide-connected', 'Úlohy na pozadí') ?>
<ul>
  <li><b>Denná údržba</b> (<code>housekeeping()</code>, prvá požiadavka dňa): vysypanie koša po N dňoch, upozornenie 3 dni vopred, staré nahrávania a dočasné súbory, štatistika, kontrola nových verzií servera.</li>
  <li><b>Záloha</b> (<code>backup_tick()</code>, najviac raz za 10 minút): v nastavenú hodinu databáza, potom postupne súbory; zámok <code>backup_running</code> zabráni súbehu.</li>
  <li><b>Limit hostingu a mesačný report</b> (<code>admin_tick()</code> v <code>inc/report.php</code>): kontrola zaplnenia raz za hodinu, report 1. deň v mesiaci.</li>
  <li><b>Kôš</b> (<code>trash_tick()</code> v dennej údržbe): pre každého používateľa podľa jeho doby (<code>user_trash_days()</code>), upozornenie 3 dni vopred.</li>
  <li><b>Staré verzie</b> (<code>expire_versions()</code>, najviac raz za 10 minút a pri dennej údržbe): podľa <code>prefs.version_days</code> zmaže verzie staršie ako nastavená doba (od <code>versioned_at</code>). Vopred pošle jedno súhrnné upozornenie (<code>warn_versions()</code>): pri dobe od 7 dní 72 h, pri 2–6 dňoch 24 h, pri 1 dni 6 h vopred; každá verzia sa ohlási iba raz.</li>
  <li><b>E-mailové súhrny</b> (<code>send_due_digests()</code>, najviac raz za 10 minút pri návšteve webu): každý používateľ má v <code>prefs.digest</code> frekvenciu (daily / weekly / biweekly / monthly / off), deň v týždni, deň v mesiaci a hodinu; <code>digest_slot()</code> vypočíta posledný termín, <code>prefs.digest_last</code> zabráni dvojitému odoslaniu.</li>
  <li><b>Úlohy po odpovedi</b> – <code>defer_task()</code> spustí kód až po odoslaní odpovede (miniatúry, index obsahu), aby používateľ nečakal.</li>
</ul>
<div class="note">Ak web nikto nenavštívi, úlohy sa spustia pri najbližšej návšteve. Pre presný čas súhrnov môžeš pridať cron: <code>*/10 * * * * curl -s https://server/cloud/login.php &gt;/dev/null</code>.</div>

<?= h2('testy', 'bi-check2-circle', 'Testy a vydania') ?>
<ul>
  <li><b>tests.yml</b> – pri každom pushi: end-to-end testy na PHP 8.3 + MySQL 8.4, na PHP 8.2 + MariaDB 10.11 (ako Raspberry Pi), na <b>Windows</b> (PHP 8.3 + MySQL 8.4), snímky obrazovky v Playwright (mobil, veľký mobil, počítač) a Android lint. Snímky sa ukladajú do vetvy <code>screens</code>.</li>
  <li><b>Snímky príručky</b> – <code>help-demo.php</code> pripraví ukážkovú používateľku a <code>help-shots.mjs</code> nafotí obrazovky do <code>screens/help/</code>; tie sa (zmenšené do JPEG) kopírujú do <code>server/assets/help/</code>. Výrezy pre rýchly sprievodcu (<code>tour-0…10.jpg</code>) vytvorí <code>python3 tools/tour-images.py &lt;priečinok so snímkami&gt;</code>.</li>
  <li><b>Test webu</b> – <code>tests/selftest.mjs</code> spustí v CI celý <a href="#test-webu">Test webu</a> z administrácie; funkčné a bezpečnostné kategórie (prihlásenie, útoky, súbory, zdieľanie, aplikácie, stránky) nesmú mať chybu.</li>
  <li><b>server.yml</b> – keď sa zmení <code>server/VERSION</code>, vytvorí vydanie <code>server-vX.Y.Z</code> s balíkom ZIP.</li>
  <li><b>android.yml</b> – zostaví podpísané APK a vydanie <code>android-vX.Y.Z</code>.</li>
  <li><b>windows.yml</b> – test plátna, zostavenie <code>Cloud.exe</code>, samotest proti serveru na Windows a vydanie <code>windows-vX.Y.Z</code>.</li>
  <li><b>Stále aktuálne odkazy</b> – <code>tools/publish-downloads.sh</code> (volá ho android.yml aj windows.yml) nahrá nový súbor do vydania s pevnou značkou <code>aplikacie</code>
    a prepíše jeho popis s aktuálnymi verziami: <code>releases/download/aplikacie/cloud-android.apk</code>, <code>…/cloud-windows.exe</code>, stránka <code>releases/tag/aplikacie</code>.</li>
</ul>
<h3>Ako vydať novú verziu</h3>
<ol class="steps">
  <li>Urob zmeny, doplň testy do <code>tests/e2e.php</code> alebo <code>tests/screens.mjs</code>.</li>
  <li>Zvýš <code>server/VERSION</code> (číslo verzie aplikácie sa zvyšuje samo pri každom zostavení; <code>MAJOR.MINOR</code> meníš v <code>android/version.properties</code>).</li>
  <li>Push na <code>main</code> – po zelených testoch vznikne vydanie a servery ho ponúknu v Administrácii.</li>
</ol>

<?= h2('zalohy', 'bi-hdd-stack', 'Zálohy a obnova') ?>
<?= fig('a-zalohy', 'Administrácia → Zálohy: nočná záloha databázy a súborov na vzdialený disk.') ?>
<h3>Automatická záloha (Administrácia → Zálohy)</h3>
<ul>
  <li><b>Databáza</b> sa každú noc (od zvolenej hodiny, pri prvej návšteve webu) vyexportuje priamo cez PHP – netreba <code>mysqldump</code> ani <code>exec</code>, funguje aj na hostingu.
    Súbor <code>cloud-db-RRRR-MM-DD-HHMM.sql.gz.enc</code> je zašifrovaný <b>heslom zálohy</b> (AES-256-GCM po 1 MB, kľúč z hesla cez PBKDF2, 200 000 opakovaní). Uchová sa posledných N záloh.</li>
  <li><b>Kam:</b> na <b>vzdialený disk cez WebDAV</b> (odporúčané) – napr. Cloud na Raspberry Pi (<code>https://…/cloud/dav.php/Zálohy</code> + e-mail + heslo pre sieťový disk z Môj účet),
    Nextcloud alebo NAS. Vznikne priečinok <code>cloud-zaloha/databaza</code> a <code>cloud-zaloha/subory/&lt;id používateľa&gt;/</code>. Druhá možnosť je iba tento server (<code>storage/backups/db</code>) – ochráni pred chybou, nie pred pádom servera.</li>
  <li><b>Súbory</b> (voliteľne) sa kopírujú postupne – iba tie, ktoré na vzdialenom disku ešte nie sú (tabuľka <code>cloud_backup_files</code>), najviac ~2 minúty pri každom spustení (každých 10 minút), takže prvá veľká záloha prebehne za niekoľko hodín bez spomalenia webu.
    Súbory sa kopírujú tak, ako sú na disku – pri zapnutom šifrovaní ostanú zašifrované kľúčom servera.</li>
  <li><b>Zálohovať teraz</b> spustí zálohu hneď, <b>Otestovať pripojenie</b> vytvorí a zmaže skúšobný súbor. Keď záloha zlyhá, administrátori dostanú upozornenie (raz za deň).</li>
</ul>
<div class="warn"><b>Heslo zálohy a kľúč šifrovania si ulož mimo servera</b> (správca hesiel, papier). Bez hesla sa databáza neobnoví, bez kľúča (Údržba → Stiahnuť kľúč) sa neotvoria zašifrované súbory.</div>
<h3>Obnova</h3>
<ol class="steps">
  <li>Nainštaluj Cloud na nový server (rovnaká alebo novšia verzia), vráť <code>config.php</code> a kľúč (<code>secret.key.php</code> alebo <code>encryption_key</code>).</li>
  <li>Rozšifruj zálohu databázy: v Administrácii → Zálohy pri zálohe zadaj heslo a <b>Stiahnuť</b> (dostaneš <code>.sql.gz</code>), alebo z príkazového riadka:
    <pre>php tools/backup-decrypt.php cloud-db-2026-11-21-0300.sql.gz.enc</pre></li>
  <li>Importuj ju: phpMyAdmin → Import (súbor .sql.gz), alebo <code>gunzip -c cloud-db-….sql.gz | mysql -u cloud -p cloud</code>.</li>
  <li>Skopíruj súbory z <code>cloud-zaloha/subory/&lt;id&gt;/</code> do <code>storage_path/files/&lt;id&gt;/</code> (napr. cez sieťový disk alebo <code>rclone</code>).</li>
  <li>V <b>Údržbe</b> spusti <b>Kontrolu integrity</b> – overí, že všetky súbory sedia. Miniatúry sa vytvoria znova samé.</li>
</ol>
<h3>Ručná záloha (server s príkazovým riadkom)</h3>
<p><code>mysqldump --single-transaction cloud &gt; cloud.sql</code> (v Dockeri <code>docker exec &lt;db-kontajner&gt; mariadb-dump …</code>), celý <code>storage_path</code>, <code>config.php</code> a kľúč šifrovania.</p>

<?= h2('riesenie', 'bi-tools', 'Riešenie problémov') ?>
<table class="table table-sm">
  <thead><tr><th>Problém</th><th>Riešenie</th></tr></thead>
  <tbody>
    <tr><td>Miniatúry videí / hľadanie v PDF nefungujú</td><td>Prehľad → Beží na → Programy ukáže, čo chýba a ako to doinštalovať (pre Docker, Linux aj Windows).</td></tr>
    <tr><td>„Úložisko sa dá stiahnuť cez web“</td><td>Apache: <code>AllowOverride All</code>; IIS: <code>web.config</code>; nginx: pravidlá vyššie; najlepšie úložisko mimo webového priečinka.</td></tr>
    <tr><td>Nahrávanie veľkých súborov padá</td><td>Skontroluj <code>upload_max_filesize</code>, <code>post_max_size</code> (stačí na jednu časť – aplikácia nahráva po častiach), limit webového servera (nginx <code>client_max_body_size</code>, IIS <code>maxAllowedContentLength</code>).</td></tr>
    <tr><td>Nechodia e-maily</td><td>Administrácia → E-mail: test; skontroluj port/šifrovanie (587 STARTTLS / 465 SSL) a heslo aplikácie u poskytovateľa.</td></tr>
    <tr><td>Pomalý server</td><td>Zapni OPcache, úložisko na SSD/USB namiesto SD karty, PHP 8.2+. Prehľad → Ako zrýchliť server.</td></tr>
    <tr><td>Aktualizácia zlyhala</td><td>Priečinok aplikácie musí byť zapisovateľný pre PHP. Záloha je v <code>storage/backups</code>.</td></tr>
    <tr><td>Aplikácia sa nepripojí</td><td>Na telefóne Server → Otestovať; pri vlastnom certifikáte potvrď jeho odtlačok; skontroluj, že <code>app_url</code>/verejná adresa sedí.</td></tr>
  </tbody>
</table>
