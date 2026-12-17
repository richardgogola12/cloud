<?php
declare(strict_types=1);
/* ------------------------------------------------------------------
 *  Knižnica pre súbory: prístupové práva, kôš, verzie, ukladanie, ZIP, sťahovanie
 * ------------------------------------------------------------------ */

const PERM_LEVEL = ['view' => 1, 'edit' => 2, 'owner' => 3];

/** Voľný názov v zložke: „foto.jpg“ → „foto (2).jpg“ (aby sa cudzie nahrávanie neprepisovalo). */
function free_name(int $owner, ?int $folder, string $name): string {
    $ext = pathinfo($name, PATHINFO_EXTENSION);
    $stem = $ext !== '' ? substr($name, 0, -strlen($ext) - 1) : $name;
    for ($i = 1; $i < 1000; $i++) {
        $try = $i === 1 ? $name : $stem . ' (' . $i . ')' . ($ext !== '' ? '.' . $ext : '');
        if (!q('SELECT 1 FROM ' . P . 'files WHERE user_id = ? AND folder_id <=> ? AND name = ? AND deleted_at IS NULL', [$owner, $folder, $try])->fetchColumn()) return $try;
    }
    return $stem . ' ' . bin2hex(random_bytes(3)) . ($ext !== '' ? '.' . $ext : '');
}
function clean_name(string $n): string {
    $n = trim(preg_replace('/[\x00-\x1F\x7F\/\\\\:*?"<>|]+/u', '', $n));
    $n = mb_substr($n, 0, 255);
    if ($n === '' || $n === '.' || $n === '..') throw new RuntimeException('Neplatný názov.');
    return $n;
}
/** HEIC/HEIF (fotky z iPhonu): podľa typu alebo prípony. */
function is_heic(string $mime, string $name = ''): bool {
    return in_array($mime, ['image/heic', 'image/heif', 'image/heic-sequence', 'image/heif-sequence'], true) || (bool)preg_match('/\.(heic|heif|hif)$/i', $name);
}
/** Rozpozná HEIC/HEIF podľa hlavičky (staršie libmagic ho nepoznajú a hlásia application/octet-stream). */
function sniff_heic(string $path): ?string {
    $h = @file_get_contents($path, false, null, 0, 32);
    if (!$h || strlen($h) < 16 || substr($h, 4, 4) !== 'ftyp') return null;
    $brands = [substr($h, 8, 4)];
    for ($i = 16; $i + 4 <= strlen($h); $i += 4) $brands[] = substr($h, $i, 4);
    foreach ($brands as $b) if (in_array($b, ['heic', 'heix', 'hevc', 'hevx', 'heim', 'heis'], true)) return 'image/heic';
    foreach ($brands as $b) if (in_array($b, ['mif1', 'msf1'], true)) return 'image/heif';
    return null;
}
/** Server vie HEIC sám (Imagick s libheif)? Inak náhľad vyrobí prehliadač. */
function heic_server(): bool {
    static $ok = null;
    if ($ok !== null) return $ok;
    if (!class_exists('Imagick')) return $ok = false;
    // Imagick často HEIC uvádza, ale bez dekodéra HEVC ho neotvorí – preto skúška na malej fotke (výsledok sa pamätá 7 dní)
    $c = (string)setting('heic_server', '');
    if (preg_match('/^([01]):(\d+)$/', $c, $m) && time() - (int)$m[2] < 7 * 86400) return $ok = $m[1] === '1';
    $ok = false;
    try {
        if (in_array('HEIC', \Imagick::queryFormats('HEIC'), true)) {
            $im = new \Imagick(); $im->readImageBlob((string)file_get_contents(__DIR__ . '/heic-test.heic'));
            $ok = $im->getImageWidth() === 64 && $im->getImageHeight() === 48; $im->clear();
        }
    } catch (Throwable $e) { $ok = false; }
    try { setting_set('heic_server', ($ok ? '1' : '0') . ':' . time()); } catch (Throwable $e) {}
    return $ok;
}
/** EXIF z HEIC/HEIF (položka „Exif“ v boxe meta) – prečíta ho exif_read_data ako TIFF. */
function heic_exif(string $path): ?array {
    if (!function_exists('exif_read_data') || !($fh = @fopen($path, 'rb'))) return null;
    try {
        $box = function (int $end) use ($fh): array { // zoznam boxov do pozície $end
            $out = [];
            while (ftell($fh) + 8 <= $end) {
                $st = ftell($fh); $hd = fread($fh, 8); if (strlen($hd) < 8) break;
                $sz = unpack('N', substr($hd, 0, 4))[1]; $ty = substr($hd, 4, 4); $hl = 8;
                if ($sz === 1) { $sz = (int)unpack('J', fread($fh, 8))[1]; $hl = 16; } elseif ($sz === 0) $sz = $end - $st;
                if ($sz < $hl) break;
                $out[$ty] = [$st + $hl, $st + $sz];
                fseek($fh, $st + $sz);
            }
            return $out;
        };
        fseek($fh, 0, SEEK_END); $len = ftell($fh); fseek($fh, 0);
        $top = $box(min($len, 64 * 1024 * 1024));
        if (empty($top['meta'])) return null;
        fseek($fh, $top['meta'][0] + 4); // full box
        $meta = $box($top['meta'][1]);
        if (empty($meta['iinf']) || empty($meta['iloc'])) return null;
        // iinf → id položky typu Exif
        fseek($fh, $meta['iinf'][0]); $v = ord(fread($fh, 1)); fread($fh, 3);
        $cnt = $v === 0 ? unpack('n', fread($fh, 2))[1] : unpack('N', fread($fh, 4))[1];
        $exifId = null;
        for ($i = 0; $i < min($cnt, 5000); $i++) {
            $st = ftell($fh); $sz = unpack('N', fread($fh, 4))[1]; $ty = fread($fh, 4);
            if ($sz < 8) break;
            if ($ty === 'infe') {
                $iv = ord(fread($fh, 1)); fread($fh, 3);
                if ($iv >= 2) { $id = $iv === 2 ? unpack('n', fread($fh, 2))[1] : unpack('N', fread($fh, 4))[1]; fread($fh, 2); if (fread($fh, 4) === 'Exif') { $exifId = $id; break; } }
            }
            fseek($fh, $st + $sz);
        }
        if ($exifId === null) return null;
        // iloc → kde v súbore je
        fseek($fh, $meta['iloc'][0]); $v = ord(fread($fh, 1)); fread($fh, 3);
        $b = unpack('n', fread($fh, 2))[1];
        $os = ($b >> 12) & 15; $ls = ($b >> 8) & 15; $bs = ($b >> 4) & 15; $is = $v >= 1 ? $b & 15 : 0;
        $rd = function (int $n) use ($fh): int { if ($n === 0) return 0; $d = fread($fh, $n); return $n === 2 ? unpack('n', $d)[1] : ($n === 4 ? unpack('N', $d)[1] : (int)unpack('J', $d)[1]); };
        $cnt = $v < 2 ? $rd(2) : $rd(4);
        for ($i = 0; $i < min($cnt, 5000); $i++) {
            $id = $v < 2 ? $rd(2) : $rd(4);
            $cm = $v >= 1 ? ($rd(2) & 15) : 0; $rd(2);
            $base = $rd($bs); $ec = $rd(2); $ext = [];
            for ($e = 0; $e < $ec; $e++) { if ($v >= 1 && $is) $rd($is); $ext[] = [$rd($os), $rd($ls)]; }
            if ($id !== $exifId) continue;
            if ($cm !== 0 || !$ext || $ext[0][1] < 12 || $ext[0][1] > 1024 * 1024) return null;
            fseek($fh, $base + $ext[0][0]); $data = fread($fh, $ext[0][1]);
            $skip = unpack('N', substr($data, 0, 4))[1];
            $tiff = substr($data, 4 + $skip);
            if (str_starts_with($tiff, "Exif\0\0")) $tiff = substr($tiff, 6);
            if (!preg_match('/^(II\*\0|MM\0\*)/', $tiff)) return null;
            $ms = fopen('php://memory', 'w+b'); fwrite($ms, $tiff); rewind($ms); // exif_read_data číta aj samotné TIFF
            $ex = @exif_read_data($ms); fclose($ms);
            return is_array($ex) ? $ex : null;
        }
        return null;
    } catch (Throwable $e) { return null; } finally { fclose($fh); }
}
/** Upravená fotka HEIC sa uloží ako JPG (prehliadač HEIC zapísať nevie) – prípona sa zmení podľa obsahu (aj pri obnove verzie späť). */
function photo_ext_fix(int $fileId): ?string {
    $f = q('SELECT * FROM ' . P . 'files WHERE id = ?', [$fileId])->fetch();
    if (!$f) return null;
    $isH = is_heic((string)$f['mime']); $nameH = (bool)preg_match('/\.(heic|heif|hif)$/i', $f['name']);
    $want = $isH && !$nameH && preg_match('/\.jpe?g$/i', $f['name']) ? '.HEIC' : ($f['mime'] === 'image/jpeg' && $nameH ? '.jpg' : null);
    if (!$want) return null;
    $base = preg_replace('/\.[^.]+$/', '', $f['name']); $name = $base . $want;
    $folder = $f['folder_id'] !== null ? (int)$f['folder_id'] : null;
    for ($i = 2; name_exists((int)$f['user_id'], $folder, $name, 'f'); $i++) $name = $base . ' (' . $i . ')' . $want;
    q('UPDATE ' . P . 'files SET name = ? WHERE id = ?', [$name, $fileId]);
    return $name;
}
function is_thumbable(string $mime): bool {
    return in_array($mime, ['image/jpeg', 'image/png', 'image/gif', 'image/webp'], true)
        || (str_starts_with($mime, 'video/') && ffmpeg_bin() !== null) || (is_heic($mime) && heic_server());
}
/** Cesta k ffmpeg (miniatúry videí), ak je na serveri nainštalovaný a PHP smie spúšťať programy. */
function ffmpeg_bin(string $tool = 'ffmpeg'): ?string {
    static $cache = [];
    if (array_key_exists($tool, $cache)) return $cache[$tool];
    if (!exec_allowed()) return $cache[$tool] = null;
    if (is_windows()) return $cache[$tool] = win_find_tool($tool);
    $dirs = ['/usr/bin', '/usr/local/bin', '/bin', '/usr/sbin', '/opt/homebrew/bin'];
    foreach ($dirs as $d) { if (@is_executable("$d/$tool")) return $cache[$tool] = "$d/$tool"; }
    // open_basedir môže PHP zakázať pozrieť sa do /usr/bin – vtedy sa opýtame shellu (s plnou cestou PATH)
    $out = []; $rc = 1;
    @exec('PATH=' . implode(':', $dirs) . ':$PATH; command -v ' . escapeshellarg($tool) . ' 2>/dev/null', $out, $rc);
    $p = trim($out[0] ?? '');
    if ($rc === 0 && $p !== '' && $p[0] === '/') return $cache[$tool] = $p;
    return $cache[$tool] = null;
}
/** Windows: program.exe v PATH, v nastavenom priečinku (config 'tools_path') alebo v bežných priečinkoch. */
function win_find_tool(string $tool): ?string {
    $exe = $tool . '.exe';
    $pf = [getenv('ProgramFiles') ?: 'C:\\Program Files', getenv('ProgramFiles(x86)') ?: 'C:\\Program Files (x86)'];
    $dirs = array_merge(
        array_filter(array_map('trim', explode(';', (string)cfg('tools_path', '')))),
        array_filter(array_map('trim', explode(';', (string)getenv('PATH')))),
        ['C:\\ffmpeg\\bin', 'C:\\poppler\\Library\\bin', 'C:\\poppler\\bin', 'C:\\tools\\ffmpeg\\bin', 'C:\\ProgramData\\chocolatey\\bin',
         $pf[0] . '\\ffmpeg\\bin', $pf[0] . '\\poppler\\Library\\bin', $pf[1] . '\\ffmpeg\\bin'],
        glob('C:\\ffmpeg*\\bin') ?: [], glob('C:\\poppler*\\Library\\bin') ?: [], glob($pf[0] . '\\ffmpeg*\\bin') ?: [], glob($pf[0] . '\\poppler*\\Library\\bin') ?: []
    );
    // výsledok sa pamätá 10 minút (prechádzanie PATH na Windows môže trvať)
    $cf = data_path('tmp/tools.json');
    $c = is_file($cf) && filemtime($cf) > time() - 600 ? (json_decode((string)@file_get_contents($cf), true) ?: []) : [];
    if (array_key_exists($tool, $c) && ($c[$tool] === null || @is_file($c[$tool]))) return $c[$tool];
    $found = null;
    foreach (array_unique($dirs) as $d) { $p = rtrim(trim($d, '"'), '\\/') . '\\' . $exe; if (@is_file($p)) { $found = $p; break; } }
    $c[$tool] = $found;
    if (is_dir(dirname($cf))) @file_put_contents($cf, json_encode($c));
    return $found;
}
function exec_allowed(): bool {
    $disabled = array_map('trim', explode(',', strtolower((string)ini_get('disable_functions'))));
    return function_exists('exec') && !in_array('exec', $disabled, true);
}
/** Beží web v Docker kontajneri? (programy nainštalované na Pi potom PHP nevidí) */
function in_docker(): bool {
    static $r = null;
    if ($r !== null) return $r;
    return $r = @file_exists('/.dockerenv') || str_contains((string)@file_get_contents('/proc/1/cgroup'), 'docker') || str_contains((string)@file_get_contents('/proc/self/mountinfo'), '/docker/');
}
/** Diagnostika spúšťania programov z PHP (pre Stav servera). */
function exec_diag(string $tool): string {
    if (!exec_allowed()) return 'PHP má zakázanú funkciu <code>exec</code> (disable_functions v ' . e((string)php_ini_loaded_file()) . ').';
    $out = []; $rc = -1;
    @exec('echo ok', $out, $rc);
    if ($rc !== 0 || trim($out[0] ?? '') !== 'ok') return 'PHP nedokáže spustiť ani jednoduchý príkaz (návratový kód ' . (int)$rc . '). Skontroluj, či Apache/PHP nebeží v obmedzenom režime (AppArmor, systemd <code>NoNewPrivileges</code>/<code>ProtectSystem</code>, chroot).';
    if (is_windows()) return 'Program <code>' . e($tool) . '.exe</code> sa nenašiel v PATH ani v bežných priečinkoch. Riešenie: ' . tool_install_hint($tool) . '. Prípadne nastav priečinok v config.php: <code>\'tools_path\' => \'C:\\\\ffmpeg\\\\bin\'</code>.';
    $out = []; @exec('PATH=/usr/local/bin:/usr/bin:/bin:$PATH; command -v ' . escapeshellarg($tool) . ' 2>&1; ls -l /usr/bin/' . escapeshellarg($tool) . ' 2>&1; id 2>&1', $out);
    $ob = (string)ini_get('open_basedir');
    if (in_docker()) {
        return 'Web beží v <b>Docker kontajneri</b> – programy nainštalované priamo na hostiteľovi v ňom nie sú. Nainštaluj ich do kontajnera: ' . tool_install_hint($tool) . ' (po novom vytvorení kontajnera treba znova – natrvalo ich pridaj do Dockerfile).';
    }
    return 'PHP (' . e(trim((string)@exec('whoami'))) . ') program <code>' . e($tool) . '</code> nenašlo. Výpis zo servera: <code>' . e(implode(' | ', $out)) . '</code>'
        . ($ob !== '' ? ' · open_basedir: <code>' . e($ob) . '</code>' : '');
}
function data_path(string $sub = ''): string { return rtrim(cfg('storage_path'), '/\\') . ($sub !== '' ? '/' . $sub : ''); }
function tmp_file(): string {
    $d = data_path('tmp');
    if (!is_dir($d)) mkdir($d, 0750, true);
    return $d . '/' . bin2hex(random_bytes(10));
}
/** Veľkosť jednej časti pri nahrávaní – podľa limitov servera (max. 8 MB). */
function chunk_size(): int {
    $toB = function ($v) { $v = trim((string)$v); $n = (float)$v; $u = strtolower(substr($v, -1));
        return (int)($u === 'g' ? $n * 1073741824 : ($u === 'm' ? $n * 1048576 : ($u === 'k' ? $n * 1024 : $n))); };
    $lim = array_filter([$toB(ini_get('upload_max_filesize')), $toB(ini_get('post_max_size'))], fn($x) => $x > 0);
    $min = $lim ? min($lim) : 2097152;
    return (int)max(262144, min(8 * 1048576, $min - 65536));
}

