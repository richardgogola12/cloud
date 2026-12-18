<?php
/* ------------------------------------------------------------------
 *  Test webu (Administrácia → Test)
 *  - kontroly na serveri (PHP, databáza, úložisko, konfigurácia, bezpečnosť)
 *  - dočasné testovacie účty pre testy z prehliadača (skutočné HTTP požiadavky
 *    cez API, verejné odkazy, WebDAV) – po teste sa všetko zmaže
 *  Testovacie účty: selftest-<beh>-<písmeno>@cloud-selftest.invalid
 *  (doména .invalid neexistuje – e-maily sa na ne neposielajú)
 * ------------------------------------------------------------------ */

const SELFTEST_DOMAIN = 'cloud-selftest.invalid';

function st_r(string $cat, string $id, string $name, string $s, string $d = '', string $fix = ''): array {
    return ['cat' => $cat, 'id' => $id, 'name' => $name, 's' => $s, 'd' => $d, 'fix' => $fix];
}
function st_ini_bytes(string $v): int {
    $v = trim($v); if ($v === '' || $v === '-1') return -1;
    $n = (float)$v; $u = strtolower(substr($v, -1));
    return (int)($n * match ($u) { 'g' => 1073741824, 'm' => 1048576, 'k' => 1024, default => 1 });
}
function st_perm_world(string $path): ?int {
    if (is_windows() || !file_exists($path)) return null;
    return @fileperms($path) & 0007;
}

