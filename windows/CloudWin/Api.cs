using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace CloudWin;

public class ApiException : IOException
{
    public int Code { get; }
    public bool NeedCode { get; }
    /// <summary>Zložka zamknutá heslom, kvôli ktorej server požiadavku odmietol (0 = nie je to zámok).</summary>
    public int LockedId { get; init; }
    public string LockedName { get; init; } = "";
    public ApiException(string msg, int code = 0, bool needCode = false) : base(msg) { Code = code; NeedCode = needCode; }
}

public record RemoteFolder(int Id, string Path, bool Shared)
{
    public override string ToString() => Path;
}

public record UploadInit(string Id, long Received, int Chunk);

/// <summary>Dôvera k certifikátom s vlastným podpisom: po potvrdení si pamätáme SHA-256 odtlačok pre daný server.</summary>
public static class Trust
{
    public record Pending(string Host, string Thumb, string Subject, string Issuer, DateTime Until);
    private static readonly ConcurrentDictionary<string, Pending> Untrusted = new();

    public static bool Validate(HttpRequestMessage req, X509Certificate2 cert, X509Chain chain, SslPolicyErrors err)
    {
        if (err == SslPolicyErrors.None) return true;
        if (cert == null || req?.RequestUri == null) return false;
        var host = req.RequestUri.Authority.ToLowerInvariant();
        var thumb = Thumb(cert);
        if (Settings.S.TrustedCerts.TryGetValue(host, out var t) && string.Equals(t, thumb, StringComparison.OrdinalIgnoreCase)) return true;
        Untrusted[host] = new Pending(host, thumb, cert.Subject, cert.Issuer, cert.NotAfter);
        return false;
    }

    public static string Thumb(X509Certificate cert) => Convert.ToHexString(SHA256.HashData(cert.GetRawCertData()));
    public static Pending PendingFor(string server) => Untrusted.TryGetValue(new Uri(server).Authority.ToLowerInvariant(), out var p) ? p : null;
    public static void Accept(Pending p) { Settings.S.TrustedCerts[p.Host] = p.Thumb; Settings.Save(); Untrusted.TryRemove(p.Host, out _); }
    public static bool IsTrusted(string authority, string thumb) =>
        Settings.S.TrustedCerts.TryGetValue(authority.ToLowerInvariant(), out var t) && string.Equals(t, thumb, StringComparison.OrdinalIgnoreCase);

    /// <summary>Opýta sa používateľa, či certifikátu dôveruje (volá sa z UI vlákna).</summary>
    public static bool Ask(IWin32Window owner, Pending p)
    {
        var msg = $"Server {p.Host} používa certifikát, ktorý Windows nepozná (napr. vlastný podpis).\n\n" +
                  $"Vydaný pre: {p.Subject}\nVydavateľ: {p.Issuer}\nPlatný do: {p.Until:d.M.yyyy}\n\nOdtlačok SHA-256:\n{Group(p.Thumb)}\n\n" +
                  "Dôverovať tomuto certifikátu? Pokračuj, iba ak je to tvoj server.";
        if (MessageBox.Show(owner, msg, "Neznámy certifikát", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
        Accept(p);
        return true;
    }

    private static string Group(string h) => string.Join(":", Enumerable.Range(0, h.Length / 2).Select(i => h.Substring(i * 2, 2)));
}

/// <summary>Komunikácia so serverom Cloud (app.php + api.php) cez token v hlavičke X-Cloud-Token – rovnako ako Android aplikácia.</summary>
public class Api
{
    public static readonly HttpClient Http = CreateClient();
    public string Server { get; }
    public string Token { get; }

    public Api(string server, string token = null) { Server = Normalize(server); Token = token; }
    public static Api ForCurrent() => Settings.Current is { } a ? new Api(a.Server, a.Token) : null;

    private static HttpClient CreateClient()
    {
        var h = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = Trust.Validate,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
        };
        var c = new HttpClient(h) { Timeout = TimeSpan.FromMinutes(3) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        c.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        return c;
    }

    public static string Normalize(string s)
    {
        s = (s ?? "").Trim();
        if (s.Length == 0) return s;
        if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) s = "https://" + s;
        s = s.TrimEnd('/');
        foreach (var tail in new[] { "/index.php", "/login.php", "/app.php" })
            if (s.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) s = s[..^tail.Length];
        return s;
    }

    public string Url(string path) => Server + "/" + path;

    private HttpRequestMessage Req(HttpMethod m, string path)
    {
        var r = new HttpRequestMessage(m, Url(path));
        if (!string.IsNullOrEmpty(Token)) r.Headers.Add("X-Cloud-Token", Token);
        var t = Tickets();
        if (t.Length > 0) r.Headers.TryAddWithoutValidation("X-Cloud-Unlock", t);
        return r;
    }

    // ---------- zložky zamknuté heslom ----------
    // Po zadaní hesla server vráti podpísaný lístok; aplikácia ho posiela v hlavičke X-Cloud-Unlock (iba v pamäti – po ukončení aplikácie treba heslo znova).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string ticket, long exp)> _unlocks = new();
    private string UnlockPrefix => Server + "|" + (Token ?? "").GetHashCode() + "|";
    private string Tickets()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var pre = UnlockPrefix;
        return string.Join(",", _unlocks.Where(kv => kv.Key.StartsWith(pre, StringComparison.Ordinal) && kv.Value.exp > now + 5).Select(kv => kv.Value.ticket).Take(40));
    }
    public bool IsUnlocked(int folderId) => _unlocks.TryGetValue(UnlockPrefix + folderId, out var v) && v.exp > DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 5;
    /// <summary>Odomkne zložku heslom (vyhodí ApiException pri zlom hesle).</summary>
    public async Task Unlock(int folderId, string password)
    {
        var res = await Post("api.php?action=folder_unlock", ("id", folderId.ToString()), ("password", password ?? "")).ConfigureAwait(false);
        var t = res.Str("ticket");
        var parts = t.Split('.');
        if (parts.Length != 3 || !long.TryParse(parts[1], out var exp)) throw new ApiException("Server nepodporuje odomknutie z aplikácie – aktualizuj Cloud na serveri.");
        _unlocks[UnlockPrefix + folderId] = (t, exp);
    }
    public static void ForgetUnlocks() => _unlocks.Clear();
    /// <summary>Zamknutie zložky heslom (pre samotest).</summary>
    public Task<JsonElement> LockFolder(int folderId, string password, string mode = "close") =>
        Post("api.php?action=folder_lock", ("id", folderId.ToString()), ("op", "set"), ("new", password), ("mode", mode));
    private static readonly SemaphoreSlim _askGate = new(1, 1);

