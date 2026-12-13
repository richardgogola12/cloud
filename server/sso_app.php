<?php
/* ------------------------------------------------------------------
 *  Spoločné prihlásenie pre aplikácie (Android, Windows)
 *  sso_app.php?challenge=<PKCE S256>&device=<názov>&scheme=cloudapp
 *  → prihlásenie na SSO → cloudapp://sso?code=<jednorazový kód>
 *  Aplikácia kód vymení: app.php?action=sso_exchange {code, verifier, device}
 * ------------------------------------------------------------------ */
require __DIR__ . '/inc/core.php';
if (!sso_enabled()) { http_response_code(404); exit('Spoločné prihlásenie nie je zapnuté.'); }
sso_boot('sso_app.php');

if (isset($_GET['sso_token'], $_GET['state'])) SsoClient::handleCallback();

$schemes = ['cloudapp', 'cloudwin'];
if (isset($_GET['done'])) {
    $req = $_SESSION['sso_app_req'] ?? null;
    $code = $_SESSION['sso_app_code'] ?? null;
    unset($_SESSION['sso_app_req'], $_SESSION['sso_app_code']);
    if (empty($_SESSION['uid'])) unset($_SESSION['sso_user']);
    if (!is_array($req) || !$code) redirect('index.php');
    $target = $req['scheme'] . '://sso?code=' . $code;
    header('Location: ' . $target);
    echo '<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">'
        . '<div style="font-family:system-ui;text-align:center;margin-top:4rem"><p>Prihlásenie je hotové.</p>'
        . '<p><a href="' . e($target) . '" style="font-size:1.2rem">Pokračovať do aplikácie Cloud</a></p></div>';
    exit;
}

$challenge = (string)($_GET['challenge'] ?? '');
if (!preg_match('/^[A-Za-z0-9_-]{43,128}$/', $challenge)) { http_response_code(400); exit('Chýba overovací kód aplikácie.'); }
$scheme = in_array($_GET['scheme'] ?? '', $schemes, true) ? $_GET['scheme'] : 'cloudapp';
$_SESSION['sso_app_req'] = [
    'challenge' => $challenge,
    'device'    => mb_substr(trim((string)($_GET['device'] ?? '')) ?: 'Aplikácia', 0, 60),
    'scheme'    => $scheme,
];
SsoClient::login(app_base_path() . 'sso_app.php?done=1');