/** Kontroly, ktoré sa dajú spraviť priamo na serveri. */
function selftest_env(): array {
    $out = [];
    $add = function (...$a) use (&$out) { $out[] = st_r(...$a); };

    /* ---------- Server a PHP ---------- */
    $C = 'server';
    $v = PHP_VERSION;
    if (version_compare($v, '8.1', '<')) $add($C, 'php_ver', 'Verzia PHP', 'fail', "PHP $v – aplikácia potrebuje aspoň 8.1.", 'Aktualizuj PHP na 8.2 alebo novšie.');
    elseif (version_compare($v, '8.2', '<')) $add($C, 'php_ver', 'Verzia PHP', 'warn', "PHP $v – už nedostáva bezpečnostné opravy.", 'Odporúčam PHP 8.2 alebo novšie.');
    else $add($C, 'php_ver', 'Verzia PHP', 'ok', "PHP $v · " . php_mode_label() . ' · ' . web_server_label());
    $ext = ['pdo_mysql' => 'databáza', 'openssl' => 'šifrovanie', 'fileinfo' => 'rozpoznanie typu súborov', 'mbstring' => 'diakritika', 'gd' => 'miniatúry', 'zip' => 'ZIP archívy', 'curl' => 'zálohy, aktualizácie'];
    $miss = array_keys(array_filter($ext, fn($k) => !extension_loaded($k), ARRAY_FILTER_USE_KEY));
    $add($C, 'php_ext', 'Rozšírenia PHP', $miss ? (array_intersect($miss, ['pdo_mysql', 'openssl', 'fileinfo', 'mbstring']) ? 'fail' : 'warn') : 'ok',
        $miss ? 'Chýba: ' . implode(', ', array_map(fn($k) => "$k ({$ext[$k]})", $miss)) : 'Všetky potrebné rozšírenia sú zapnuté (' . implode(', ', array_keys($ext)) . ').',
        $miss ? 'Nainštaluj chýbajúce rozšírenia, napr. <code>sudo apt install php-' . implode(' php-', array_map(fn($k) => str_replace('pdo_', '', $k), $miss)) . '</code>, a reštartuj web server.' : '');
    $opt = array_filter(['exif' => 'dátum odfotenia', 'imagick' => 'fotky HEIC na serveri', 'intl' => 'triedenie podľa abecedy', 'sodium' => 'rýchlejšie šifrovanie'], fn($k) => !extension_loaded($k), ARRAY_FILTER_USE_KEY);
    $add($C, 'php_ext_opt', 'Voliteľné rozšírenia PHP', $opt ? 'info' : 'ok', $opt ? 'Nie sú zapnuté: ' . implode(', ', array_map(fn($k, $d) => "$k ($d)", array_keys($opt), $opt)) . '. Aplikácia funguje aj bez nich.' : 'Všetky voliteľné rozšírenia sú zapnuté.');
    $de = filter_var(ini_get('display_errors'), FILTER_VALIDATE_BOOLEAN);
    $add($C, 'display_errors', 'Chyby PHP sa nezobrazujú návštevníkom', $de ? 'fail' : 'ok',
        $de ? 'display_errors je zapnuté – chybové hlásenia môžu prezradiť cesty na serveri a časti kódu.' : 'display_errors je vypnuté.',
        $de ? 'V php.ini (alebo .user.ini) nastav <code>display_errors = Off</code> a <code>log_errors = On</code>.' : '');
    $add($C, 'log_errors', 'Chyby PHP sa zapisujú do logu', filter_var(ini_get('log_errors'), FILTER_VALIDATE_BOOLEAN) ? 'ok' : 'warn',
        'log_errors = ' . (ini_get('log_errors') ?: 'Off') . (ini_get('error_log') ? ' · ' . basename((string)ini_get('error_log')) : ''), 'Nastav <code>log_errors = On</code>, aby sa dali chyby dohľadať.');
    $ex = filter_var(ini_get('expose_php'), FILTER_VALIDATE_BOOLEAN);
    $add($C, 'expose_php', 'Verzia PHP sa neprezrádza', $ex ? 'warn' : 'ok', $ex ? 'expose_php je zapnuté – server posiela hlavičku X-Powered-By s verziou PHP.' : 'expose_php je vypnuté.', $ex ? 'V php.ini nastav <code>expose_php = Off</code>.' : '');
    $aui = filter_var(ini_get('allow_url_include'), FILTER_VALIDATE_BOOLEAN);
    $add($C, 'allow_url_include', 'Vkladanie kódu z internetu je vypnuté', $aui ? 'fail' : 'ok', 'allow_url_include = ' . ($aui ? 'On' : 'Off'), $aui ? 'V php.ini nastav <code>allow_url_include = Off</code>.' : '');
    $up = st_ini_bytes((string)ini_get('upload_max_filesize')); $post = st_ini_bytes((string)ini_get('post_max_size')); $ch = chunk_size();
    $add($C, 'upload_limits', 'Limity nahrávania', ($up >= 0 && $up < $ch) || ($post >= 0 && $post < $ch) ? 'fail' : 'ok',
        'upload_max_filesize ' . ini_get('upload_max_filesize') . ', post_max_size ' . ini_get('post_max_size') . ' · aplikácia posiela súbory po ' . format_bytes($ch) . ' (veľké súbory teda nahrá aj tak)',
        'Zvýš upload_max_filesize a post_max_size aspoň na ' . format_bytes($ch) . '.');
    $mem = st_ini_bytes((string)ini_get('memory_limit'));
    $add($C, 'memory_limit', 'Pamäť pre PHP', $mem >= 0 && $mem < 128 * 1048576 ? 'warn' : 'ok', 'memory_limit ' . ini_get('memory_limit'), 'Pre miniatúry veľkých fotiek nastav aspoň <code>memory_limit = 256M</code>.');
    $op = function_exists('opcache_get_status') ? @opcache_get_status(false) : false;
    $add($C, 'opcache', 'OPcache (rýchlosť PHP)', is_array($op) && !empty($op['opcache_enabled']) ? 'ok' : 'warn', is_array($op) && !empty($op['opcache_enabled']) ? 'Zapnuté.' : 'Vypnuté – každá stránka sa spracúva pomalšie.', 'Zapni <code>opcache.enable=1</code> v php.ini.');
    $tz = date_default_timezone_get();
    $add($C, 'timezone', 'Časové pásmo', 'ok', $tz . ' · ' . date('d.m.Y H:i'));
    $add($C, 'tools', 'Nástroje (videá, HEIC, PDF)', ffmpeg_bin() ? 'ok' : 'info',
        implode(' · ', ['ffmpeg ' . (ffmpeg_bin() ? 'áno' : 'nie – náhľady videí robí prehliadač'), 'HEIC na serveri ' . (heic_server() ? 'áno' : 'nie – fotky z iPhonu prevádza prehliadač'), 'pdftotext ' . (ffmpeg_bin('pdftotext') ? 'áno' : 'nie')]));
    $gdx = [];
    foreach (['imagecreatefromjpeg' => 'JPEG', 'imagecreatefrompng' => 'PNG', 'imagecreatefromwebp' => 'WebP', 'imagecreatefromgif' => 'GIF'] as $fn => $l) if (function_exists($fn)) $gdx[] = $l;
    $add($C, 'gd_formats', 'Miniatúry obrázkov (GD)', count($gdx) >= 3 ? 'ok' : 'warn', $gdx ? 'Podporované: ' . implode(', ', $gdx) : 'GD nie je k dispozícii.', 'Nainštaluj php-gd s podporou JPEG, PNG a WebP.');

    /* ---------- Databáza ---------- */
    $C = 'db';
    try {
        $t0 = microtime(true); $dbv = (string)db()->query('SELECT VERSION()')->fetchColumn(); $ms = (microtime(true) - $t0) * 1000;
        $maria = stripos($dbv, 'mariadb') !== false; $num = preg_replace('/[^0-9.].*$/', '', $dbv);
        $old = $maria ? version_compare($num, '10.3', '<') : version_compare($num, '5.7', '<');
        $add($C, 'db_conn', 'Pripojenie k databáze', $old ? 'warn' : 'ok', ($maria ? 'MariaDB ' : 'MySQL ') . $num . ' · odozva ' . round($ms, 1) . ' ms', $old ? 'Databáza je zastaraná – aktualizuj ju.' : '');
        $sv = (int)setting('schema_version', '0');
        $add($C, 'db_schema', 'Štruktúra databázy je aktuálna', $sv >= SCHEMA_VERSION ? 'ok' : 'fail', "verzia $sv / očakávaná " . SCHEMA_VERSION, 'Otvor ľubovoľnú stránku – migrácia sa spustí sama; ak to nepomôže, pozri záznam chýb PHP.');
        $tbl = q("SELECT table_name n, engine e, table_collation c FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name LIKE ?", [str_replace('_', '\\_', P) . '%'])->fetchAll();
        $names = array_map(fn($r) => strtolower($r['n'] ?? $r['N'] ?? ''), $tbl);
        $need = ['users', 'folders', 'files', 'file_versions', 'shares', 'user_shares', 'sessions', 'tokens', 'uploads', 'settings', 'log', 'login_attempts', 'app_tokens', 'notifications', 'tags', 'item_tags', 'dav_passwords', 'activity'];
        $missT = array_values(array_filter($need, fn($t) => !in_array(P . $t, $names, true)));
        $add($C, 'db_tables', 'Všetky tabuľky existujú', $missT ? 'fail' : 'ok', $missT ? 'Chýba: ' . implode(', ', $missT) : count($tbl) . ' tabuliek', 'Spusti znova migráciu (otvor ľubovoľnú stránku) alebo obnov databázu zo zálohy.');
        $notInno = array_filter($tbl, fn($r) => strcasecmp((string)($r['e'] ?? $r['E'] ?? ''), 'InnoDB') !== 0);
        $add($C, 'db_engine', 'Tabuľky používajú InnoDB', $notInno ? 'warn' : 'ok', $notInno ? 'Iný typ: ' . implode(', ', array_map(fn($r) => $r['n'] ?? $r['N'], $notInno)) : 'InnoDB (transakcie, cudzie kľúče).', 'Preveď tabuľky: <code>ALTER TABLE … ENGINE=InnoDB</code>.');
        $notUtf = array_filter($tbl, fn($r) => !str_starts_with((string)($r['c'] ?? $r['C'] ?? ''), 'utf8mb4'));
        $add($C, 'db_charset', 'Kódovanie utf8mb4 (diakritika, emoji)', $notUtf ? 'warn' : 'ok', $notUtf ? 'Iné kódovanie: ' . implode(', ', array_map(fn($r) => $r['n'] ?? $r['N'], $notUtf)) : 'Všetky tabuľky sú v utf8mb4.', 'Preveď tabuľky na utf8mb4_unicode_ci.');
        $dbNow = strtotime((string)db()->query('SELECT NOW()')->fetchColumn()); $diff = abs($dbNow - time());
        $add($C, 'db_time', 'Čas databázy sa zhoduje s PHP', $diff > 120 ? 'warn' : 'ok', $diff > 120 ? 'Rozdiel ' . round($diff / 60) . ' min – dátumy (zdieľanie, kôš, verzie) môžu byť posunuté.' : 'Rozdiel ' . $diff . ' s.', 'Zjednoť časové pásmo MySQL a PHP (timezone v config.php).');
        $bad = (int)q("SELECT COUNT(*) FROM " . P . "users WHERE password NOT LIKE '$2y$%' AND password NOT LIKE '\$argon2%'")->fetchColumn();
        $add($C, 'db_hash', 'Heslá sú uložené bezpečne (bcrypt/argon2)', $bad ? 'fail' : 'ok', $bad ? "$bad účtov má heslo v neznámom alebo slabom formáte." : 'Žiadne heslo nie je uložené čitateľne.', 'Týmto používateľom nastav nové heslo v Používateľoch.');
        $orph = (int)q('SELECT COUNT(*) FROM ' . P . 'files f LEFT JOIN ' . P . 'users u ON u.id = f.user_id WHERE u.id IS NULL')->fetchColumn();
        $add($C, 'db_orphans', 'Súbory bez vlastníka', $orph ? 'warn' : 'ok', $orph ? "$orph záznamov súborov patrí neexistujúcemu účtu." : 'Žiadne.', 'Spusti Údržba → Kontrola integrity.');
    } catch (Throwable $e) {
        $add($C, 'db_conn', 'Pripojenie k databáze', 'fail', 'Chyba: ' . $e->getMessage(), 'Skontroluj údaje k databáze v config.php.');
    }

    /* ---------- Úložisko ---------- */
    $C = 'storage';
    $sp = (string)cfg('storage_path');
    $w = is_dir($sp) && is_writable($sp);
    $add($C, 'st_write', 'Úložisko existuje a dá sa doň zapisovať', $w ? 'ok' : 'fail', $w ? 'Priečinok úložiska je zapisovateľný.' : 'Do priečinka úložiska sa nedá zapisovať.', 'Nastav vlastníka priečinka na používateľa web servera (napr. <code>sudo chown -R www-data storage</code>).');
    $tmpOk = false;
    try { $t = tmp_file(); $tmpOk = @file_put_contents($t, 'x') === 1; @unlink($t); } catch (Throwable $e) {}
    $add($C, 'st_tmp', 'Dočasné súbory', $tmpOk ? 'ok' : 'fail', $tmpOk ? 'Zápis dočasného súboru funguje.' : 'Dočasný súbor sa nedá vytvoriť.', 'Skontroluj práva priečinka storage/tmp.');
    $free = @disk_free_space($sp); $tot = @disk_total_space($sp);
    if ($free !== false && $tot) {
        $pct = $free / $tot * 100;
        $add($C, 'st_free', 'Voľné miesto na disku', $free < 1073741824 || $pct < 5 ? 'fail' : ($free < 5368709120 || $pct < 10 ? 'warn' : 'ok'), format_bytes($free) . ' voľných z ' . format_bytes($tot) . ' (' . round($pct) . ' %)', 'Uvoľni miesto (Údržba → Nepoužívané súbory, vysypanie košov) alebo zväčši disk.');
    }
    $prot = storage_protection();
    $add($C, 'st_protect', 'Úložisko nie je prístupné cez web', ['success' => 'ok', 'warning' => 'warn', 'danger' => 'fail'][$prot['level']] ?? 'warn', strip_tags($prot['text']), $prot['level'] === 'success' ? '' : storage_fix_hint());
    $enc = crypto_enabled();
    $plain = 0; try { $plain = (int)q('SELECT COUNT(*) FROM ' . P . 'files WHERE enc_key IS NULL')->fetchColumn(); } catch (Throwable $e) {}
    $add($C, 'st_crypto', 'Šifrovanie súborov na disku', $enc ? ($plain ? 'warn' : 'ok') : 'warn', $enc ? ($plain ? "Zapnuté, ale $plain starších súborov ešte nie je zašifrovaných." : 'Zapnuté, všetky súbory sú zašifrované.') : 'Vypnuté – kto má prístup k disku servera, súbory prečíta.', 'Údržba → Šifrovanie súborov.');
    try {
        $kf = crypto_master_file();
        if ((string)cfg('encryption_key', '') === '' && is_file($kf)) {
            $wp = st_perm_world($kf);
            $add($C, 'st_keyfile', 'Hlavný kľúč nie je čitateľný pre iných', $wp ? 'warn' : 'ok', $wp ? 'Súbor s kľúčom môžu čítať aj iní používatelia servera.' : 'Práva súboru s kľúčom sú v poriadku.', 'Nastav <code>chmod 600</code> na súbor s kľúčom.');
        }
    } catch (Throwable $e) {}
    $cfgW = st_perm_world(APP_ROOT . '/config.php');
    if ($cfgW !== null) $add($C, 'st_config_perm', 'config.php nie je zapisovateľný pre všetkých', ($cfgW & 2) ? 'fail' : (($cfgW & 4) ? 'warn' : 'ok'),
        ($cfgW & 2) ? 'Ktokoľvek na serveri môže prepísať config.php.' : (($cfgW & 4) ? 'config.php (heslo k databáze) môžu čítať všetci používatelia servera.' : 'Práva sú v poriadku.'), 'Nastav <code>chmod 640 config.php</code> (vlastník web server).');
    $sess = rtrim($sp, '/\\') . '/sessions';
    if (is_dir($sess)) { $sw = st_perm_world($sess); $add($C, 'st_sessions', 'Relácie sú uložené oddelene od iných webov', $sw ? 'warn' : 'ok', $sw ? 'Priečinok relácií je prístupný iným používateľom servera.' : 'Vlastný priečinok relácií s obmedzenými právami.', 'Nastav <code>chmod 700</code> na storage/sessions.'); }
    $li = setting('last_integrity', '');
    $add($C, 'st_integrity', 'Kontrola integrity súborov', $li ? 'ok' : 'info', $li ? 'Posledná: ' . $li : 'Ešte nebola spustená.', 'Údržba → Rýchla kontrola.');

    /* ---------- Bezpečnosť: konfigurácia ---------- */
    $C = 'secconf';
    $https = is_https();
    $host = strtolower((string)($_SERVER['HTTP_HOST'] ?? ''));
    $local = (bool)preg_match('/^(localhost|127\.|10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.|\[::1\])/', $host);
    $add($C, 'https', 'Pripojenie cez HTTPS', $https ? 'ok' : ($local ? 'warn' : 'fail'), $https ? 'Web je otvorený cez HTTPS.' : ($local ? 'Web je otvorený cez HTTP v domácej sieti.' : 'Web je otvorený cez nešifrované HTTP – heslá a súbory idú sieťou čitateľne.'),
        $https ? '' : 'Zapni HTTPS (napr. Let\'s Encrypt: <code>sudo certbot --apache</code>) a otvoraj web cez https://.');
    $cp = session_get_cookie_params();
    $add($C, 'cookie_flags', 'Prihlasovacia cookie (HttpOnly, SameSite, Secure)', !$cp['httponly'] ? 'fail' : ($https && !$cp['secure'] ? 'fail' : 'ok'),
        'HttpOnly ' . ($cp['httponly'] ? 'áno' : 'NIE') . ' · SameSite ' . ($cp['samesite'] ?: 'nie') . ' · Secure ' . ($cp['secure'] ? 'áno' : ($https ? 'NIE' : 'nie (HTTP)')) . ' · cesta ' . $cp['path']);
    $add($C, 'session_strict', 'Relácie odolné voči podvrhnutiu (strict mode)', ini_get('session.use_strict_mode') === '1' && ini_get('session.use_only_cookies') === '1' ? 'ok' : 'fail', 'use_strict_mode ' . ini_get('session.use_strict_mode') . ' · use_only_cookies ' . ini_get('session.use_only_cookies'));
    $lock = rtrim($sp, '/\\') . '/installed.lock';
    $add($C, 'install_dir', 'Inštalátor je odstránený alebo zamknutý', is_dir(APP_ROOT . '/install') ? (is_file($lock) ? 'warn' : 'fail') : 'ok',
        is_dir(APP_ROOT . '/install') ? (is_file($lock) ? 'Priečinok install/ ešte existuje (je zamknutý, nedá sa znova spustiť).' : 'Inštalátor nie je zamknutý – ktokoľvek by mohol aplikáciu preinštalovať!') : 'Priečinok install/ je zmazaný.', 'Zmaž priečinok <code>install/</code> na serveri.');
    foreach (['phpinfo.php', 'info.php', 'test.php', 'adminer.php', 'phpmyadmin', '.env', 'config.php.bak', 'config.php.old', 'config.php~', 'config.bak'] as $junk) {
        if (file_exists(APP_ROOT . '/' . $junk)) $add($C, 'junk_' . preg_replace('/\W/', '_', $junk), 'Zbytočný súbor ' . $junk, in_array($junk, ['phpinfo.php', 'info.php', 'adminer.php', 'phpmyadmin', '.env'], true) || str_starts_with($junk, 'config') ? 'fail' : 'warn', "V priečinku webu je $junk – môže prezradiť citlivé údaje.", "Zmaž $junk zo servera.");
    }
    try {
        $admins = q("SELECT id, email, totp_secret, (SELECT COUNT(*) FROM " . P . "webauthn w WHERE w.user_id = u.id) pk FROM " . P . "users u WHERE role = 'admin' AND is_active = 1")->fetchAll();
        $no2 = array_filter($admins, fn($a) => empty($a['totp_secret']) && !(int)$a['pk']);
        $add($C, 'admin_2fa', 'Administrátori majú dvojstupňové overenie alebo passkey', $no2 ? 'warn' : 'ok', count($admins) . ' administrátorov' . ($no2 ? ', bez 2FA/passkey: ' . count($no2) : ', všetci chránení.'), 'Môj účet → Dvojstupňové overenie alebo Passkey (odtlačok prsta).');
        $add($C, 'admin_count', 'Počet administrátorov', count($admins) > 3 ? 'warn' : 'ok', count($admins) . ' aktívnych administrátorov.', 'Admin práva daj len ľuďom, ktorí ich naozaj potrebujú.');
    } catch (Throwable $e) {}
    $reg = setting('registration', 'open');
    $add($C, 'registration', 'Registrácia nových účtov', $reg === 'open' ? 'warn' : 'ok', ['open' => 'Otvorená – účet si môže založiť ktokoľvek z internetu.', 'approval' => 'Nové účty schvaľuje administrátor.', 'closed' => 'Vypnutá – účty zakladá iba administrátor.'][$reg] ?? $reg, 'Nastavenia → Registrácia: „so schválením“ alebo „vypnutá“.');
    // ochrana proti hádaniu hesiel: overenie logiky s vymyslenou IP adresou (testovacia sieť 198.51.100.0/24)
    $realIp = $_SERVER['REMOTE_ADDR'] ?? null;
    try {
        $_SERVER['REMOTE_ADDR'] = '198.51.100.' . random_int(10, 250);
        q('DELETE FROM ' . P . 'login_attempts WHERE ip = ?', [$_SERVER['REMOTE_ADDR']]);
        $before = too_many_attempts();
        for ($i = 0; $i < 10; $i++) q('INSERT INTO ' . P . 'login_attempts (ip, email) VALUES (?, ?)', [$_SERVER['REMOTE_ADDR'], 'selftest@' . SELFTEST_DOMAIN]);
        $after = too_many_attempts();
        q('DELETE FROM ' . P . 'login_attempts WHERE ip = ?', [$_SERVER['REMOTE_ADDR']]);
        $add($C, 'bruteforce', 'Ochrana proti hádaniu hesiel', !$before && $after ? 'ok' : 'fail', !$before && $after ? 'Po 10 zlých pokusoch z jednej IP adresy sa prihlásenie na 15 minút zablokuje.' : 'Blokovanie po opakovaných zlých pokusoch nefunguje.', 'Skontroluj tabuľku login_attempts v databáze.');
    } catch (Throwable $e) { $add($C, 'bruteforce', 'Ochrana proti hádaniu hesiel', 'warn', 'Nepodarilo sa overiť: ' . $e->getMessage()); }
    finally { if ($realIp === null) unset($_SERVER['REMOTE_ADDR']); else $_SERVER['REMOTE_ADDR'] = $realIp; }
    $failed = (int)q('SELECT COUNT(*) FROM ' . P . "login_attempts WHERE created_at > NOW() - INTERVAL 1 DAY AND email NOT LIKE ?", ['%@' . SELFTEST_DOMAIN])->fetchColumn();
    $add($C, 'failed_logins', 'Neúspešné prihlásenia za 24 hodín', $failed > 50 ? 'warn' : 'ok', "$failed neúspešných pokusov.", 'Pozri Záznamy – ak sú z neznámych IP adries, niekto skúša heslá. Zváž 2FA pre všetkých.');
    $ipHdr = (string)($_SERVER['HTTP_X_FORWARDED_FOR'] ?? '');
    $add($C, 'client_ip', 'Rozpoznanie IP adresy návštevníka', $ipHdr !== '' && preg_match('/^(127\.|::1)/', client_ip()) ? 'warn' : 'ok',
        'Server vidí tvoju adresu ako ' . client_ip() . ($ipHdr !== '' ? " (za proxy, X-Forwarded-For: $ipHdr)" : ''),
        'Web je za proxy – všetci návštevníci majú rovnakú IP, takže blokovanie hádania hesiel zablokuje všetkých naraz. Nastav proxy (napr. mod_remoteip / real_ip v nginx).');

    /* ---------- Prevádzka ---------- */
    $C = 'ops';
    $smtp = smtp_conf();
    $add($C, 'smtp', 'Odosielanie e-mailov (SMTP)', !empty($smtp['smtp_host']) ? 'ok' : 'warn', !empty($smtp['smtp_host']) ? 'Nastavené: ' . $smtp['smtp_host'] . ':' . ($smtp['smtp_port'] ?: '?') : 'SMTP nie je nastavené – nefunguje obnova hesla, overenie e-mailu ani upozornenia.', 'Administrácia → E-mail (SMTP), tam je aj tlačidlo na skúšobný e-mail.');
    $hk = setting('housekeeping_day', '');
    $age = $hk ? (int)floor((time() - strtotime($hk)) / 86400) : null;
    $add($C, 'housekeeping', 'Denná údržba (kôš, verzie, miniatúry)', $age === null ? 'warn' : ($age > 2 ? 'warn' : 'ok'), $hk ? 'Naposledy ' . date('d.m.Y', strtotime($hk)) : 'Ešte nebežala.', 'Údržba sa spúšťa pri návštevách webu; pri málo používanom webe pridaj cron: <code>0 3 * * * php ' . e(APP_ROOT) . '/inc/maintenance.php</code> alebo otvor web aspoň raz za deň.');
    try {
        require_once __DIR__ . '/backup.php';
        $bc = bk_cfg(); $bs = bk_status(); $last = $bs['last_ok'] ?? null;
        $bAge = $last ? (time() - strtotime((string)$last)) / 86400 : null;
        $add($C, 'backup', 'Zálohy', !$bc['enabled'] ? 'warn' : (!empty($bs['error']) || $bAge === null || $bAge > 8 ? 'warn' : 'ok'),
            !$bc['enabled'] ? 'Automatické zálohy nie sú zapnuté.' : (!empty($bs['error']) ? 'Posledná záloha zlyhala: ' . $bs['error'] : ($last ? 'Posledná úspešná záloha ' . date('d.m.Y H:i', strtotime((string)$last)) . ($bc['target'] === 'local' ? ' (na tom istom serveri – pri poruche disku sa stratí)' : '') : 'Zálohy sú zapnuté, ale ešte žiadna neprebehla.')),
            'Administrácia → Zálohy (najlepšie na iný server cez WebDAV).');
    } catch (Throwable $e) {}
    $nv = (string)setting('notified_version', '');
    $newer = $nv !== '' && version_compare($nv, APP_VERSION, '>');
    $add($C, 'version', 'Verzia aplikácie', $newer ? 'warn' : 'ok', 'Cloud ' . APP_VERSION . ($newer ? " · dostupná je $nv" : ''), $newer ? 'Administrácia → Aktualizácia.' : '');
    $pend = (int)q('SELECT COUNT(*) FROM ' . P . 'users WHERE is_active = 0')->fetchColumn();
    $add($C, 'pending', 'Účty čakajúce na schválenie', $pend ? 'info' : 'ok', $pend ? "$pend účtov čaká na schválenie." : 'Žiadne.', 'Používatelia → Čakajúce.');
    $stuck = (int)q('SELECT COUNT(*) FROM ' . P . 'uploads WHERE updated_at < NOW() - INTERVAL 3 DAY')->fetchColumn();
    $add($C, 'stuck_uploads', 'Nedokončené nahrávania', $stuck ? 'info' : 'ok', $stuck ? "$stuck starých nedokončených nahrávaní (zmažú sa pri dennej údržbe)." : 'Žiadne staré.');
    return $out;
}