    /// <summary>
    /// Spustí akciu; ak ju server odmietne kvôli zamknutej zložke, opýta sa na heslo (ask vráti heslo alebo null = zrušiť)
    /// a po odomknutí ju zopakuje. Pri zlom hesle sa pýta znova s chybou.
    /// </summary>
    public async Task<T> WithUnlock<T>(Func<Task<T>> action, Func<int, string, string, Task<string>> ask)
    {
        for (var round = 0; ; round++)
        {
            try { return await action().ConfigureAwait(false); }
            catch (ApiException ex) when (ex.LockedId > 0 && ask != null && round < 5)
            {
                await _askGate.WaitAsync().ConfigureAwait(false); // naraz iba jedno okno s heslom (napr. viac súborov do tej istej zložky)
                try
                {
                if (round == 0 && IsUnlocked(ex.LockedId)) continue; // medzitým ju odomkla iná úloha
                string err = null;
                while (true)
                {
                    var pw = await ask(ex.LockedId, ex.LockedName, err).ConfigureAwait(false);
                    if (pw == null) throw new ApiException("Zložka „" + ex.LockedName + "“ je zamknutá – nahrávanie zrušené.") { LockedId = ex.LockedId, LockedName = ex.LockedName };
                    try { await Unlock(ex.LockedId, pw).ConfigureAwait(false); break; }
                    catch (ApiException uex) when (uex.LockedId == 0 && uex.Code is >= 400 and < 500 or 0) { err = uex.Message; }
                }
                }
                finally { _askGate.Release(); }
            }
        }
    }

