<?php
// Skutočné fotky HEIC: rozpoznanie typu a dátum snímky z EXIF (funkcie zo server/inc/files.php).
$src = file_get_contents(__DIR__ . '/../server/inc/files.php');
foreach (['is_heic', 'sniff_heic', 'heic_exif'] as $fn) { preg_match('/^function ' . $fn . '\(.*?^}\n/ms', $src, $m); eval($m[0]); }
$dir = $argv[1] ?? '/tmp/heic'; $bad = 0;
foreach (glob($dir . '/*.{heic,HEIC,heif,HEIF}', GLOB_BRACE) as $f) {
    $mime = sniff_heic($f); $ex = heic_exif($f);
    $d = $ex['DateTimeOriginal'] ?? $ex['DateTime'] ?? '–';
    echo ($mime ? '  ✔ ' : '  ✘ ') . basename($f) . ': typ ' . ($mime ?: '?') . ', libmagic ' . (new finfo(FILEINFO_MIME_TYPE))->file($f) . ', odfotené ' . $d . ', fotoaparát ' . trim(($ex['Make'] ?? '') . ' ' . ($ex['Model'] ?? '')) . "\n";
    if (!$mime) $bad++;
}
exit($bad ? 1 : 0);