/* ================== dočasné testovacie účty ================== */
function selftest_cleanup(?string $run = null): int {
    $like = 'selftest-' . ($run !== null ? preg_replace('/[^a-f0-9]/', '', $run) . '-' : '') . '%@' . SELFTEST_DOMAIN;
    $users = q('SELECT * FROM ' . P . 'users WHERE email LIKE ?', [$like])->fetchAll();
    $root = rtrim((string)cfg('storage_path'), '/\\');
    $rr = function (string $d) use (&$rr) { if (!is_dir($d)) return; foreach (array_diff(scandir($d) ?: [], ['.', '..']) as $f) { $p = "$d/$f"; is_dir($p) ? $rr($p) : @unlink($p); } @rmdir($d); };
    foreach ($users as $u) {
        $id = (int)$u['id'];
        $tokens = q('SELECT token FROM ' . P . 'shares WHERE user_id = ?', [$id])->fetchAll(PDO::FETCH_COLUMN);
        foreach ($tokens as $t) q('DELETE FROM ' . P . 'login_attempts WHERE email = ?', ['share:' . $t]);
        foreach (q('SELECT id FROM ' . P . 'uploads WHERE user_id = ? OR owner_id = ?', [$id, $id])->fetchAll(PDO::FETCH_COLUMN) as $upId) @unlink($root . '/tmp/chunks/' . $upId);
        q('DELETE FROM ' . P . 'uploads WHERE user_id = ? OR owner_id = ?', [$id, $id]);
        $rr($root . '/files/' . $id); $rr($root . '/thumbs/' . $id);
        if (function_exists('avatar_path')) @unlink(avatar_path($id));
        $roots = q('SELECT id FROM ' . P . 'folders WHERE user_id = ? AND parent_id IS NULL', [$id])->fetchAll(PDO::FETCH_COLUMN);
        if ($roots) delete_folder_rows($id, array_map('intval', $roots));
        foreach (['log', 'activity'] as $t) { try { q('DELETE FROM ' . P . $t . ' WHERE ' . ($t === 'log' ? 'user_id' : 'actor_id') . ' = ?', [$id]); } catch (Throwable $e) {} }
        try { q('DELETE FROM ' . P . 'activity WHERE owner_id = ?', [$id]); } catch (Throwable $e) {}
        q('DELETE FROM ' . P . 'users WHERE id = ?', [$id]);
    }
    q('DELETE FROM ' . P . 'login_attempts WHERE email LIKE ?', ['%@' . SELFTEST_DOMAIN]);
    foreach (glob($root . '/selftest-*.txt') ?: [] as $f) if ($run === null || str_contains($f, $run) || filemtime($f) < time() - 3600) @unlink($f);
    return count($users);
}