    private static async Task<JsonElement> Exec(HttpRequestMessage req, CancellationToken ct = default)
    {
        HttpResponseMessage resp;
        try { resp = await Http.SendAsync(req, ct).ConfigureAwait(false); }
        catch (HttpRequestException ex) when (ex.InnerException is System.Security.Authentication.AuthenticationException)
        { throw new ApiException("Certifikát servera nie je dôveryhodný.", -1); }
        catch (HttpRequestException ex) { throw new ApiException("Server je nedostupný: " + (ex.InnerException?.Message ?? ex.Message), -2); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new ApiException("Server neodpovedá (vypršal čas).", -3); }
        using (resp)
        {
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.Unauthorized) throw new ApiException("Prihlásenie vypršalo – prihlás sa znova.", 401);
            JsonElement json;
            try { json = JsonDocument.Parse(body).RootElement.Clone(); }
            catch
            {
                // časť odpovede do správy a denníka – podľa nej sa dá zistiť, čo požiadavku odmietlo (napr. firewall hostingu)
                var hint = System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(body ?? "", "<[^>]+>", " "), @"\s+", " ").Trim();
                if (hint.Length > 160) hint = hint[..160] + "…";
                Log.Error($"{req.Method} {req.RequestUri?.PathAndQuery} → HTTP {(int)resp.StatusCode}: {hint}");
                throw new ApiException($"Server vrátil neplatnú odpoveď (HTTP {(int)resp.StatusCode}{(hint != "" ? ": " + hint : "")}).", (int)resp.StatusCode);
            }
            if (!json.Bool("ok"))
            {
                var lk = json.TryGetProperty("locked", out var l) && l.ValueKind == JsonValueKind.Object ? l : default;
                throw new ApiException(json.Str("error", "Neznáma chyba servera"), (int)resp.StatusCode, json.Bool("need_code"))
                    { LockedId = lk.ValueKind == JsonValueKind.Object ? (int)lk.Long("id") : 0, LockedName = lk.ValueKind == JsonValueKind.Object ? lk.Str("name") : "" };
            }
            return json;
        }
    }

    private Task<JsonElement> Post(string path, params (string k, string v)[] form)
    {
        var r = Req(HttpMethod.Post, path);
        r.Content = new FormUrlEncodedContent(form.Select(p => new KeyValuePair<string, string>(p.k, p.v)));
        return Exec(r);
    }

    /// <summary>Overenie adresy servera bez prihlásenia.</summary>
    public async Task<JsonElement> Info()
    {
        try { return await Exec(new HttpRequestMessage(HttpMethod.Get, Url("app.php?action=info"))); }
        catch (ApiException ex) when (ex.Code > 0) { throw new ApiException($"Na tejto adrese nie je Cloud server (HTTP {ex.Code}).", ex.Code); }
    }

    public Task<JsonElement> Login(string email, string password, string code)
    {
        var r = new HttpRequestMessage(HttpMethod.Post, Url("app.php?action=login"));
        var body = JsonSerializer.Serialize(new { email, password, code = code ?? "", device = AppInfo.DeviceName });
        r.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return Exec(r);
    }

    /// <summary>Posledných 30 upozornení (prečítané aj neprečítané) – pre panel.</summary>
    public Task<JsonElement> NotificationList() => Post("api.php?action=notifications");
    public Task<JsonElement> NotificationsRead() => Post("api.php?action=notifications_read");

    /// <summary>Heslo pre sieťový disk pre toto zariadenie (jednotka v Prieskumníkovi).</summary>
    public Task<JsonElement> DavPassword(string device) => Post("app.php?action=dav_password", ("name", device));
    public Task<JsonElement> DavRevoke(string device) => Post("app.php?action=dav_revoke", ("name", device));

    public Task<JsonElement> Me() => Exec(Req(HttpMethod.Get, "app.php?action=me"));
    public async Task Logout() { try { await Exec(Req(HttpMethod.Post, "app.php?action=logout")); } catch { } }
    public Task<JsonElement> Notifications(int after) => Exec(Req(HttpMethod.Get, "app.php?action=notifications&after=" + after));

    public async Task<List<RemoteFolder>> Folders()
    {
        var j = await Post("api.php?action=folders");
        return j.GetProperty("results").EnumerateArray()
            .Select(o => new RemoteFolder(o.GetProperty("id").GetInt32(), o.Str("text"), o.Bool("shared"))).ToList();
    }

    /// <summary>Obsah zložky: (typ d/f, id, názov).</summary>
    public async Task<List<(string type, int id, string name)>> List(int folder)
    {
        var j = await Post("api.php?action=list", ("view", "folder"), ("folder", folder.ToString()));
        return j.GetProperty("items").EnumerateArray().Select(o => (o.Str("type"), (int)o.Long("id"), o.Str("name"))).ToList();
    }

    public async Task<int> Mkdir(int parent, string name) =>
        (await Post("api.php?action=mkdir", ("parent", parent.ToString()), ("name", name))).GetProperty("id").GetInt32();

    public async Task<UploadInit> UploadInit(int folder, string name, long size, string relPath, string resume, string fkey = "")
    {
        var j = await Post("api.php?action=upload_init", ("folder", folder.ToString()), ("name", name), ("size", size.ToString()),
            ("relpath", relPath ?? ""), ("resume", resume ?? ""), ("fkey", fkey ?? ""));
        return new UploadInit(j.Str("id"), j.Long("received"), (int)j.Long("chunk", 2 * 1024 * 1024));
    }

    /// <summary>
    /// Jedna časť súboru. Multipart je poskladaný ako v prehliadači / Android aplikácii (boundary bez úvodzoviek,
    /// mená v úvodzovkách, bez filename*), lebo niektoré servery (mod_security) iný tvar odmietnu s HTTP 400.
    /// Prázdny súbor sa posiela bez časti „chunk“ – server ho dokončí aj bez nej.
    /// </summary>
    public Task<JsonElement> UploadChunk(string id, long offset, byte[] data, int len, CancellationToken ct)
    {
        var r = Req(HttpMethod.Post, "api.php?action=upload_chunk");
        var boundary = "----CloudWindows" + Guid.NewGuid().ToString("N");
        var mp = new MultipartContent("form-data", boundary);
        mp.Headers.Remove("Content-Type");
        mp.Headers.TryAddWithoutValidation("Content-Type", "multipart/form-data; boundary=" + boundary);
        mp.Add(Field("id", id));
        mp.Add(Field("offset", offset.ToString()));
        if (len > 0)
        {
            var bc = new ByteArrayContent(data, 0, len);
            bc.Headers.TryAddWithoutValidation("Content-Disposition", "form-data; name=\"chunk\"; filename=\"chunk\"");
            bc.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            mp.Add(bc);
        }
        r.Content = mp;
        return Exec(r, ct);
    }

    private static HttpContent Field(string name, string value)
    {
        var c = new ByteArrayContent(Encoding.UTF8.GetBytes(value));
        c.Headers.TryAddWithoutValidation("Content-Disposition", "form-data; name=\"" + name + "\"");
        return c;
    }

    public async Task UploadCancel(string id) { try { await Post("api.php?action=upload_cancel", ("id", id)); } catch { } }

    /// <summary>
    /// Nahrá súbor po častiach s pokračovaním. Vráti JSON "file" zo servera (unchanged / versioned / id).
    /// <paramref name="onResume"/> dostane ID nahrávania (alebo null po dokončení), aby sa dalo pokračovať po reštarte.
    /// </summary>
    public async Task<JsonElement> UploadFile(string path, int folder, string relPath, string resume, Action<string> onResume, Action<long, long> progress, CancellationToken ct, string name = null)
    {
        var fi = new FileInfo(path);
        name ??= fi.Name;
        var init = await Retry(() => UploadInit(folder, name, fi.Length, relPath, resume), ct);
        onResume?.Invoke(init.Id);
        long offset = init.Received;
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, true);
        if (fs.Length != fi.Length) throw new IOException("Súbor sa počas nahrávania zmenil");
        var buf = new byte[Math.Clamp(init.Chunk, 256 * 1024, 8 * 1024 * 1024)];
        int resyncs = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            fs.Position = offset;
            int len = 0;
            while (len < buf.Length) { var n = await fs.ReadAsync(buf.AsMemory(len, buf.Length - len), ct); if (n <= 0) break; len += n; }
            if (len == 0 && offset < fi.Length) throw new IOException("Súbor sa počas nahrávania zmenil");
            var res = await Retry(() => UploadChunk(init.Id, offset, buf, len, ct), ct);
            if (res.Bool("resync"))
            {
                if (++resyncs > 3) throw new IOException("Nesúlad pozície – nahrávanie bude pokračovať pri ďalšom behu");
                offset = res.Long("received", offset);
                continue;
            }
            offset = res.Long("received", offset + len);
            progress?.Invoke(offset, fi.Length);
            if (res.Bool("done"))
            {
                onResume?.Invoke(null);
                return res.TryGetProperty("file", out var f) ? f : default;
            }
            if (len == 0) throw new IOException("Server neukončil nahrávanie");
        }
    }

    /// <summary>Nahrá obsah v pamäti (napr. upravený screenshot).</summary>
    public async Task<JsonElement> UploadBytes(byte[] data, string name, int folder, CancellationToken ct = default)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "cloud-" + Guid.NewGuid().ToString("N") + Path.GetExtension(name));
        await File.WriteAllBytesAsync(tmp, data, ct);
        try { return await UploadFile(tmp, folder, "", null, null, null, ct, name); }
        finally { try { File.Delete(tmp); } catch { } }
    }

    /// <summary>Opakuje požiadavku pri výpadku siete (nie pri chybe vrátenej serverom).</summary>
    private static async Task<T> Retry<T>(Func<Task<T>> f, CancellationToken ct)
    {
        for (int i = 0; ; i++)
        {
            try { return await f(); }
            catch (ApiException ex) when (ex.Code is -2 or -3 && i < 4) { await Task.Delay(2000 * (i + 1), ct); }
        }
    }

    /// <summary>URL, ktorá webové okno prihlási tokenom (app.php?action=web) a presmeruje na <paramref name="to"/>.</summary>
    public string WebLoginUrl(string to = "index.php") => Url("app.php?action=web&app=win&to=" + Uri.EscapeDataString(to));
}

public static class JsonExt
{
    public static bool Bool(this JsonElement e, string k) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.Number && v.GetDouble() != 0));
    public static string Str(this JsonElement e, string k, string def = "") =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? def : v.ToString()) : def;
    public static long Long(this JsonElement e, string k, long def = 0)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(k, out var v)) return def;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l)) return l;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out l)) return l;
        return def;
    }
}
