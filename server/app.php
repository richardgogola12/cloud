<?php
/* ------------------------------------------------------------------
 *  API pre aplikácie (Android, Windows)
 *  - login:  e-mail + heslo → prístupový token (hlavička X-Cloud-Token)
 *  - web:    prihlási WebView do webového rozhrania pomocou tokenu
 *  - me:     údaje o používateľovi a úložisku
 *  - logout: zruší token
 * ------------------------------------------------------------------ */
require __DIR__ . '/inc/core.php';

$action = $_GET['action'] ?? '';
$in = json_decode(file_get_contents('php://input') ?: '', true);
if (!is_array($in)) $in = $_POST;


/** Vydá token aplikácie (Android/Windows) – po prihlásení heslom alebo cez SSO. */
function app_issue_token(array $u, string $device): string {
    $token = bin2hex(random_bytes(32));
    q('INSERT INTO ' . P . 'app_tokens (user_id, token_hash, name, ip) VALUES (?,?,?,?)', [$u['id'], hash('sha256', $token), $device, client_ip()]);
    q('UPDATE ' . P . 'users SET last_login = NOW() WHERE id = ?', [$u['id']]);
    log_action((int)$u['id'], 'app_login', $device);
    notify((int)$u['id'], 'device', 'Prihlásenie v aplikácii', $device . ' · IP ' . client_ip(), 'profile.php#sessions');
    if (setting('notify_new_device', '1') === '1') {
        send_mail($u['email'], 'Prihlásenie v aplikácii – ' . cfg('app_name'), 'Nové prihlásenie v aplikácii',
            '<p>Ahoj ' . e($u['name']) . ', do tvojho účtu sa práve prihlásila aplikácia (Android alebo Windows).</p>'
            . '<p><b>Zariadenie:</b> ' . e($device) . '<br><b>IP adresa:</b> ' . e(client_ip()) . '<br><b>Čas:</b> ' . date('d.m.Y H:i') . '</p>'
            . '<p>Ak si to nebol(a) ty, zmeň si heslo – tým sa odhlásia všetky zariadenia aj aplikácie.</p>',
            'Skontrolovať zariadenia', public_url() . '/profile.php#sessions');
    }
    return $token;
}