/** Vytvorí dočasné účty a tokeny pre testy z prehliadača. */
function selftest_begin(): array {
    // zvyšky starších testov (napr. zavretá stránka počas testu)
    foreach (q('SELECT email FROM ' . P . 'users WHERE email LIKE ? AND created_at < NOW() - INTERVAL 1 HOUR', ['selftest-%@' . SELFTEST_DOMAIN])->fetchAll(PDO::FETCH_COLUMN) as $old) {
        if (preg_match('/^selftest-([a-f0-9]+)-/', $old, $m)) selftest_cleanup($m[1]);
    }
    $run = bin2hex(random_bytes(4));
    $mk = function (string $k, string $name, array $o = []) use ($run): array {
        $pass = bin2hex(random_bytes(10)) . 'Aa1!';
        $email = "selftest-$run-$k@" . SELFTEST_DOMAIN;
        q('INSERT INTO ' . P . 'users (name, email, password, role, quota, is_active, email_verified) VALUES (?,?,?,?,?,?,1)',
          [$name, $email, password_hash($pass, PASSWORD_DEFAULT), 'user', $o['quota'] ?? 8 * 1048576, $o['active'] ?? 1]);
        $id = (int)db()->lastInsertId();
        $token = null;
        if (!empty($o['token'])) {
            $token = bin2hex(random_bytes(32));
            q('INSERT INTO ' . P . 'app_tokens (user_id, token_hash, name, ip) VALUES (?,?,?,?)', [$id, hash('sha256', $token), 'Test webu', client_ip()]);
        }
        return ['id' => $id, 'email' => $email, 'pass' => $pass, 'token' => $token, 'name' => $name];
    };
    $xss = '<img src=x onerror=alert(77)>';
    $u = [
        'a' => $mk('a', 'Test A ' . $xss, ['token' => true]),
        'b' => $mk('b', 'Test B', ['token' => true]),
        'c' => $mk('c', 'Test C (neaktívny)', ['active' => 0]),
        'd' => $mk('d', 'Test D (2FA)'),
    ];
    // účet D má zapnuté dvojstupňové overenie
    try { q('UPDATE ' . P . 'users SET totp_secret = ? WHERE id = ?', [totp_wrap(totp_new_secret()), $u['d']['id']]); } catch (Throwable $e) {}
    // skúšobný súbor v úložisku – overí sa, či sa dá stiahnuť priamo cez web
    $canary = null;
    $root = realpath(APP_ROOT); $sp = realpath((string)cfg('storage_path'));
    if ($root && $sp) {
        $n = "selftest-$run.txt"; $tok = bin2hex(random_bytes(12));
        if (@file_put_contents($sp . '/' . $n, $tok) !== false) {
            $r = str_replace('\\', '/', $root); $s = str_replace('\\', '/', $sp);
            $canary = ['token' => $tok, 'path' => str_starts_with($s . '/', $r . '/') ? ltrim(substr($s, strlen($r)), '/') . '/' . $n : null];
        }
    }
    log_action((int)current_user()['id'], 'selftest_start', $run);
    return ['run' => $run, 'users' => $u, 'xss' => $xss, 'canary' => $canary, 'session' => session_name(), 'https' => is_https(), 'chunk' => chunk_size(),
            'storage_in_web' => $canary && $canary['path'] !== null];
}
