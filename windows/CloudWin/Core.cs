using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CloudWin;

/// <summary>Cesty, verzia a ďalšie konštanty aplikácie.</summary>
public static class AppInfo
{
    public static readonly string Version = (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0").Split('+')[0];
    public static readonly string UpdateRepo = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "UpdateRepo")?.Value ?? "richardgogola12/cloud";
    public static readonly string UserAgent = $"CloudWindows/{Version} (Windows {Environment.OSVersion.Version}; {Environment.MachineName})";
    public static string DeviceName => "Windows · " + Environment.MachineName;

    /// <summary>Nastavenia (roaming) – %APPDATA%\Cloud.</summary>
    public static string ConfigDir { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cloud");
    /// <summary>Stav synchronizácie, denník, WebView2 – %LOCALAPPDATA%\Cloud.</summary>
    public static string DataDir { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cloud");
    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Cloud");

    public static Icon Icon
    {
        get
        {
            if (_icon != null) return _icon;
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico");
            _icon = s != null ? new System.Drawing.Icon(s) : SystemIcons.Application;
            return _icon;
        }
    }
    private static Icon _icon;

    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

/// <summary>Jednoduchý denník do súboru (%LOCALAPPDATA%\Cloud\cloud.log) + posledné záznamy v pamäti.</summary>
public static class Log
{
    public record Entry(DateTime Ts, string Msg, bool Ok);
    private static readonly object L = new();
    private static readonly List<Entry> Recent = new();
    public static event Action<Entry> Added;

    public static void Info(string msg) => Write(msg, true);
    public static void Error(string msg) => Write(msg, false);

    public static void Write(string msg, bool ok)
    {
        var e = new Entry(DateTime.Now, msg, ok);
        lock (L)
        {
            Recent.Add(e);
            if (Recent.Count > 500) Recent.RemoveRange(0, Recent.Count - 500);
            try
            {
                Directory.CreateDirectory(AppInfo.DataDir);
                var f = Path.Combine(AppInfo.DataDir, "cloud.log");
                if (File.Exists(f) && new FileInfo(f).Length > 1024 * 1024) File.Move(f, f + ".1", true);
                File.AppendAllText(f, $"{e.Ts:yyyy-MM-dd HH:mm:ss} {(ok ? " " : "!")} {msg}{Environment.NewLine}");
            }
            catch { }
        }
        try { Added?.Invoke(e); } catch { }
    }

    public static List<Entry> All() { lock (L) return Recent.ToList(); }
    public static void Clear() { lock (L) Recent.Clear(); }
}

/// <summary>Šifrovanie tokenov cez Windows DPAPI (iba pre aktuálneho používateľa Windows).</summary>
public static class Dpapi
{
    public static string Protect(string s) => string.IsNullOrEmpty(s) ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser));
    public static string Unprotect(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), null, DataProtectionScope.CurrentUser)); }
        catch { return ""; }
    }
}

public class Account
{
    public string Server { get; set; } = "";
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    public string TokenEnc { get; set; } = "";
    [JsonIgnore] public string Token { get => Dpapi.Unprotect(TokenEnc); set => TokenEnc = Dpapi.Protect(value); }
    [JsonIgnore] public string Key => Settings.KeyOf(Server, Email);
    public override string ToString() => $"{Name} ({Email}) – {new Uri(Server).Host}";
}

public class SyncPair
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Local { get; set; } = "";
    public int RemoteId { get; set; }
    public string RemotePath { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>nahrať aj súbory, ktoré už v zložke boli pri pridaní</summary>
    public bool IncludeExisting { get; set; }
    public bool Subfolders { get; set; } = true;
    /// <summary>po úspešnom nahratí presunúť súbor do Koša</summary>
    public bool DeleteAfter { get; set; }
    /// <summary>koľko sekúnd počkať, kým sa nový / zmenený súbor nahrá (1–250)</summary>
    public int UploadDelay { get; set; } = 10;
    public bool Initialized { get; set; }
    public string LastError { get; set; }
    [JsonIgnore] public string LocalName => Path.GetFileName(Local.TrimEnd('\\')) is { Length: > 0 } n ? n : Local;
}

