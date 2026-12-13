<?php
require __DIR__ . '/inc/core.php';
if ($_SERVER['REQUEST_METHOD'] === 'POST') {
    csrf_check();
    if ($u = current_user()) { log_action((int)$u['id'], 'logout'); forget_account((int)$u['id']); }
    $viaSso = sso_enabled() && isset($_SESSION['sso_user']);
    if ($viaSso) sso_boot();
    logout_user();
    if ($viaSso) SsoClient::logout(public_url() . '/'); // odhlási aj zo SSO (všetky appky)
}
header('Location: ' . url('login.php'));