/* ================== Prístupové práva ==================
 * Vracia: ['row' => riadok|null, 'owner' => id vlastníka, 'perm' => owner|edit|view, 'share_root' => id zdieľanej položky]
 */
function folder_access(int $uid, ?int $id, bool $withDeleted = false): array {
    if (!$id) return ['row' => null, 'owner' => $uid, 'perm' => 'owner', 'share_root' => null];
    $f = q('SELECT * FROM ' . P . 'folders WHERE id = ?', [$id])->fetch();
    if (!$f || (!$withDeleted && $f['deleted_at'])) throw new RuntimeException('Zložka neexistuje.');
    if ((int)$f['user_id'] === $uid) { lock_guard((int)$f['id']); return ['row' => $f, 'owner' => $uid, 'perm' => 'owner', 'share_root' => null]; }
    if ($f['deleted_at']) throw new RuntimeException('Zložka neexistuje.');
    // hľadaj zdieľanie na tejto zložke alebo jej predkovi
    $cur = $f; $guard = 0;
    while ($cur && $guard++ < 100) {
        $perm = q('SELECT permission FROM ' . P . "user_shares WHERE item_type = 'd' AND item_id = ? AND target_id = ?", [$cur['id'], $uid])->fetchColumn();
        if ($perm) { lock_guard((int)$f['id']); return ['row' => $f, 'owner' => (int)$f['user_id'], 'perm' => $perm, 'share_root' => (int)$cur['id']]; }
        $cur = $cur['parent_id'] ? q('SELECT id, parent_id FROM ' . P . 'folders WHERE id = ?', [$cur['parent_id']])->fetch() : null;
    }
    throw new RuntimeException('Zložka neexistuje alebo k nej nemáš prístup.');
}
function file_access(int $uid, int $id, bool $withDeleted = false): array {
    $f = q('SELECT * FROM ' . P . 'files WHERE id = ?', [$id])->fetch();
    if (!$f || (!$withDeleted && $f['deleted_at'])) throw new RuntimeException('Súbor neexistuje.');
    if ($f['folder_id']) lock_guard((int)$f['folder_id']);
    if ((int)$f['user_id'] === $uid) return ['row' => $f, 'owner' => $uid, 'perm' => 'owner', 'share_root' => null];
    if ($f['deleted_at']) throw new RuntimeException('Súbor neexistuje.');
    $perm = q('SELECT permission FROM ' . P . "user_shares WHERE item_type = 'f' AND item_id = ? AND target_id = ?", [$id, $uid])->fetchColumn();
    if ($perm) return ['row' => $f, 'owner' => (int)$f['user_id'], 'perm' => $perm, 'share_root' => null];
    if ($f['folder_id']) {
        $a = folder_access($uid, (int)$f['folder_id']);
        return ['row' => $f, 'owner' => $a['owner'], 'perm' => $a['perm'], 'share_root' => $a['share_root']];
    }
    throw new RuntimeException('Súbor neexistuje alebo k nemu nemáš prístup.');
}
function need(array $acc, string $perm): array {
    if (PERM_LEVEL[$acc['perm']] < PERM_LEVEL[$perm]) {
        throw new RuntimeException($perm === 'owner' ? 'Túto akciu môže urobiť iba vlastník.' : 'Na túto akciu nemáš oprávnenie (iba na čítanie).');
    }
    return $acc;
}

/* ================== Strom zložiek ================== */
function breadcrumbs(int $uid, ?int $id): array {
    $crumbs = []; $guard = 0;
    $acc = $id ? folder_access($uid, $id) : null;
    while ($id && $guard++ < 100) {
        $f = q('SELECT id, name, parent_id FROM ' . P . 'folders WHERE id = ?', [$id])->fetch();
        if (!$f) break;
        array_unshift($crumbs, ['id' => (int)$f['id'], 'name' => $f['name']]);
        if ($acc && $acc['share_root'] && (int)$f['id'] === $acc['share_root']) break; // zdieľaný koreň
        $id = $f['parent_id'] ? (int)$f['parent_id'] : null;
    }
    return $crumbs;
}
/** zložka + všetky podzložky (bez zmazaných, ak $withDeleted = false) */
function descendants(int $owner, int $id, bool $withDeleted = false): array {
    $all = [$id]; $queue = [$id];
    while ($queue) {
        $in = implode(',', array_map('intval', $queue));
        $queue = array_map('intval', q('SELECT id FROM ' . P . "folders WHERE user_id = ? AND parent_id IN ($in)" . ($withDeleted ? '' : ' AND deleted_at IS NULL'), [$owner])->fetchAll(PDO::FETCH_COLUMN));
        $all = array_merge($all, $queue);
    }
    return $all;
}
function name_exists(int $owner, ?int $folder, string $name, string $type, int $exceptId = 0): bool {
    $sql = $type === 'd'
        ? 'SELECT id FROM ' . P . 'folders WHERE user_id = ? AND parent_id <=> ? AND name = ? AND id <> ? AND deleted_at IS NULL'
        : 'SELECT id FROM ' . P . 'files WHERE user_id = ? AND folder_id <=> ? AND name = ? AND id <> ? AND deleted_at IS NULL';
    return (bool)q($sql, [$owner, $folder, $name, $exceptId])->fetch();
}
function unique_name(int $owner, ?int $folder, string $name, string $type): string {
    if (!name_exists($owner, $folder, $name, $type)) return $name;
    $dot = $type === 'f' ? strrpos($name, '.') : false;
    $base = $dot ? substr($name, 0, $dot) : $name;
    $ext  = $dot ? substr($name, $dot) : '';
    for ($i = 1; $i < 1000; $i++) { $n = "$base ($i)$ext"; if (!name_exists($owner, $folder, $n, $type)) return $n; }
    return $base . ' ' . bin2hex(random_bytes(3)) . $ext;
}
/** vytvorí (alebo nájde) cestu podzložiek "A/B/C" pod $folder */
function ensure_path(int $owner, ?int $folder, string $relDir): ?int {
    foreach (array_filter(explode('/', trim(str_replace('\\', '/', $relDir), '/')), 'strlen') as $part) {
        $part = clean_name($part);
        $ex = q('SELECT id FROM ' . P . 'folders WHERE user_id = ? AND parent_id <=> ? AND name = ? AND deleted_at IS NULL', [$owner, $folder, $part])->fetchColumn();
        if (!$ex) {
            try { q('INSERT INTO ' . P . 'folders (user_id, parent_id, name) VALUES (?,?,?)', [$owner, $folder, $part]); $ex = db()->lastInsertId(); }
            catch (Throwable $e) { $ex = q('SELECT id FROM ' . P . 'folders WHERE user_id = ? AND parent_id <=> ? AND name = ? AND deleted_at IS NULL', [$owner, $folder, $part])->fetchColumn(); }
        }
        $folder = (int)$ex;
    }
    return $folder;
}