public class AppSettings
{
    public List<Account> Accounts { get; set; } = new();
    public string Current { get; set; } = "";
    public List<string> ServerHistory { get; set; } = new();
    public Dictionary<string, string> TrustedCerts { get; set; } = new();

    // synchronizácia
    public bool SyncEnabled { get; set; } = true;
    public bool UnmeteredOnly { get; set; }
    public int IntervalMin { get; set; } = 15;
    public string SyncOwner { get; set; } = "";
    public List<SyncPair> Pairs { get; set; } = new();

    // aplikácia
    public bool Autostart { get; set; } = true;
    public bool SendTo { get; set; } = true;
    public bool Notify { get; set; } = true;
    public int LastNotifId { get; set; }
    public bool Lock { get; set; }
    public int LockMinutes { get; set; } = 5;
    public bool CloseToTray { get; set; } = true;
    public int UploadFolder { get; set; }

    // screenshoty
    public bool ShotsEnabled { get; set; } = true;
    /// <summary>0 = iba screenshoty (PrtScn, Win+Shift+S, nástroj na výstrižky), 1 = každý obrázok v schránke</summary>
    public int ShotsMode { get; set; }
    public bool ShotsOpen { get; set; } = true;
    public bool ShotsFolder { get; set; } = true;
    public bool ShotsAutoUpload { get; set; }
    public int ShotsUploadFolder { get; set; }

    // výrez obrazovky klávesovou skratkou
    public string SnipHotkey { get; set; } = "Ctrl+Shift+X";

    // Cloud ako jednotka v Prieskumníkovi (WebDAV)
    public bool DriveEnabled { get; set; }
    public string DriveLetter { get; set; } = "";
    public string DriveUrl { get; set; } = "";
    public string DriveUser { get; set; } = "";
    public string DrivePwEnc { get; set; } = "";
    public string DriveAccount { get; set; } = "";

    // aktualizácie
    public bool AutoUpdate { get; set; } = true;
    public long LastUpdateCheck { get; set; }
    public string SkippedVersion { get; set; } = "";
}

/// <summary>Nastavenia v %APPDATA%\Cloud\settings.json (tokeny šifrované DPAPI).</summary>
public static class Settings
{
    private static readonly object L = new();
    private static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };
    public static AppSettings S { get; private set; } = new();
    private static string FilePath => Path.Combine(AppInfo.ConfigDir, "settings.json");

    public static string KeyOf(string server, string email) => server.TrimEnd('/').ToLowerInvariant() + "|" + email.ToLowerInvariant();

    public static void Load()
    {
        lock (L)
        {
            try { if (File.Exists(FilePath)) S = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new(); }
            catch (Exception ex) { Log.Error("Nastavenia sa nedajú načítať: " + ex.Message); S = new(); }
        }
    }

    public static void Save()
    {
        lock (L)
        {
            try
            {
                Directory.CreateDirectory(AppInfo.ConfigDir);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(S, Opt));
                File.Move(tmp, FilePath, true);
            }
            catch (Exception ex) { Log.Error("Nastavenia sa nedajú uložiť: " + ex.Message); }
        }
    }

    public static Account Current => S.Accounts.FirstOrDefault(a => a.Key == S.Current);
    public static bool LoggedIn => Current != null && Current.Token != "";

    public static void AddAccount(Account a)
    {
        lock (L)
        {
            S.Accounts.RemoveAll(x => x.Key == a.Key);
            S.Accounts.Add(a);
            S.Current = a.Key;
            var srv = a.Server.TrimEnd('/');
            S.ServerHistory.Remove(srv);
            S.ServerHistory.Insert(0, srv);
            if (S.ServerHistory.Count > 8) S.ServerHistory.RemoveRange(8, S.ServerHistory.Count - 8);
            if (string.IsNullOrEmpty(S.SyncOwner)) S.SyncOwner = a.Key;
        }
        Save();
    }

    public static void RemoveAccount(string key)
    {
        lock (L)
        {
            S.Accounts.RemoveAll(x => x.Key == key);
            if (S.Current == key) S.Current = S.Accounts.FirstOrDefault()?.Key ?? "";
        }
        Save();
    }
}