try {
    switch ($action) {
    case 'info': { // overenie adresy servera v aplikácii (bez prihlásenia)
        json_out(['ok' => true, 'app' => 'cloud', 'name' => cfg('app_name', 'Cloud'), 'version' => APP_VERSION, 'https' => is_https(), 'sso' => sso_enabled()]);
    }

    case 'sso_exchange': { // jednorazový kód zo sso_app.php + PKCE overovač → token aplikácie
        if ($_SERVER['REQUEST_METHOD'] !== 'POST') json_out(['ok' => false, 'error' => 'Metóda nie je povolená'], 405);
        if (!sso_enabled()) json_out(['ok' => false, 'error' => 'Spoločné prihlásenie nie je zapnuté.'], 404);
        if (too_many_attempts()) throw new RuntimeException('Príliš veľa neúspešných pokusov. Skús to o 15 minút.');
        $r = sso_redeem_code(strtolower((string)($in['code'] ?? '')), (string)($in['verifier'] ?? ''));
        if (!$r) { record_failed_attempt('sso'); throw new RuntimeException('Prihlasovací kód je neplatný alebo vypršal. Skús to znova.'); }
        [$u, $dev] = $r;
        $device = mb_substr(trim((string)($in['device'] ?? '')) ?: $dev, 0, 100);
        $token = app_issue_token($u, $device);
        json_out(['ok' => true, 'token' => $token, 'user' => ['name' => $u['name'], 'email' => $u['email']]]);
    }

    case 'windows':   // stále aktuálne odkazy na stiahnutie (vydanie „aplikacie“ – workflow doň nahrá každú novú verziu)
    case 'android': {
        $repo = cfg('update_repo', 'richardgogola12/cloud');
        header('Location: https://github.com/' . $repo . '/releases/download/aplikacie/' . ($action === 'android' ? 'cloud-android.apk' : 'cloud-windows.exe'));
        exit;
    }

    case 'login': {
        if ($_SERVER['REQUEST_METHOD'] !== 'POST') json_out(['ok' => false, 'error' => 'Metóda nie je povolená'], 405);
        if (too_many_attempts()) throw new RuntimeException('Príliš veľa neúspešných pokusov. Skús to o 15 minút.');
        $email = mb_strtolower(trim((string)($in['email'] ?? '')));
        $u = q('SELECT * FROM ' . P . 'users WHERE email = ?', [$email])->fetch();
        if (!$u || !password_verify((string)($in['password'] ?? ''), $u['password'])) {
            record_failed_attempt($email);
            throw new RuntimeException('Nesprávny e-mail alebo heslo.');
        }
        if (isset($u['email_verified']) && !$u['email_verified']) throw new RuntimeException('Najprv over svoj e-mail (odkaz v e-maile z registrácie).');
        if (!$u['is_active']) throw new RuntimeException('Účet zatiaľ nie je aktívny.');
        if (totp_enabled($u)) { // dvojstupňové overenie: aplikácia sa opýta na kód a pošle ho s heslom znova
            $code = trim((string)($in['code'] ?? ''));
            if ($code === '') json_out(['ok' => false, 'need_code' => true, 'error' => 'Zadaj overovací kód z aplikácie (alebo záložný kód).'], 428);
            if (!totp_check($u, $code)) { record_failed_attempt($email); json_out(['ok' => false, 'need_code' => true, 'error' => 'Nesprávny overovací kód.'], 428); }
        }
        $device = mb_substr(trim((string)($in['device'] ?? 'Android')) ?: 'Android', 0, 100);
        $token = app_issue_token($u, $device);
        json_out(['ok' => true, 'token' => $token, 'user' => ['name' => $u['name'], 'email' => $u['email']]]);
    }

    case 'web': { // WebView: token → bežná session, potom presmerovanie do disku
        $u = bearer_user();
        if (!$u) { header('Location: ' . url('login.php')); exit; }
        $kind = ($_GET['app'] ?? '') === 'win' ? 'win' : '1'; // Windows aplikácia má vlastné natívne položky menu
        setcookie('cloud_app', $kind, ['expires' => 0, 'path' => app_base_path(), 'secure' => is_https(), 'httponly' => true, 'samesite' => 'Lax']);
        $_COOKIE['cloud_app'] = $kind;
        if (empty($_SESSION['uid']) || (int)$_SESSION['uid'] !== (int)$u['id']) login_user($u, true, 'aplikácia');
        $to = preg_match('#^[a-z0-9_\-]+\.php(\?[\w=&%\-]*)?(\#[\w/\-%]*)?$#i', (string)($_GET['to'] ?? '')) ? $_GET['to'] : 'index.php';
        header('Location: ' . url($to));
        exit;
    }

    case 'me': {
        $u = bearer_user();
        if (!$u) json_out(['ok' => false, 'error' => 'Neplatné prihlásenie.'], 401);
        $used = used_space((int)$u['id']);
        json_out(['ok' => true, 'user' => ['name' => $u['name'], 'email' => $u['email'], 'role' => $u['role']],
                  'quota' => ['used' => $used, 'quota' => (int)$u['quota'], 'used_h' => format_bytes($used), 'quota_h' => $u['quota'] ? format_bytes($u['quota']) : null],
                  'chunk' => chunk_size()]);
    }

    case 'dav_password': { // heslo pre sieťový disk pre toto zariadenie (Windows aplikácia pripája Cloud ako jednotku)
        $u = bearer_user();
        if (!$u) json_out(['ok' => false, 'error' => 'Neplatné prihlásenie.'], 401);
        if (($_SERVER['REQUEST_METHOD'] ?? '') !== 'POST') json_out(['ok' => false, 'error' => 'Použi POST.'], 405);
        $name = trim(mb_substr((string)($_POST['name'] ?? ''), 0, 100)) ?: 'Aplikácia';
        // to isté zariadenie má jedno heslo – staré nahradíme
        q('DELETE FROM ' . P . 'dav_passwords WHERE user_id = ? AND name = ?', [$u['id'], $name]);
        $abc = 'abcdefghjkmnpqrstuvwxyz23456789';
        $pw = '';
        for ($i = 0; $i < 16; $i++) $pw .= $abc[random_int(0, strlen($abc) - 1)];
        q('INSERT INTO ' . P . 'dav_passwords (user_id, name, hash) VALUES (?,?,?)', [$u['id'], $name, hash('sha256', $pw)]);
        log_action((int)$u['id'], 'dav_password', $name);
        json_out(['ok' => true, 'user' => $u['email'], 'password' => $pw, 'url' => (request_base_url() ?: public_url()) . '/dav.php']);
    }

    case 'dav_revoke': { // zariadenie odpojilo jednotku
        $u = bearer_user();
        if (!$u) json_out(['ok' => false, 'error' => 'Neplatné prihlásenie.'], 401);
        $name = trim(mb_substr((string)($_POST['name'] ?? ''), 0, 100));
        if ($name !== '') q('DELETE FROM ' . P . 'dav_passwords WHERE user_id = ? AND name = ?', [$u['id'], $name]);
        json_out(['ok' => true]);
    }

    case 'notifications': { // nové upozornenia pre Android (od posledného známeho ID)
        $u = bearer_user();
        if (!$u) json_out(['ok' => false, 'error' => 'Neplatné prihlásenie.'], 401);
        $after = max(0, (int)($_GET['after'] ?? 0));
        $items = $after > 0 ? array_reverse(notifications_list((int)$u['id'], 20, $after)) : [];
        $last = (int)q('SELECT COALESCE(MAX(id),0) FROM ' . P . 'notifications WHERE user_id = ?', [$u['id']])->fetchColumn();
        json_out(['ok' => true, 'items' => array_values(array_filter($items, fn($i) => !$i['read'])), 'last' => $last, 'unread' => notifications_unread((int)$u['id'])]);
    }

    case 'logout': {
        if (bearer_user() && !empty($GLOBALS['_app_token_id'])) {
            q('UPDATE ' . P . 'app_tokens SET revoked = 1 WHERE id = ?', [$GLOBALS['_app_token_id']]);
        }
        json_out(['ok' => true]);
    }
    }
    json_out(['ok' => false, 'error' => 'Neznáma akcia'], 400);
} catch (Throwable $ex) {
    json_out(['ok' => false, 'error' => $ex instanceof PDOException ? 'Chyba databázy.' : $ex->getMessage()], 400);
}
