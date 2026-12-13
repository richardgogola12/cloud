<?php
/* Návrat zo spoločného prihlásenia (SSO) */
require __DIR__ . '/inc/core.php';
if (!sso_enabled()) redirect('login.php');
sso_boot();
SsoClient::handleCallback();