/* ================== Formát pre klienta ================== */
function owner_names(array $ids): array {
    $ids = array_values(array_unique(array_filter(array_map('intval', $ids))));
    if (!$ids) return [];
    $out = [];
    foreach (q('SELECT id, name FROM ' . P . 'users WHERE id IN (' . implode(',', $ids) . ')') as $r) $out[(int)$r['id']] = $r['name'];
    return $out;
}
function shared_flags(int $owner, array $fileIds, array $folderIds): array {
    $out = ['f' => [], 'd' => []];
    foreach (['f' => $fileIds, 'd' => $folderIds] as $t => $ids) {
        if (!$ids) continue;
        $in = implode(',', array_map('intval', $ids));
        foreach (q('SELECT item_id FROM ' . P . "shares WHERE item_type = '$t' AND item_id IN ($in) AND (expires_at IS NULL OR expires_at > NOW())
                    UNION SELECT item_id FROM " . P . "user_shares WHERE item_type = '$t' AND item_id IN ($in)") as $r) $out[$t][(int)$r['item_id']] = true;
    }
    return $out;
}
/** Štítky používateľa pre dané položky: ['f' => [id => [tag,..]], 'd' => [...]] */
function item_tags_for(int $uid, array $fileIds, array $folderIds): array {
    $out = ['f' => [], 'd' => []];
    foreach (['f' => $fileIds, 'd' => $folderIds] as $t => $ids) {
        if (!$ids) continue;
        foreach (array_chunk(array_map('intval', $ids), 1000) as $chunk) {
            $rows = q('SELECT it.item_id, tg.id, tg.name, tg.color FROM ' . P . 'item_tags it JOIN ' . P . "tags tg ON tg.id = it.tag_id
                       WHERE tg.user_id = ? AND it.item_type = '$t' AND it.item_id IN (" . implode(',', $chunk) . ') ORDER BY tg.name', [$uid])->fetchAll();
            foreach ($rows as $r) $out[$t][(int)$r['item_id']][] = ['id' => (int)$r['id'], 'name' => $r['name'], 'color' => $r['color']];
        }
    }
    return $out;
}
function valid_color(?string $c): ?string { return $c !== null && preg_match('/^#[0-9a-f]{6}$/i', $c) ? strtolower($c) : null; }

/* ---------- stĺpce v zozname (vyberá si každý používateľ podľa pohľadu) ---------- */
const LIST_COLUMNS = [
    'size' => 'Veľkosť', 'kind' => 'Druh', 'updated' => 'Zmenené', 'created' => 'Vytvorené', 'taken' => 'Dátum snímky',
    'location' => 'Umiestnenie', 'owner' => 'Vlastník', 'sharing' => 'Zdieľanie', 'versions' => 'Verzie', 'tags' => 'Štítky', 'deleted' => 'Zmazané',
    'activity' => 'Zmena', 'actor' => 'Kto', 'when' => 'Čas',
];
const LIST_VIEWS = [
    'folder' => 'Môj disk a zložky', 'recent' => 'Nedávne', 'starred' => 'S hviezdičkou', 'search' => 'Hľadanie', 'tag' => 'Štítky',
    'shared' => 'Zdieľané so mnou', 'byme' => 'Zdieľané mnou', 'dupes' => 'Duplicitné súbory', 'trash' => 'Kôš', 'activity' => 'Aktivita',
];
const DEFAULT_COLUMNS = [
    'folder' => ['kind', 'updated', 'size'], 'recent' => ['location', 'updated', 'size'], 'starred' => ['location', 'updated', 'size'],
    'search' => ['location', 'updated', 'size'], 'tag' => ['location', 'updated', 'size'], 'shared' => ['owner', 'updated', 'size'],
    'byme' => ['sharing', 'updated', 'size'], 'dupes' => ['location', 'created', 'size'], 'trash' => ['location', 'deleted', 'size'],
    'activity' => ['activity', 'actor', 'when', 'location'],
];
function user_prefs(?array $u): array {
    $p = $u && !empty($u['prefs']) ? json_decode((string)$u['prefs'], true) : null;
    return is_array($p) ? $p : [];
}
/** Nastavenia vzhľadu a ovládania (téma, farba, hustota, zoznam/mriežka, triedenie, šírky stĺpcov…) – na serveri, nie v zariadení. */
const UI_ACCENTS = ['blue' => '#1a73e8', 'green' => '#188038', 'purple' => '#7c4dff', 'red' => '#d93025', 'orange' => '#e8710a', 'teal' => '#00897b', 'pink' => '#d01884'];
function ui_clean(array $v): array {
    $out = [];
    $str = fn($x, $re) => is_string($x) && preg_match($re, $x) ? $x : null;
    $map = function ($x, callable $f, int $max = 400) { if (!is_array($x)) return null; $r = []; foreach ($x as $k => $y) { if (count($r) >= $max) break; $k = (string)$k; if (strlen($k) > 60 || !preg_match('/^[\w:.-]+$/', $k)) continue; $y = $f($y); if ($y !== null) $r[$k] = $y; } return $r; };
    foreach ($v as $k => $x) {
        $c = match ($k) {
            'theme' => in_array($x, ['light', 'dark', 'auto'], true) ? $x : null,
            'accent' => isset(UI_ACCENTS[$x]) ? $x : null,
            'density' => in_array($x, ['compact', 'normal', 'comfy'], true) ? $x : null,
            'thumbs' => in_array($x, ['s', 'm', 'l'], true) ? $x : null,
            'anim' => in_array($x, ['on', 'off', 'auto'], true) ? $x : null,
            'swipe' => is_bool($x) ? $x : null,
            'dblopen' => is_bool($x) ? $x : null,
            'infop' => is_bool($x) ? $x : null,
            'bnav' => is_bool($x) ? $x : null,
            'layout', 'playout' => $str($x, '/^(list|grid|photos)$/'),
            'sort', 'psort' => $str($x, '/^[a-z_]{1,20}$/'),
            'dir', 'pdir' => $str($x, '/^(asc|desc)$/'),
            'layouts' => $map($x, fn($y) => in_array($y, ['list', 'grid', 'photos'], true) ? $y : null, 1000),
            'colw' => $map($x, fn($y) => is_numeric($y) ? max(40, min(1200, (int)$y)) : null, 40),
            'side' => $map($x, fn($y) => is_bool($y) ? $y : null, 20),
            'notif' => is_int($x) && $x >= 0 ? $x : null,
            'migrated' => $x ? 1 : null,
            default => null,
        };
        if ($c !== null) $out[$k] = $c;
    }
    return $out;
}
function ui_prefs(?array $u): array {
    $p = user_prefs($u)['ui'] ?? [];
    return is_array($p) ? ui_clean($p) : [];
}
/** Cesty k zložkám používateľa (id → „Môj disk / A / B“), 0 = koreň. */
function folder_paths(int $uid, array $ids): array {
    $all = q('SELECT id, parent_id, name FROM ' . P . 'folders WHERE user_id = ? AND deleted_at IS NULL', [$uid])->fetchAll();
    $by = []; foreach ($all as $r) $by[(int)$r['id']] = $r;
    $memo = [0 => 'Môj disk'];
    $path = function (int $id, int $depth = 0) use (&$path, &$memo, $by): string {
        if (isset($memo[$id])) return $memo[$id];
        $r = $by[$id] ?? null;
        if (!$r || $depth > 100) return $memo[$id] = 'Môj disk';
        return $memo[$id] = $path((int)($r['parent_id'] ?? 0), $depth + 1) . ' / ' . $r['name'];
    };
    $out = [];
    foreach ($ids as $id) $out[(int)$id] = $path((int)$id);
    return $out;
}

function rows_out(int $uid, array $folders, array $files, array $extra = []): array {
    try { $tags = item_tags_for($uid, array_map(fn($f) => (int)$f['id'], $files), array_map(fn($f) => (int)$f['id'], $folders)); }
    catch (Throwable $e) { $tags = ['f' => [], 'd' => []]; }
    $owners = owner_names(array_merge(array_column($folders, 'user_id'), array_column($files, 'user_id')));
    $sh = shared_flags($uid, array_map(fn($f) => (int)$f['id'], array_filter($files, fn($f) => (int)$f['user_id'] === $uid)),
                             array_map(fn($f) => (int)$f['id'], array_filter($folders, fn($f) => (int)$f['user_id'] === $uid)));
    $out = [];
    foreach ($folders as $d) {
        $out[] = ['type' => 'd', 'id' => (int)$d['id'], 'name' => $d['name'], 'starred' => (bool)$d['starred'], 'updated' => $d['updated_at'],
                  'count' => isset($d['cnt']) ? (int)$d['cnt'] : null, 'shared' => isset($sh['d'][(int)$d['id']]),
                  'act' => $extra['act']['d'][(int)$d['id']] ?? null,
                  'locked' => folder_is_locked((int)$d['id']), 'unlocked' => folder_is_locked((int)$d['id']) && folder_unlocked((int)$d['id']),
                  'lock_mode' => folder_is_locked((int)$d['id']) ? folder_lock_mode((int)$d['id']) : null,
                  'owner' => (int)$d['user_id'] === $uid ? null : ($owners[(int)$d['user_id']] ?? '?'),
                  'perm' => $extra['perm'][$d['id']] ?? ((int)$d['user_id'] === $uid ? 'owner' : ($extra['default_perm'] ?? 'view')),
                  'deleted' => $d['deleted_at'] ?? null, 'color' => $d['color'] ?? null, 'tags' => $tags['d'][(int)$d['id']] ?? [],
                  'share_info' => $extra['si']['d'][(int)$d['id']] ?? null, 'created' => $d['created_at'] ?? null,
                  'path' => isset($extra['paths']) && (int)$d['user_id'] === $uid ? ($extra['paths'][(int)($d['parent_id'] ?? 0)] ?? null) : null];
    }
    foreach ($files as $f) {
        $out[] = ['type' => 'f', 'id' => (int)$f['id'], 'name' => $f['name'], 'size' => (int)$f['size'], 'mime' => $f['mime'],
                  'starred' => (bool)$f['starred'], 'updated' => $f['updated_at'], 'taken' => $f['taken_at'] ?? null,
                  'folder_id' => $f['folder_id'] ? (int)$f['folder_id'] : null,
                  'thumb' => is_thumbable($f['mime']) || ($vt = video_thumb_missing($f)) === false, 'vthumb' => !empty($vt), 'shared' => isset($sh['f'][(int)$f['id']]),
                  'versions' => isset($f['vcnt']) ? (int)$f['vcnt'] : 0,
                  'owner' => (int)$f['user_id'] === $uid ? null : ($owners[(int)$f['user_id']] ?? '?'),
                  'perm' => $extra['fperm'][$f['id']] ?? ((int)$f['user_id'] === $uid ? 'owner' : ($extra['default_perm'] ?? 'view')),
                  'deleted' => $f['deleted_at'] ?? null, 'color' => $f['color'] ?? null, 'tags' => $tags['f'][(int)$f['id']] ?? [],
                  'share_info' => $extra['si']['f'][(int)$f['id']] ?? null, 'dup' => $extra['dup'][(int)$f['id']] ?? null, 'act' => $extra['act']['f'][(int)$f['id']] ?? null,
                  'created' => $f['created_at'] ?? null, 'snip' => $extra['snip'][(int)$f['id']] ?? null,
                  'path' => isset($extra['dup'][(int)$f['id']]) ? $extra['dup'][(int)$f['id']]['path']
                      : (isset($extra['paths']) && (int)$f['user_id'] === $uid ? ($extra['paths'][(int)($f['folder_id'] ?? 0)] ?? null) : null)];
    }
    return $out;
}

/* ================== Ukladanie súborov a verzie ================== */
function photo_date(string $path, string $mime): ?string {
    if (str_starts_with($mime, 'video/') && ($probe = ffmpeg_bin('ffprobe'))) { // dátum natočenia videa
        $out = [];
        @exec(escapeshellarg($probe) . ' -v quiet -show_entries format_tags=creation_time -of default=nw=1:nk=1 ' . escapeshellarg($path) . ' 2>' . null_dev(), $out);
        if (!empty($out[0]) && ($t = strtotime($out[0])) && $t > 631152000) return date('Y-m-d H:i:s', $t);
        return null;
    }
    if (is_heic($mime)) $ex = heic_exif($path);
    elseif ($mime !== 'image/jpeg' || !function_exists('exif_read_data')) return null;
    else $ex = @exif_read_data($path);
    $d = $ex['DateTimeOriginal'] ?? $ex['DateTime'] ?? null;
    if (!$d || !preg_match('/^(\d{4}):(\d{2}):(\d{2}) (\d{2}):(\d{2}):(\d{2})/', $d, $m) || $m[1] < 1990) return null;
    return "$m[1]-$m[2]-$m[3] $m[4]:$m[5]:$m[6]";
}
/**
 * Presunie hotový súbor do úložiska vlastníka (a zašifruje ho). Ak súbor s rovnakým názvom existuje, uloží sa nová verzia;
 * ak má rovnaký obsah, nič sa nemení.
 * @return array{id:int,name:string,versioned:bool,size:int,unchanged?:bool}
 */
function store_file(int $owner, ?int $folder, string $name, string $src, bool $isUploaded): array {
    $r = store_file_inner($owner, $folder, $name, $src, $isUploaded);
    if (!empty($r['id']) && empty($r['unchanged'])) {
        $fid = (int)$r['id'];
        $act = $GLOBALS['CLOUD_ACT_HINT'] ?? ($r['versioned'] ? 'update' : 'upload');
        activity_by_id($act, 'f', $fid, ['size' => (int)$r['size']]);
        defer_task(function () use ($fid) { // miniatúra hneď po nahratí, nie až pri prvom zobrazení
            $row = q('SELECT * FROM ' . P . 'files WHERE id = ?', [$fid])->fetch();
            if ($row && is_thumbable($row['mime'])) {
                @unlink(data_path('thumbs/' . (int)$row['user_id'] . '/' . $row['stored_name'] . '.jpg'));
                thumb_ensure($row);
            }
            if ($row && content_index_on()) { try { index_file_text($row); } catch (Throwable $e) {} }
        });
    }
    return $r;
}
function store_file_inner(int $owner, ?int $folder, string $name, string $src, bool $isUploaded): array {
    // 1) dočasný súbor s otvoreným textom
    $plain = tmp_file();
    $ok = $isUploaded ? move_uploaded_file($src, $plain) : rename($src, $plain);
    if (!$ok) throw new RuntimeException('Nepodarilo sa uložiť súbor.');
    try {
        $size = filesize($plain);
        $mime = (new finfo(FILEINFO_MIME_TYPE))->file($plain) ?: 'application/octet-stream';
        if (!str_starts_with($mime, 'image/') && ($hm = sniff_heic($plain))) $mime = $hm; // HEIC zo starších systémov
        $taken = photo_date($plain, $mime);
        $sha = hash_file('sha256', $plain);

        $ex = q('SELECT * FROM ' . P . 'files WHERE user_id = ? AND folder_id <=> ? AND name = ? AND deleted_at IS NULL LIMIT 1', [$owner, $folder, $name])->fetch();
        // rovnaký obsah už existuje → nevytváraj zbytočnú verziu
        if ($ex && (int)$ex['size'] === $size) {
            $exSha = $ex['sha256'] ?? null;
            if (!$exSha) { try { $exSha = stored_sha256($ex); q('UPDATE ' . P . 'files SET sha256 = ? WHERE id = ?', [$exSha, $ex['id']]); } catch (Throwable $e) { $exSha = null; } }
            if ($exSha === $sha) return ['id' => (int)$ex['id'], 'name' => $name, 'versioned' => false, 'unchanged' => true, 'size' => $size];
        }

        // 2) uloženie (šifrované alebo nie)
        $stored = bin2hex(random_bytes(20));
        $dest = storage_dir($owner) . '/' . $stored;
        $encKey = null;
        if (crypto_enabled()) {
            [$raw, $encKey] = crypto_new_file_key();
            crypto_encrypt_file($plain, $dest, $raw);
        } elseif (!rename($plain, $dest)) {
            throw new RuntimeException('Nepodarilo sa uložiť súbor.');
        }
    } finally {
        if (is_file($plain)) @unlink($plain);
    }

    if ($ex) {
        q('INSERT INTO ' . P . 'file_versions (file_id, user_id, stored_name, size, mime, enc_key, sha256, created_at) VALUES (?,?,?,?,?,?,?,?)',
          [$ex['id'], $owner, $ex['stored_name'], $ex['size'], $ex['mime'], $ex['enc_key'] ?? null, $ex['sha256'] ?? null, $ex['updated_at']]);
        q('UPDATE ' . P . 'files SET stored_name = ?, size = ?, mime = ?, enc_key = ?, sha256 = ?, taken_at = COALESCE(?, taken_at), updated_at = NOW() WHERE id = ?',
          [$stored, $size, $mime, $encKey, $sha, $taken, $ex['id']]);
        @unlink(data_path('thumbs/' . $owner . '/' . $ex['stored_name'] . '.jpg'));
        prune_versions((int)$ex['id'], $owner);
        $id = (int)$ex['id'];
        $versioned = true;
    } else {
        q('INSERT INTO ' . P . 'files (user_id, folder_id, name, stored_name, size, mime, enc_key, sha256, taken_at) VALUES (?,?,?,?,?,?,?,?,?)',
          [$owner, $folder, $name, $stored, $size, $mime, $encKey, $sha, $taken]);
        $id = (int)db()->lastInsertId();
        $versioned = false;
    }
    if ($folder) q('UPDATE ' . P . 'folders SET updated_at = NOW() WHERE id = ?', [$folder]);
    return ['id' => $id, 'name' => $name, 'versioned' => $versioned, 'size' => $size];
}
/** Ako dlho si používateľ necháva staré verzie (dni od vzniku verzie); 0 = bez časového limitu. */
function version_days(array $u): int {
    $d = (int)(user_prefs($u)['version_days'] ?? 0);
    return $d > 0 ? max(1, min(3650, $d)) : 0;
}
/** Koľko hodín vopred upozorniť, že sa verzia zmaže (podľa nastavenej doby uchovávania). */
function version_warn_hours(int $days): int { return $days >= 7 ? 72 : ($days >= 2 ? 24 : 6); }
/** Upozornenie vlastníkovi: ktoré verzie ktorých súborov sa čoskoro zmažú (každá verzia sa ohlási iba raz). */
function warn_versions(int $uid, int $days): int {
    $h = version_warn_hours($days);
    $rows = q('SELECT v.id, v.file_id, v.versioned_at, f.name, f.folder_id FROM ' . P . 'file_versions v JOIN ' . P . 'files f ON f.id = v.file_id
               WHERE v.user_id = ? AND v.warned_at IS NULL AND f.deleted_at IS NULL
                 AND v.versioned_at < (NOW() - INTERVAL ' . ($days * 24 - $h) . ' HOUR) AND v.versioned_at >= (NOW() - INTERVAL ' . $days . ' DAY)
               ORDER BY v.versioned_at LIMIT 500', [$uid])->fetchAll();
    if (!$rows) return 0;
    $files = []; $first = null;
    foreach ($rows as $r) {
        $files[$r['file_id']] ??= ['name' => $r['name'], 'n' => 0, 'folder' => $r['folder_id']];
        $files[$r['file_id']]['n']++;
        $first ??= $r;
    }
    $when = date('j. n. Y \o G:i', strtotime($first['versioned_at']) + $days * 86400);
    $parts = [];
    foreach (array_slice($files, 0, 6, true) as $f) $parts[] = $f['name'] . ' (' . $f['n'] . ' ' . ($f['n'] === 1 ? 'verzia' : ($f['n'] < 5 ? 'verzie' : 'verzií')) . ')';
    if (count($files) > 6) $parts[] = 'a ďalšie súbory (' . (count($files) - 6) . ')';
    $n = count($rows);
    notify($uid, 'version', ($n === 1 ? 'Stará verzia sa čoskoro zmaže' : $n . ' starých verzií sa čoskoro zmaže'),
        implode(', ', $parts) . ' – prvá sa zmaže ' . $when . '. Ak ju chceš ponechať, obnov ju alebo stiahni, prípadne predĺž dobu v Môj účet → Verzie súborov.',
        'index.php#' . ($first['folder_id'] ? 'folder/' . (int)$first['folder_id'] : '') . '?ver=' . (int)$first['file_id']);
    q('UPDATE ' . P . 'file_versions SET warned_at = NOW() WHERE id IN (' . implode(',', array_map(fn($r) => (int)$r['id'], $rows)) . ')');
    return $n;
}
/** Zmaže verzie staršie, ako si ich vlastník nastavil uchovávať (počíta sa od vzniku verzie). */
function expire_versions(?int $onlyUser = null): int {
    $n = 0;
    $users = q('SELECT id, prefs FROM ' . P . "users WHERE prefs LIKE '%version_days%'" . ($onlyUser ? ' AND id = ' . (int)$onlyUser : ''))->fetchAll();
    foreach ($users as $u) {
        $days = version_days($u); if (!$days) continue;
        try { warn_versions((int)$u['id'], $days); } catch (Throwable $e) { error_log('[cloud] warn_versions: ' . $e->getMessage()); }
        $old = q('SELECT id, stored_name FROM ' . P . 'file_versions WHERE user_id = ? AND versioned_at < (NOW() - INTERVAL ' . $days . ' DAY) LIMIT 2000', [$u['id']])->fetchAll();
        foreach ($old as $v) {
            @unlink(storage_dir((int)$u['id']) . '/' . $v['stored_name']);
            q('DELETE FROM ' . P . 'file_versions WHERE id = ?', [$v['id']]);
            $n++;
        }
    }
    return $n;
}
function prune_versions(int $fileId, int $owner): void {
    $max = max(0, (int)setting('max_versions', '10'));
    $old = q('SELECT id, stored_name FROM ' . P . 'file_versions WHERE file_id = ? ORDER BY created_at DESC, id DESC LIMIT 1000 OFFSET ' . $max, [$fileId])->fetchAll();
    foreach ($old as $v) {
        @unlink(storage_dir($owner) . '/' . $v['stored_name']);
        q('DELETE FROM ' . P . 'file_versions WHERE id = ?', [$v['id']]);
    }
}

/* ================== Kôš ================== */
function trash_folder(int $owner, int $id): void {
    $ids = implode(',', descendants($owner, $id));
    q('UPDATE ' . P . "folders SET deleted_at = NOW(), trash_root = (id = ?) WHERE user_id = ? AND id IN ($ids) AND deleted_at IS NULL", [$id, $owner]);
    q('UPDATE ' . P . "files SET deleted_at = NOW(), trash_root = 0 WHERE user_id = ? AND folder_id IN ($ids) AND deleted_at IS NULL", [$owner]);
}
function trash_file(int $owner, int $id): void {
    q('UPDATE ' . P . 'files SET deleted_at = NOW(), trash_root = 1 WHERE id = ? AND user_id = ?', [$id, $owner]);
}
function restore_item(int $owner, string $type, int $id): void {
    if ($type === 'f') {
        $f = q('SELECT * FROM ' . P . 'files WHERE id = ? AND user_id = ? AND trash_root = 1', [$id, $owner])->fetch();
        if (!$f) throw new RuntimeException('Položka nie je v koši.');
        $folder = $f['folder_id'] ? (int)$f['folder_id'] : null;
        if ($folder && q('SELECT deleted_at FROM ' . P . 'folders WHERE id = ?', [$folder])->fetchColumn() !== null) $folder = null;
        if ($folder && !q('SELECT id FROM ' . P . 'folders WHERE id = ?', [$folder])->fetch()) $folder = null;
        q('UPDATE ' . P . 'files SET deleted_at = NULL, trash_root = 0, folder_id = ?, name = ? WHERE id = ?', [$folder, unique_name($owner, $folder, $f['name'], 'f'), $id]);
        return;
    }
    $d = q('SELECT * FROM ' . P . 'folders WHERE id = ? AND user_id = ? AND trash_root = 1', [$id, $owner])->fetch();
    if (!$d) throw new RuntimeException('Položka nie je v koši.');
    // zbieraj podstrom zmazaný spolu s touto zložkou (nie samostatne zmazané podpoložky)
    $all = [$id]; $queue = [$id];
    while ($queue) {
        $in = implode(',', $queue);
        $queue = array_map('intval', q('SELECT id FROM ' . P . "folders WHERE user_id = ? AND parent_id IN ($in) AND deleted_at IS NOT NULL AND trash_root = 0", [$owner])->fetchAll(PDO::FETCH_COLUMN));
        $all = array_merge($all, $queue);
    }
    $in = implode(',', $all);
    $parent = $d['parent_id'] ? (int)$d['parent_id'] : null;
    if ($parent) {
        $pd = q('SELECT deleted_at FROM ' . P . 'folders WHERE id = ?', [$parent])->fetch();
        if (!$pd || $pd['deleted_at']) $parent = null;
    }
    $newName = unique_name($owner, $parent, $d['name'], 'd'); // pred obnovením, aby nenašla sama seba
    q('UPDATE ' . P . "files SET deleted_at = NULL WHERE user_id = ? AND folder_id IN ($in) AND trash_root = 0 AND deleted_at IS NOT NULL", [$owner]);
    q('UPDATE ' . P . "folders SET deleted_at = NULL, trash_root = 0 WHERE user_id = ? AND id IN ($in)", [$owner]);
    q('UPDATE ' . P . 'folders SET parent_id = ?, name = ? WHERE id = ?', [$parent, $newName, $id]);
}
/** Natrvalo zmaže súbor (aj verzie, miniatúry, zdieľania) */
function purge_file(array $f): void { purge_files([$f]); }
/** Natrvalé zmazanie viacerých súborov naraz (dávkovo – rýchle aj pre tisícky súborov). */
function purge_files(array $files): void {
    @set_time_limit(600);
    foreach (array_chunk($files, 500) as $chunk) {
        $ids = array_map(fn($f) => (int)$f['id'], $chunk);
        $in = implode(',', $ids);
        $owners = [];
        foreach ($chunk as $f) {
            $owner = (int)$f['user_id'];
            $owners[(int)$f['id']] = $owner;
            @unlink(storage_dir($owner) . '/' . $f['stored_name']);
            @unlink(data_path('thumbs/' . $owner . '/' . $f['stored_name'] . '.jpg'));
        }
        foreach (q('SELECT file_id, stored_name FROM ' . P . "file_versions WHERE file_id IN ($in)")->fetchAll() as $v) {
            @unlink(storage_dir($owners[(int)$v['file_id']]) . '/' . $v['stored_name']);
        }
        q('DELETE FROM ' . P . "file_versions WHERE file_id IN ($in)");
        q('DELETE FROM ' . P . "shares WHERE item_type = 'f' AND item_id IN ($in)");
        q('DELETE FROM ' . P . "user_shares WHERE item_type = 'f' AND item_id IN ($in)");
        try { q('DELETE FROM ' . P . "item_tags WHERE item_type = 'f' AND item_id IN ($in)"); } catch (Throwable $e) {}
        q('DELETE FROM ' . P . "files WHERE id IN ($in)");
    }
}
function purge_folder(int $owner, int $id): void {
    $ids = descendants($owner, $id, true);
    $in = implode(',', $ids);
    purge_files(q('SELECT id, user_id, stored_name FROM ' . P . "files WHERE user_id = ? AND folder_id IN ($in)", [$owner])->fetchAll());
    q('DELETE FROM ' . P . "shares WHERE item_type = 'd' AND item_id IN ($in)");
    q('DELETE FROM ' . P . "user_shares WHERE item_type = 'd' AND item_id IN ($in)");
    try { q('DELETE FROM ' . P . "item_tags WHERE item_type = 'd' AND item_id IN ($in)"); } catch (Throwable $e) {}
    delete_folder_rows($owner, [$id]);
}

/** Zmaže riadky zložiek po úrovniach od najhlbšej – inak MySQL narazí na limit kaskády (15 úrovní). */
function delete_folder_rows(int $owner, array $roots): void {
    $levels = []; $level = array_map('intval', $roots);
    while ($level) {
        $levels[] = $level;
        $in = implode(',', $level);
        $level = array_map('intval', q('SELECT id FROM ' . P . "folders WHERE user_id = ? AND parent_id IN ($in)", [$owner])->fetchAll(PDO::FETCH_COLUMN));
    }
    foreach (array_reverse($levels) as $lv) {
        foreach (array_chunk($lv, 500) as $chunk) {
            q('DELETE FROM ' . P . 'folders WHERE user_id = ? AND id IN (' . implode(',', $chunk) . ')', [$owner]);
        }
    }
}
function purge_trash(int $owner, ?int $olderThanDays = null): int {
    $cond = $olderThanDays !== null ? ' AND deleted_at < (NOW() - INTERVAL ' . (int)$olderThanDays . ' DAY)' : '';
    $n = 0;
    foreach (q('SELECT id FROM ' . P . "folders WHERE user_id = ? AND trash_root = 1 AND deleted_at IS NOT NULL$cond", [$owner])->fetchAll(PDO::FETCH_COLUMN) as $id) { purge_folder($owner, (int)$id); $n++; }
    $files = q('SELECT id, user_id, stored_name FROM ' . P . "files WHERE user_id = ? AND trash_root = 1 AND deleted_at IS NOT NULL$cond", [$owner])->fetchAll();
    purge_files($files); $n += count($files);
    return $n;
}

/** Doplní kontrolný súčet (SHA-256) starším súborom – potrebné pre hľadanie duplicít. */
function backfill_hashes(?int $uid, float $seconds, int $maxSize = 0): int {
    $t0 = microtime(true); $n = 0;
    @set_time_limit(0); // veľké videá sa na Raspberry Pi kontrolujú aj minútu
    $rows = q('SELECT * FROM ' . P . 'files WHERE sha256 IS NULL AND deleted_at IS NULL' . ($uid ? ' AND user_id = ' . (int)$uid : '')
        . ($maxSize > 0 ? ' AND size <= ' . $maxSize : '') . ' ORDER BY size LIMIT 500')->fetchAll();
    foreach ($rows as $r) {
        if (microtime(true) - $t0 > $seconds) break;
        try { q('UPDATE ' . P . 'files SET sha256 = ? WHERE id = ?', [stored_sha256($r), $r['id']]); $n++; } catch (Throwable $e) {
            q("UPDATE " . P . "files SET sha256 = '' WHERE id = ?", [$r['id']]); // poškodený súbor – nezdržiavať ďalšie pokusy
        }
    }
    return $n;
}

/** Upozornenie administrátorov, keď na disku servera dochádza miesto (najviac raz za 12 h). */
function check_disk_warning(): void {
    $path = (string)cfg('storage_path');
    $tot = @disk_total_space($path); $free = @disk_free_space($path);
    if (!$tot || $free === false) return;
    $pct = 1 - $free / $tot;
    $warned = (int)setting('disk_warned_at', '0');
    if ($pct >= 0.9 || $free < 2 * 1073741824) {
        if (time() - $warned < 12 * 3600) return;
        setting_set('disk_warned_at', (string)time());
        $msg = 'Na disku servera zostáva ' . format_bytes((int)$free) . ' z ' . format_bytes((int)$tot) . ' (' . round($pct * 100) . ' % zaplnené).';
        notify_admins('disk', 'Na serveri dochádza miesto', $msg, 'admin.php');
        foreach (q("SELECT email, name FROM " . P . "users WHERE role = 'admin' AND is_active = 1")->fetchAll() as $a) {
            send_mail($a['email'], 'Na serveri dochádza miesto – ' . cfg('app_name'), 'Dochádza miesto na disku',
                '<p>' . e($msg) . '</p><p>Keď sa disk zaplní, nahrávanie prestane fungovať. Uvoľni miesto (kôš, staré verzie, duplicity) alebo pridaj väčší disk.</p>',
                'Otvoriť administráciu', public_url() . '/admin.php');
        }
    } elseif ($warned && $pct < 0.85) {
        setting_set('disk_warned_at', '0');
    }
}

/* ================== Denná údržba ================== */
function housekeeping(): void {
    setting_set('housekeeping_day', date('Y-m-d'));
    try { check_disk_warning(); } catch (Throwable $e) {}
    try { backfill_hashes(null, 120); } catch (Throwable $e) {}
    try { backfill_thumbs(120); } catch (Throwable $e) {}
    try { backfill_text(120); } catch (Throwable $e) {}
    try { q('DELETE FROM ' . P . 'activity WHERE created_at < NOW() - INTERVAL ' . ACTIVITY_DAYS . ' DAY'); } catch (Throwable $e) {}
    try { send_due_digests(); } catch (Throwable $e) {}
    try { expire_versions(); } catch (Throwable $e) {}
    try { trash_tick(); } catch (Throwable $e) { error_log('[cloud] kôš: ' . $e->getMessage()); }
    // nová verzia servera → upozorni administrátorov
    try {
        require_once __DIR__ . '/updater.php';
        $rel = gh_releases('server-v')[0] ?? null;
        if ($rel && version_compare($rel['version'], APP_VERSION, '>') && setting('notified_version') !== $rel['version']) {
            setting_set('notified_version', $rel['version']);
            notify_admins('update', 'Dostupná aktualizácia servera ' . $rel['version'], 'Nainštalovaná je ' . APP_VERSION . '. Aktualizuješ ju jedným tlačidlom.', 'admin.php?tab=update');
        }
    } catch (Throwable $e) {}
    // nedokončené nahrávania starších ako 3 dni
    foreach (q('SELECT id FROM ' . P . 'uploads WHERE updated_at < (NOW() - INTERVAL 3 DAY)')->fetchAll(PDO::FETCH_COLUMN) as $id) {
        @unlink(data_path('tmp/chunks/' . $id));
        q('DELETE FROM ' . P . 'uploads WHERE id = ?', [$id]);
    }
    q('DELETE FROM ' . P . 'tokens WHERE expires_at < (NOW() - INTERVAL 7 DAY)');
    q('DELETE FROM ' . P . 'password_resets WHERE expires_at < (NOW() - INTERVAL 7 DAY)');
    q('DELETE FROM ' . P . 'sessions WHERE (revoked = 1 AND last_seen < (NOW() - INTERVAL 30 DAY)) OR last_seen < (NOW() - INTERVAL ' . (int)ceil(cfg('session_lifetime', 1209600) / 86400) . ' DAY)');
    q('DELETE FROM ' . P . 'log WHERE created_at < (NOW() - INTERVAL 365 DAY)');
    // denný snímok využitia (pre graf v administrácii)
    $bytes = (int)q('SELECT COALESCE(SUM(size),0) FROM ' . P . 'files')->fetchColumn() + (int)q('SELECT COALESCE(SUM(size),0) FROM ' . P . 'file_versions')->fetchColumn();
    q('INSERT INTO ' . P . 'usage_daily (day, bytes, files, users) VALUES (CURDATE(), ?, (SELECT COUNT(*) FROM ' . P . 'files), (SELECT COUNT(*) FROM ' . P . 'users))
       ON DUPLICATE KEY UPDATE bytes = VALUES(bytes), files = VALUES(files), users = VALUES(users)', [$bytes]);
}

/* ================== Sťahovanie, miniatúry, ZIP ================== */
function send_file(string $path, string $name, string $mime, bool $inline): never {
    $size = filesize($path);
    $start = 0; $end = $size - 1;
    // PDF prehliadač v Chrome nefunguje v sandboxe; ostatné súbory izolujeme
    if (!($inline && $mime === 'application/pdf')) {
        header("Content-Security-Policy: sandbox; default-src 'none'; img-src 'self'; media-src 'self'; style-src 'unsafe-inline'");
    }
    header('Accept-Ranges: bytes');
    header('Content-Type: ' . ($inline ? $mime : 'application/octet-stream'));
    $ascii = preg_replace('/[^\x20-\x7E]|["\\\\]/', '_', $name);
    header('Content-Disposition: ' . ($inline ? 'inline' : 'attachment') . '; filename="' . $ascii . '"; filename*=UTF-8\'\'' . rawurlencode($name));
    header('Cache-Control: private, no-store'); // nič sa neukladá na disk zariadenia
    if (isset($_SERVER['HTTP_RANGE']) && preg_match('/bytes=(\d*)-(\d*)/', $_SERVER['HTTP_RANGE'], $m)) {
        if ($m[1] === '' && $m[2] !== '') { $start = max(0, $size - (int)$m[2]); }
        else { $start = (int)$m[1]; if ($m[2] !== '') $end = min((int)$m[2], $size - 1); }
        if ($start > $end || $start >= $size) { http_response_code(416); header("Content-Range: bytes */$size"); exit; }
        http_response_code(206);
        header("Content-Range: bytes $start-$end/$size");
    }
    header('Content-Length: ' . ($end - $start + 1));
    while (ob_get_level()) ob_end_clean();
    $fp = fopen($path, 'rb');
    fseek($fp, $start);
    $left = $end - $start + 1;
    while ($left > 0 && !feof($fp) && !connection_aborted()) {
        $chunk = fread($fp, (int)min(1048576, $left));
        echo $chunk; flush();
        $left -= strlen($chunk);
    }
    fclose($fp);
    exit;
}
/** Pošle uložený súbor (rozšifruje ho za behu; podporuje Range pre video a pokračovanie sťahovania). */
function send_stored(array $row, string $name, bool $inline): never {
    $key = row_key($row);
    if ($key === null) send_file(stored_path($row), $name, $row['mime'], $inline);
    $size = (int)$row['size'];
    $start = 0; $end = $size - 1;
    $mime = $row['mime'];
    if (!($inline && $mime === 'application/pdf')) {
        header("Content-Security-Policy: sandbox; default-src 'none'; img-src 'self'; media-src 'self'; style-src 'unsafe-inline'");
    }
    header('Accept-Ranges: bytes');
    header('Content-Type: ' . ($inline ? $mime : 'application/octet-stream'));
    $ascii = preg_replace('/[^\x20-\x7E]|["\\\\]/', '_', $name);
    header('Content-Disposition: ' . ($inline ? 'inline' : 'attachment') . '; filename="' . $ascii . '"; filename*=UTF-8\'\'' . rawurlencode($name));
    header('Cache-Control: private, no-store'); // nič sa neukladá na disk zariadenia
    if ($size > 0 && isset($_SERVER['HTTP_RANGE']) && preg_match('/bytes=(\d*)-(\d*)/', $_SERVER['HTTP_RANGE'], $m)) {
        if ($m[1] === '' && $m[2] !== '') { $start = max(0, $size - (int)$m[2]); }
        else { $start = (int)$m[1]; if ($m[2] !== '') $end = min((int)$m[2], $size - 1); }
        if ($start > $end || $start >= $size) { http_response_code(416); header("Content-Range: bytes */$size"); exit; }
        http_response_code(206);
        header("Content-Range: bytes $start-$end/$size");
    }
    header('Content-Length: ' . max(0, $end - $start + 1));
    while (ob_get_level()) ob_end_clean();
    if ($size > 0) {
        @set_time_limit(0);
        crypto_decrypt_range(stored_path($row), $key, $size, $start, $end, function ($d) { echo $d; flush(); return !connection_aborted(); });
    }
    exit;
}

function safe_inline(string $mime): bool {
    return (bool)preg_match('#^(image/(jpeg|png|gif|webp|bmp)|video/|audio/|application/pdf$|text/plain$)#', $mime);
}
/** Snímka z videa (ffmpeg) ako JPEG. */
function make_video_thumb(string $src, string $dst, int $max): bool {
    $ff = ffmpeg_bin(); if (!$ff) return false;
    $tmp = $dst . '.v.jpg';
    foreach (['1', '0'] as $ss) {
        @exec(escapeshellarg($ff) . ' -v quiet -y -ss ' . $ss . ' -i ' . escapeshellarg($src) . ' -frames:v 1 -vf ' . escapeshellarg("scale='min($max,iw)':-2") . ' -q:v 4 -f image2 ' . escapeshellarg($tmp) . ' 2>' . null_dev(), $o, $rc);
        if (is_file($tmp) && filesize($tmp) > 0) return rename($tmp, $dst);
    }
    @unlink($tmp);
    return false;
}
function make_thumb(string $src, string $dst, int $max): bool {
    if (is_file($src) && sniff_heic($src) && heic_server()) { // HEIC cez Imagick, ak ho hosting má
        try { $im = new \Imagick($src); $im->autoOrient(); $im->thumbnailImage($max, $max, true); $im->setImageFormat('jpeg'); $im->setImageCompressionQuality(80); $ok = $im->writeImage($dst); $im->clear(); return $ok; } catch (Throwable $e) { return false; }
    }
    if (!function_exists('imagecreatefromstring') || !is_file($src) || filesize($src) > 40 * 1024 * 1024) return false;
    $img = @imagecreatefromstring(file_get_contents($src));
    if (!$img) return false;
    if (function_exists('exif_read_data')) {
        $o = (@exif_read_data($src))['Orientation'] ?? 1;
        if ($o == 3) $img = imagerotate($img, 180, 0);
        elseif ($o == 6) $img = imagerotate($img, -90, 0);
        elseif ($o == 8) $img = imagerotate($img, 90, 0);
    }
    $w = imagesx($img); $h = imagesy($img);
    $r = min(1, $max / max($w, $h));
    $nw = max(1, (int)($w * $r)); $nh = max(1, (int)($h * $r));
    $t = imagecreatetruecolor($nw, $nh);
    imagefill($t, 0, 0, imagecolorallocate($t, 255, 255, 255));
    imagecopyresampled($t, $img, 0, 0, 0, 0, $nw, $nh, $w, $h);
    $ok = imagejpeg($t, $dst, 80);
    imagedestroy($img); imagedestroy($t);
    return $ok;
}
/** Vytvorí (zašifrovanú) miniatúru, ak ešte nie je. Vráti cestu k nej alebo null. */
/** Video bez ffmpeg alebo HEIC bez Imagick na serveri: true = náhľad ešte chýba (vyrobí ho prehliadač), false = už je (od prehliadača), null = nejde o video / server si poradí sám. */
function video_thumb_missing(array $f): ?bool {
    $heic = is_heic((string)$f['mime'], (string)($f['name'] ?? ''));
    if ($heic ? heic_server() : (!str_starts_with((string)$f['mime'], 'video/') || ffmpeg_bin() !== null)) return null; // aj HEIC, ak ho server nevie
    return !is_file(data_path('thumbs/' . (int)$f['user_id'] . '/' . $f['stored_name'] . '.jpg'));
}
/** Náhľad videa, ktorý vyrobil prehliadač (snímka z videa): zmenší sa, prípadne zašifruje ako ostatné miniatúry. */
function thumb_store_client(array $f, string $imgPath): void {
    $owner = (int)$f['user_id'];
    $tdir = data_path('thumbs/' . $owner); if (!is_dir($tdir)) @mkdir($tdir, 0750, true);
    $tpath = $tdir . '/' . $f['stored_name'] . '.jpg';
    $plain = tmp_file();
    try {
        if (!make_thumb($imgPath, $plain, 400)) throw new RuntimeException('Náhľad sa nepodarilo spracovať.');
        $key = row_key($f);
        $tmp = $tpath . '.part' . bin2hex(random_bytes(3));
        if ($key !== null) crypto_encrypt_file($plain, $tmp, $key); else rename($plain, $tmp);
        rename($tmp, $tpath);
    } finally { if (is_file($plain)) @unlink($plain); }
}
function thumb_ensure(array $f): ?string {
    $owner = (int)$f['user_id'];
    $tdir = data_path('thumbs/' . $owner);
    $tpath = $tdir . '/' . $f['stored_name'] . '.jpg';
    if (is_file($tpath)) return $tpath;
    if (!is_thumbable($f['mime'])) return null;
    if (!is_dir($tdir)) @mkdir($tdir, 0750, true);
    $video = str_starts_with($f['mime'], 'video/');
    if ((int)$f['size'] > ($video ? 600 : 40) * 1024 * 1024) return null;
    @set_time_limit(180);
    $key = row_key($f);
    $src = stored_to_temp($f);
    $plainThumb = tmp_file();
    try {
        if (!($video ? make_video_thumb($src, $plainThumb, 400) : make_thumb($src, $plainThumb, 400))) return null;
        $tmpEnc = $tpath . '.part' . bin2hex(random_bytes(3));
        if ($key !== null) crypto_encrypt_file($plainThumb, $tmpEnc, $key); // miniatúry sú šifrované kľúčom súboru
        else rename($plainThumb, $tmpEnc);
        rename($tmpEnc, $tpath);
        return $tpath;
    } finally { @unlink($src); if (is_file($plainThumb)) @unlink($plainThumb); }
}

/** Miniatúry pre nahraté súbory vopred (na pozadí), aby sa zoznam zobrazil hneď. */
function backfill_thumbs(float $seconds): int {
    $t0 = microtime(true); $n = 0;
    $last = (int)setting('thumbs_backfill_id', '0');
    $rows = q("SELECT * FROM " . P . "files WHERE id > ? AND deleted_at IS NULL AND (mime IN ('image/jpeg','image/png','image/gif','image/webp') OR mime LIKE 'video/%') ORDER BY id LIMIT 400", [$last])->fetchAll();
    foreach ($rows as $r) {
        if (microtime(true) - $t0 > $seconds) break;
        try { if (!is_file(data_path('thumbs/' . (int)$r['user_id'] . '/' . $r['stored_name'] . '.jpg')) && thumb_ensure($r)) $n++; } catch (Throwable $e) {}
        $last = (int)$r['id'];
    }
    setting_set('thumbs_backfill_id', count($rows) < 400 && microtime(true) - $t0 <= $seconds ? '0' : (string)$last);
    return $n;
}

function send_thumb(array $f): never {
    $tpath = thumb_ensure($f);
    if (!$tpath) { http_response_code(404); exit; }
    $key = row_key($f);
    header('Content-Type: image/jpeg');
    header('Cache-Control: private, no-store'); // miniatúry sa v zariadení neukladajú (iba v pamäti otvorenej stránky)
    if ($key === null) {
        header('Content-Length: ' . filesize($tpath));
        readfile($tpath);
        exit;
    }
    // veľkosť otvoreného textu miniatúry vypočítame z veľkosti šifry
    $cs = filesize($tpath) - ENC_HEADER;
    $blocks = (int)ceil($cs / (ENC_BLOCK + ENC_TAG));
    $plainSize = max(0, $cs - $blocks * ENC_TAG);
    header('Content-Length: ' . $plainSize);
    try {
        if ($plainSize > 0) crypto_decrypt_range($tpath, $key, $plainSize, 0, $plainSize - 1, function ($d) { echo $d; return true; });
    } catch (Throwable $e) { @unlink($tpath); }
    exit;
}

/** Zabalí zložky/súbory (riadky z DB) do ZIP a pošle ho. */
function send_zip(array $folders, array $files, string $zipName): never {
    $tmp = build_zip($folders, $files);
    register_shutdown_function(fn() => @unlink($tmp));
    send_file($tmp, $zipName . '.zip', 'application/zip', false);
}
/** Vytvorí ZIP z položiek do dočasného súboru a vráti cestu. */
function build_zip(array $folders, array $files): string {
    if (!class_exists('ZipArchive')) throw new RuntimeException('Na serveri chýba rozšírenie ZipArchive.');
    @set_time_limit(0); // veľké zložky s tisíckami súborov
    $tmpDir = data_path('tmp');
    if (!is_dir($tmpDir)) mkdir($tmpDir, 0750, true);
    foreach (glob($tmpDir . '/*.zip') ?: [] as $old) if (filemtime($old) < time() - 3600) @unlink($old);
    $tmp = $tmpDir . '/' . bin2hex(random_bytes(8)) . '.zip';
    $zip = new ZipArchive();
    $zip->open($tmp, ZipArchive::CREATE);
    $temps = [];
    $addFile = function (array $f, string $as) use ($zip, &$temps) {
        if (empty($f['enc_key'])) { $zip->addFile(stored_path($f), $as); return; }
        $t = stored_to_temp($f); $temps[] = $t; $zip->addFile($t, $as);
    };
    $add = function (array $d, string $prefix) use (&$add, $zip, $addFile) {
        $owner = (int)$d['user_id'];
        $zip->addEmptyDir(rtrim($prefix, '/'));
        foreach (q('SELECT * FROM ' . P . 'files WHERE user_id = ? AND folder_id = ? AND deleted_at IS NULL', [$owner, $d['id']]) as $f)
            $addFile($f, $prefix . $f['name']);
        foreach (q('SELECT * FROM ' . P . 'folders WHERE user_id = ? AND parent_id = ? AND deleted_at IS NULL', [$owner, $d['id']]) as $c)
            $add($c, $prefix . $c['name'] . '/');
    };
    foreach ($folders as $d) $add($d, $d['name'] . '/');
    foreach ($files as $f) $addFile($f, $f['name']);
    if ($zip->numFiles === 0) $zip->addEmptyDir('prazdne');
    $zip->close();
    foreach ($temps as $t) @unlink($t);
    return $tmp;
}

/* ================== Archívy ZIP v Cloude: obsah, jeden súbor, rozbalenie ================== */
const ZIP_MAX_ENTRIES = 20000;
/** Otvorí uložený ZIP (zašifrovaný sa najprv dešifruje do dočasného súboru). Vráti [ZipArchive, dočasný súbor alebo null]. */
function cz_open(array $f): array {
    if (!class_exists('ZipArchive')) throw new RuntimeException('Na serveri chýba rozšírenie ZipArchive.');
    $tmp = !empty($f['enc_key']) ? stored_to_temp($f) : null;
    $z = new ZipArchive();
    if ($z->open($tmp ?? stored_path($f), ZipArchive::RDONLY) !== true) { if ($tmp) @unlink($tmp); throw new RuntimeException('Súbor nie je platný archív ZIP alebo je poškodený.'); }
    return [$z, $tmp];
}
/** Názov položky v archíve – ZIP z Windows bývajú v kódovaní DOS (CP852), nie UTF-8. */
function cz_entry_name(ZipArchive $z, int $i): string {
    $raw = (string)$z->getNameIndex($i, ZipArchive::FL_ENC_RAW);
    if (mb_check_encoding($raw, 'UTF-8')) return $raw;
    $c = function_exists('iconv') ? @iconv('CP852', 'UTF-8//IGNORE', $raw) : false;
    return $c !== false && $c !== '' ? $c : mb_convert_encoding($raw, 'UTF-8', 'CP850');
}
/** Bezpečná relatívna cesta z archívu (bez „..“, absolútnych ciest a systémových súborov) alebo null. */
function cz_safe_path(string $name): ?string {
    $parts = [];
    foreach (explode('/', str_replace('\\', '/', $name)) as $p) {
        if ($p === '' || $p === '.') continue;
        if ($p === '..') return null;
        $parts[] = clean_name($p);
    }
    if (!$parts || $parts[0] === '__MACOSX' || in_array(end($parts), ['.DS_Store', 'Thumbs.db', 'desktop.ini'], true)) return null;
    return implode('/', $parts);
}
function cz_entries(array $f): array {
    [$z, $tmp] = cz_open($f);
    try {
        $out = []; $total = 0; $enc = false; $n = $z->numFiles;
        for ($i = 0; $i < min($n, ZIP_MAX_ENTRIES); $i++) {
            $st = $z->statIndex($i); if (!$st) continue;
            $name = cz_entry_name($z, $i); $dir = str_ends_with($name, '/');
            if (!empty($st['encryption_method'])) $enc = true;
            $total += (int)$st['size'];
            $out[] = ['i' => $i, 'name' => rtrim($name, '/'), 'dir' => $dir, 'size' => (int)$st['size'], 'csize' => (int)$st['comp_size'], 'mtime' => (int)$st['mtime'], 'safe' => cz_safe_path($name) !== null];
        }
        if (!$enc) foreach ($out as $e) { if ($e['dir']) continue; $h = @$z->getStream($z->getNameIndex($e['i'])); if ($h === false) $enc = true; else fclose($h); break; } // staršie libzip neuvádza šifrovanie
        return ['entries' => $out, 'count' => $n, 'total' => $total, 'encrypted' => $enc, 'more' => $n > ZIP_MAX_ENTRIES];
    } finally { $z->close(); if ($tmp) @unlink($tmp); }
}
/** Rozbalí archív do zložky (null = koreň). Vráti [súbory, zložky]. Kontroluje miesto a „zip bomby“. */
function cz_extract(array $f, int $owner, ?int $folder): array {
    [$z, $tmp] = cz_open($f);
    @set_time_limit(0);
    try {
        if ($z->numFiles > ZIP_MAX_ENTRIES) throw new RuntimeException('Archív má priveľa položiek (najviac ' . ZIP_MAX_ENTRIES . ').');
        $total = 0;
        for ($i = 0; $i < $z->numFiles; $i++) { $st = $z->statIndex($i); $total += (int)($st['size'] ?? 0); if (!empty($st['encryption_method'])) throw new RuntimeException('Archív je zaheslovaný – rozbaliť ho v Cloude nejde.'); }
        check_space($owner, $total);
        $files = 0; $dirs = [];
        for ($i = 0; $i < $z->numFiles; $i++) {
            $name = cz_entry_name($z, $i); $st = $z->statIndex($i);
            $rel = cz_safe_path($name); if ($rel === null) continue;
            if (str_ends_with($name, '/')) { ensure_path($owner, $folder, $rel); $dirs[$rel] = 1; continue; }
            $dir = str_contains($rel, '/') ? substr($rel, 0, strrpos($rel, '/')) : '';
            $target = $dir !== '' ? ensure_path($owner, $folder, $dir) : $folder;
            if ($dir !== '') $dirs[$dir] = 1;
            $in = @$z->getStream($z->getNameIndex($i)); if (!$in) throw new RuntimeException('Archív je zaheslovaný alebo poškodený – rozbaliť ho v Cloude nejde.');
            $out = tmp_file(); $fh = fopen($out, 'wb');
            $copied = stream_copy_to_stream($in, $fh, (int)$st['size'] + 1); // nikdy viac, než archív hlási
            fclose($fh); fclose($in);
            if ($copied !== (int)$st['size']) { @unlink($out); throw new RuntimeException('Položka „' . $rel . '“ v archíve je poškodená.'); }
            $base = basename($rel);
            store_file($owner, $target, $base, $out, false);
            @unlink($out);
            $files++;
        }
        return [$files, count($dirs)];
    } finally { $z->close(); if ($tmp) @unlink($tmp); }
}

/* ================== Čo zaberá miesto ================== */
function storage_stats(int $uid): array {
    $F = P . 'files'; $V = P . 'file_versions'; $D = P . 'folders';
    $cat = "CASE WHEN mime LIKE 'image/%' OR LOWER(name) REGEXP '[.](heic|heif|hif)$' THEN 'img' WHEN mime LIKE 'video/%' THEN 'video' WHEN mime LIKE 'audio/%' THEN 'audio'
             WHEN mime IN ('application/zip','application/x-zip-compressed','application/x-rar-compressed','application/vnd.rar','application/x-7z-compressed','application/gzip','application/x-tar','application/x-bzip2','application/x-xz') OR LOWER(name) REGEXP '[.](zip|rar|7z|tar|gz|tgz|bz2|xz)$' THEN 'arch'
             WHEN mime LIKE 'text/%' OR mime = 'application/pdf' OR mime LIKE 'application/vnd.openxmlformats%' OR mime LIKE 'application/vnd.oasis%' OR mime LIKE 'application/vnd.ms-%' OR mime IN ('application/msword','application/rtf','application/json','application/epub+zip') THEN 'doc'
             ELSE 'other' END";
    $by = [];
    foreach (q("SELECT $cat c, COUNT(*) n, COALESCE(SUM(size),0) s FROM $F WHERE user_id = ? AND deleted_at IS NULL GROUP BY c", [$uid]) as $r) $by[$r['c']] = ['count' => (int)$r['n'], 'size' => (int)$r['s']];
    $trash = q("SELECT COUNT(*) n, COALESCE(SUM(size),0) s FROM $F WHERE user_id = ? AND deleted_at IS NOT NULL", [$uid])->fetch();
    $ver = q("SELECT COUNT(*) n, COALESCE(SUM(size),0) s FROM $V WHERE user_id = ?", [$uid])->fetch();
    $dup = (int)q("SELECT COALESCE(SUM(w),0) FROM (SELECT MAX(size) * (COUNT(*) - 1) w FROM $F WHERE user_id = ? AND deleted_at IS NULL AND sha256 IS NOT NULL AND sha256 <> '' AND size > 0 GROUP BY sha256 HAVING COUNT(*) > 1) t", [$uid])->fetchColumn();
    $dupN = (int)q("SELECT COALESCE(SUM(c - 1),0) FROM (SELECT COUNT(*) c FROM $F WHERE user_id = ? AND deleted_at IS NULL AND sha256 IS NOT NULL AND sha256 <> '' AND size > 0 GROUP BY sha256 HAVING COUNT(*) > 1) t", [$uid])->fetchColumn();
    $big = q("SELECT id, name, size, mime, folder_id, updated_at FROM $F WHERE user_id = ? AND deleted_at IS NULL ORDER BY size DESC LIMIT 25", [$uid])->fetchAll();
    $paths = folder_paths($uid, array_values(array_unique(array_filter(array_map(fn($r) => (int)$r['folder_id'], $big)))));
    $bigOut = array_map(fn($r) => ['id' => (int)$r['id'], 'name' => $r['name'], 'size' => (int)$r['size'], 'mime' => $r['mime'], 'folder' => $r['folder_id'] !== null ? (int)$r['folder_id'] : 0,
        'path' => $r['folder_id'] !== null ? ($paths[(int)$r['folder_id']] ?? '') : '', 'updated' => $r['updated_at']], $big);
    // zložky s veľkosťou vrátane podzložiek
    $par = []; $nm = [];
    foreach (q("SELECT id, parent_id, name FROM $D WHERE user_id = ? AND deleted_at IS NULL", [$uid]) as $d) { $par[(int)$d['id']] = $d['parent_id'] !== null ? (int)$d['parent_id'] : 0; $nm[(int)$d['id']] = $d['name']; }
    $own = []; $cnt = [];
    foreach (q("SELECT folder_id, COUNT(*) n, COALESCE(SUM(size),0) s FROM $F WHERE user_id = ? AND deleted_at IS NULL AND folder_id IS NOT NULL GROUP BY folder_id", [$uid]) as $r) { $own[(int)$r['folder_id']] = (int)$r['s']; $cnt[(int)$r['folder_id']] = (int)$r['n']; }
    $tot = []; $tcnt = [];
    foreach ($own as $id => $sz) { $seen = 0; for ($x = $id; $x && isset($par[$x]) && $seen++ < 100; $x = $par[$x]) { $tot[$x] = ($tot[$x] ?? 0) + $sz; $tcnt[$x] = ($tcnt[$x] ?? 0) + ($cnt[$id] ?? 0); } }
    arsort($tot);
    $folders = []; $top40 = array_slice($tot, 0, 40, true);
    $fp = folder_paths($uid, array_values(array_unique(array_filter(array_map(fn($id) => $par[$id] ?? 0, array_keys($top40)))))); // cesta = nadradená zložka
    foreach ($top40 as $id => $sz) $folders[] = ['id' => $id, 'name' => $nm[$id] ?? '', 'path' => ($par[$id] ?? 0) ? ($fp[$par[$id]] ?? '') : 'Môj disk', 'size' => $sz, 'count' => $tcnt[$id] ?? 0, 'top' => ($par[$id] ?? 0) === 0];
    $u = q('SELECT * FROM ' . P . 'users WHERE id = ?', [$uid])->fetch();
    return ['by' => $by, 'trash' => ['count' => (int)$trash['n'], 'size' => (int)$trash['s']], 'versions' => ['count' => (int)$ver['n'], 'size' => (int)$ver['s']],
        'dupes' => ['count' => $dupN, 'size' => $dup], 'big' => $bigOut, 'folders' => $folders, 'used' => used_space($uid), 'quota' => (int)$u['quota'],
        'version_days' => version_days($u)];
}

/* ================== Editor tabuliek: grafy a časti, ktoré .xlsx neudrží ================== */
/** Uloží doplnky tabuľky (JSON z editora) k danej verzii súboru; prázdne = zmaže. */
function sheet_extras_save(int $fileId, string $updated, $json): void {
    if ($json === null) return;
    $json = (string)$json;
    try {
        if ($json === '' || $json === '{}' || strlen($json) > 8000000 || !is_array(json_decode($json, true))) { q('DELETE FROM ' . P . 'sheet_extras WHERE file_id = ?', [$fileId]); return; }
        q('INSERT INTO ' . P . 'sheet_extras (file_id, file_updated, data) VALUES (?, ?, ?) ON DUPLICATE KEY UPDATE file_updated = VALUES(file_updated), data = VALUES(data)', [$fileId, $updated, $json]);
    } catch (Throwable $e) { error_log('sheet_extras: ' . $e->getMessage()); }
}
/** Doplnky tabuľky – iba ak patria k aktuálnej verzii súboru (inak by nesedeli k obsahu). */
function sheet_extras_get(int $fileId, string $updated): ?array {
    try {
        $r = q('SELECT file_updated, data FROM ' . P . 'sheet_extras WHERE file_id = ?', [$fileId])->fetch();
        if (!$r || $r['file_updated'] !== $updated) return null;
        $d = json_decode($r['data'], true);
        return is_array($d) ? $d : null;
    } catch (Throwable $e) { return null; }
}

/* ================== Pripnuté zložky (menu vľavo) ================== */
/** Pripnuté zložky používateľa – iba tie, ktoré ešte existujú a má k nim prístup. */
function user_pins(array $u): array {
    $ids = array_slice(array_map('intval', user_prefs($u)['pins'] ?? []), 0, 20);
    $out = [];
    foreach ($ids as $id) {
        try {
            $a = folder_access((int)$u['id'], $id);
            if (!empty($a['row']['deleted_at'])) continue;
            $path = array_map(fn($c) => $c['name'], breadcrumbs((int)$u['id'], $id));
            $out[] = ['id' => $id, 'name' => $a['row']['name'], 'color' => $a['row']['color'] ?? null, 'path' => implode(' / ', $path)];
        } catch (Throwable $e) {}
    }
    return $out;
}

/* ================== Kôš: doba podľa používateľa ================== */
/** Po koľkých dňoch sa kôš používateľa vysype (vlastné nastavenie, inak podľa servera); 0 = nikdy. */
function user_trash_days(array $u): int {
    $d = (int)(user_prefs($u)['trash_days'] ?? 0);
    return $d > 0 ? min(3650, $d) : max(0, (int)setting('trash_days', '30'));
}
/** Vysypanie koša a upozornenie 3 dni vopred – pre každého používateľa podľa jeho nastavenia (raz denne). */
function trash_tick(): void {
    $owners = q('SELECT DISTINCT user_id FROM ' . P . 'files WHERE trash_root = 1 UNION SELECT DISTINCT user_id FROM ' . P . 'folders WHERE trash_root = 1')->fetchAll(PDO::FETCH_COLUMN);
    foreach ($owners as $o) {
        $u = q('SELECT id, prefs FROM ' . P . 'users WHERE id = ?', [(int)$o])->fetch(); if (!$u) continue;
        $days = user_trash_days($u); if ($days <= 0) continue;
        if ($days > 3) {
            $c = (int)q('SELECT (SELECT COUNT(*) FROM ' . P . 'files WHERE user_id = ? AND trash_root = 1 AND DATE(deleted_at) = CURDATE() - INTERVAL ' . ($days - 3) . ' DAY)
                       + (SELECT COUNT(*) FROM ' . P . 'folders WHERE user_id = ? AND trash_root = 1 AND DATE(deleted_at) = CURDATE() - INTERVAL ' . ($days - 3) . ' DAY)', [$o, $o])->fetchColumn();
            if ($c) notify((int)$o, 'trash', 'Kôš sa čoskoro vyprázdni', $c . ' položiek sa o 3 dni natrvalo zmaže. Ak ich potrebuješ, obnov ich.', 'index.php#trash');
        }
        purge_trash((int)$o, $days);
    }
}
