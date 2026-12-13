<?php
declare(strict_types=1);
/* ------------------------------------------------------------------
 *  Spoločné prihlásenie (SSO) – zapína sa sekciou 'sso' v config.php
 *  Web: login.php presmeruje na SSO, návrat cez sso_callback.php
 *  Aplikácie: sso_app.php → jednorazový kód (PKCE) → app.php?action=sso_exchange → bežný token aplikácie
 * ------------------------------------------------------------------ */

function sso_enabled(): bool {
    $s = cfg('sso');
    return is_array($s) && !empty($s['auth_url']) && !empty($s['client_id']) && !empty($s['client_secret']);
}

/** Inicializuje SsoClient nad session Cloudu (volá sa raz, po start_session). */
function sso_boot(string $callback = 'sso_callback.php'): void {
    static $done = null;
    if ($done === $callback || !sso_enabled() || session_status() !== PHP_SESSION_ACTIVE) return;
    $done = $callback;
    require_once __DIR__ . '/sso_client.php';
    $s = cfg('sso');
    SsoClient::init([
        'auth_url'      => (string)$s['auth_url'],
        'client_id'     => (string)$s['client_id'],
        'client_secret' => (string)$s['client_secret'],
        'callback_url'  => (request_base_url() ?: public_url()) . '/' . $callback,
        'session_name'  => cfg('session_name', 'CLOUD_SID'),
        'cookie_path'   => app_base_path(),
        'start_session' => false,
        'on_login'      => 'sso_on_login',
        'on_error'      => function (string $msg): never { flash('danger', $msg); header('Location: ' . url('login.php?local=1')); exit; },
    ]);
}

/** Lokálny účet Cloudu pre SSO používateľa: prepojený → rovnaký e-mail → nový. Rola sa preberá zo SSO. */
function sso_local_user(array $s): array {
    $u = q('SELECT * FROM ' . P . 'users WHERE sso_user_id = ?', [(int)$s['id']])->fetch();
    if (!$u && !empty($s['email'])) {
        $u = q('SELECT * FROM ' . P . 'users WHERE email = ? AND sso_user_id IS NULL', [mb_strtolower((string)$s['email'])])->fetch();
        if ($u) q('UPDATE ' . P . 'users SET sso_user_id = ? WHERE id = ?', [(int)$s['id'], $u['id']]);
    }
    $role = ($s['role'] ?? 'user') === 'admin' ? 'admin' : 'user';
    if (!$u) {
        $email = mb_strtolower((string)($s['email'] ?? ''));
        if ($email === '' || q('SELECT 1 FROM ' . P . 'users WHERE email = ?', [$email])->fetch()) {
            $email = preg_replace('/[^a-z0-9._-]/', '', mb_strtolower((string)$s['username'])) . '.sso' . (int)$s['id'] . '@sso.invalid';
        }
        $quota = (int)setting('default_quota', (string)cfg('default_quota', 5368709120));
        q('INSERT INTO ' . P . 'users (name, email, password, role, quota, is_active, sso_user_id) VALUES (?,?,?,?,?,1,?)',
          [mb_substr((string)($s['name'] ?: $s['username']), 0, 100), $email, password_hash(bin2hex(random_bytes(24)), PASSWORD_DEFAULT), $role, $quota, (int)$s['id']]);
        $u = q('SELECT * FROM ' . P . 'users WHERE id = ?', [(int)db()->lastInsertId()])->fetch();
        log_action((int)$u['id'], 'sso_register', (string)$s['username']);
    } elseif ($u['role'] !== $role) {
        q('UPDATE ' . P . 'users SET role = ? WHERE id = ?', [$role, $u['id']]);
        $u['role'] = $role;
    }
    if (isset($u['email_verified']) && !$u['email_verified']) {
        q('UPDATE ' . P . 'users SET email_verified = 1 WHERE id = ?', [$u['id']]);
    }
    if (!$u['is_active']) throw new RuntimeException('Tvoj účet v Cloude je vypnutý. Kontaktuj administrátora.');
    return $u;
}

/** Po SSO prihlásení: web → session Cloudu; aplikácia → jednorazový kód. */
function sso_on_login(array $s): ?string {
    $u = sso_local_user($s);
    $app = $_SESSION['sso_app_req'] ?? null;
    if (is_array($app)) {
        $code = bin2hex(random_bytes(32));
        q('INSERT INTO ' . P . "tokens (user_id, type, token_hash, data, expires_at) VALUES (?, 'sso_code', ?, ?, NOW() + INTERVAL 3 MINUTE)",
          [$u['id'], hash('sha256', $code), json_encode(['c' => $app['challenge'], 'd' => mb_substr($app['device'], 0, 60)])]);
        $_SESSION['sso_app_code'] = $code;
        return app_base_path() . 'sso_app.php?done=1';
    }
    login_user($u, true, 'SSO');
    log_action((int)$u['id'], 'login', 'SSO');
    return null;
}

/** Overí jednorazový kód aplikácie + PKCE; vráti [používateľ, zariadenie] alebo null. */
function sso_redeem_code(string $code, string $verifier): ?array {
    if (!preg_match('/^[a-f0-9]{64}$/', $code)) return null;
    $row = q('SELECT * FROM ' . P . "tokens WHERE type = 'sso_code' AND token_hash = ? AND used = 0 AND expires_at > NOW()", [hash('sha256', $code)])->fetch();
    if (!$row) return null;
    q('UPDATE ' . P . 'tokens SET used = 1 WHERE id = ? AND used = 0', [$row['id']]);
    $d = json_decode((string)$row['data'], true) ?: [];
    $calc = rtrim(strtr(base64_encode(hash('sha256', $verifier, true)), '+/', '-_'), '=');
    if (empty($d['c']) || !hash_equals((string)$d['c'], $calc)) return null;
    $u = q('SELECT * FROM ' . P . 'users WHERE id = ? AND is_active = 1', [$row['user_id']])->fetch();
    return $u ? [$u, (string)($d['d'] ?? 'Aplikácia')] : null;
}
