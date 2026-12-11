using System.Text.Json;
using Windows.Networking.Connectivity;

namespace CloudWin;

/// <summary>Stav jedného súboru v zložke (podobne ako tabuľka files v Android aplikácii).</summary>
public class FileState
{
    public long Size { get; set; }
    public long Mtime { get; set; }
    /// <summary>kedy sme súbor (alebo jeho poslednú zmenu) prvýkrát videli – od toho sa ráta oneskorenie nahratia</summary>
    public long Seen { get; set; }
    public bool Done { get; set; }
    public string UploadId { get; set; }
    public string Error { get; set; }
    public int Tries { get; set; }
}

public record PairStats(int Done, int Pending, int Errors);

/// <summary>
/// Synchronizácia zložiek počítač → Cloud. Nové a zmenené súbory sa nahrajú až po nastavenom oneskorení (1–250 s),
/// aby sa nenahrávalo niečo, čo hneď zmažeš alebo ešte upravuješ (napr. screenshot).
/// </summary>
public class SyncEngine : IDisposable
{
    public const int MaxTries = 5;
    private static readonly string[] SkipExt = { ".tmp", ".part", ".crdownload", ".partial", ".download", ".lnk", ".!ut" };
    private static readonly string[] SkipNames = { "desktop.ini", "thumbs.db", ".ds_store" };

    private readonly AutoResetEvent _wake = new(false);
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new();
    private readonly object _lock = new();
    private Thread _thread;
    private volatile bool _stop;
    private CancellationTokenSource _cts = new();
    private long _lastFull;

    public bool Running { get; private set; }
    public string Status { get; private set; } = "";
    /// <summary>čas (ms), kedy bude pripravený najbližší čakajúci súbor; 0 = nič nečaká</summary>
    public long NextDue { get; private set; }
    public event Action StatusChanged;
    public event Action<string> AuthFailed;
    public event Action<string, bool> Uploaded;

    public static string StateDir => Path.Combine(AppInfo.DataDir, "sync");

    public void Start()
    {
        if (_thread != null) return;
        _stop = false;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Cloud sync" };
        _thread.Start();
        RefreshWatchers();
    }

    public void Stop()
    {
        _stop = true;
        _cts.Cancel();
        _wake.Set();
        lock (_watchers) { foreach (var w in _watchers.Values) w.Dispose(); _watchers.Clear(); }
        _thread?.Join(3000);
        _thread = null;
    }

    public void Dispose() => Stop();

    /// <summary>Spustí kontrolu hneď (napr. tlačidlo „Synchronizovať teraz“).</summary>
    public void Kick(bool full = true) { if (full) _lastFull = 0; _wake.Set(); }

    /// <summary>Sledovanie zmien v pridaných zložkách – nový súbor spustí kontrolu bez čakania na interval.</summary>
    public void RefreshWatchers()
    {
        lock (_watchers)
        {
            var want = Settings.S.Pairs.Where(p => p.Enabled && Directory.Exists(p.Local)).ToDictionary(p => p.Id);
            foreach (var id in _watchers.Keys.ToList())
                if (!want.ContainsKey(id) || !string.Equals(_watchers[id].Path, want[id].Local, StringComparison.OrdinalIgnoreCase) || _watchers[id].IncludeSubdirectories != want[id].Subfolders)
                { _watchers[id].Dispose(); _watchers.Remove(id); }
            foreach (var p in want.Values)
            {
                if (_watchers.ContainsKey(p.Id)) continue;
                try
                {
                    var w = new FileSystemWatcher(p.Local) { IncludeSubdirectories = p.Subfolders, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite, InternalBufferSize = 64 * 1024 };
                    FileSystemEventHandler h = (_, _) => _wake.Set();
                    w.Created += h; w.Changed += h; w.Renamed += (_, _) => _wake.Set();
                    w.EnableRaisingEvents = true;
                    _watchers[p.Id] = w;
                }
                catch (Exception ex) { Log.Error($"Zložku {p.Local} sa nedá sledovať: {ex.Message}"); }
            }
        }
    }

    private void Loop()
    {
        while (!_stop)
        {
            long wait = Math.Max(1, Settings.S.IntervalMin) * 60_000L;
            try
            {
                if (CanRun(out var why))
                {
                    RunOnce(_cts.Token);
                }
                else SetStatus(why);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Error("Synchronizácia: " + ex.Message); SetStatus("Chyba: " + ex.Message); }
            if (NextDue > 0) wait = Math.Clamp(NextDue - AppInfo.Now + 200, 500, wait);
            // po udalosti zo sledovania zložky ešte chvíľu počkáme, kým sa súbor dopíše
            if (_wake.WaitOne((int)Math.Min(wait, int.MaxValue)) && !_stop) Thread.Sleep(700);
        }
    }

    private bool CanRun(out string why)
    {
        why = "";
        var s = Settings.S;
        if (!s.SyncEnabled) { why = "Synchronizácia je vypnutá"; return false; }
        if (!s.Pairs.Any(p => p.Enabled)) { why = "Žiadne zložky na synchronizáciu"; return false; }
        var acc = SyncAccount();
        if (acc == null || acc.Token == "") { why = "Účet na synchronizáciu nie je prihlásený"; return false; }
        if (!NetworkOk(out why)) return false;
        return true;
    }

    public static Account SyncAccount() =>
        Settings.S.Accounts.FirstOrDefault(a => a.Key == Settings.S.SyncOwner) ?? Settings.Current;

    public static bool NetworkOk(out string why)
    {
        why = "";
        try
        {
            var prof = NetworkInformation.GetInternetConnectionProfile();
            if (prof == null || prof.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.None) { why = "Bez pripojenia k internetu"; return false; }
            if (Settings.S.UnmeteredOnly)
            {
                var cost = prof.GetConnectionCost();
                if (cost.NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable || cost.Roaming || cost.OverDataLimit)
                { why = "Čaká na neobmedzenú sieť (pripojenie je merané)"; return false; }
            }
        }
        catch { }
        return true;
    }

    private void SetStatus(string s) { if (Status == s) return; Status = s; try { StatusChanged?.Invoke(); } catch { } }

    /// <summary>Jeden prechod všetkých zložiek. Vráti počet nahratých súborov.</summary>
    public int RunOnce(CancellationToken ct)
    {
        var acc = SyncAccount();
        if (acc == null) return 0;
        var api = new Api(acc.Server, acc.Token);
        int total = 0;
        long next = 0;
        int pending = 0;
        Running = true;
        try
        {
            foreach (var pair in Settings.S.Pairs.Where(p => p.Enabled).ToList())
            {
                ct.ThrowIfCancellationRequested();
                var r = RunPair(api, pair, ct);
                total += r.uploaded;
                pending += r.pending;
                if (r.nextDue > 0 && (next == 0 || r.nextDue < next)) next = r.nextDue;
            }
            _lastFull = AppInfo.Now;
        }
        finally { Running = false; }
        NextDue = next;
        if (pending > 0)
        {
            var sec = next > 0 ? Math.Max(1, (next - AppInfo.Now + 999) / 1000) : 0;
            SetStatus(sec > 0 ? $"Čaká na nahratie: {pending} (o {sec} s)" : $"Čaká na nahratie: {pending}");
        }
        else SetStatus($"Synchronizované {DateTime.Now:HH:mm}");
        return total;
    }

    /// <summary>Spracuje jednu zložku. Verejné kvôli samotestu.</summary>
    public (int uploaded, int pending, long nextDue) RunPair(Api api, SyncPair pair, CancellationToken ct)
    {
        if (!Directory.Exists(pair.Local))
        {
            SetPairError(pair, "Zložka v počítači neexistuje: " + pair.Local);
            return (0, 0, 0);
        }
        var state = LoadState(pair.Id);
        var now = AppInfo.Now;
        var files = Scan(pair);
        var seenRel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool dirty = false;

        foreach (var f in files)
        {
            var rel = Path.GetRelativePath(pair.Local, f.FullName).Replace('\\', '/');
            seenRel.Add(rel);
            long mtime = new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds();
            if (!state.TryGetValue(rel, out var st))
            {
                st = new FileState { Size = f.Length, Mtime = mtime, Seen = now, Done = !pair.Initialized && !pair.IncludeExisting };
                state[rel] = st; dirty = true;
            }
            else if (st.Size != f.Length || st.Mtime != mtime)
            {
                // zmenený súbor – oneskorenie začína znova
                st.Size = f.Length; st.Mtime = mtime; st.Seen = now; st.Done = false; st.Error = null; st.Tries = 0; dirty = true;
            }
        }
        foreach (var gone in state.Keys.Where(k => !seenRel.Contains(k)).ToList()) { state.Remove(gone); dirty = true; }
        if (!pair.Initialized) { pair.Initialized = true; Settings.Save(); }
        if (dirty) SaveState(pair.Id, state);

        int uploaded = 0, pending = 0;
        long next = 0;
        long delay = Math.Clamp(pair.UploadDelay, 1, 250) * 1000L;
        foreach (var (rel, st) in state.OrderBy(k => k.Value.Seen).ToList())
        {
            if (st.Done || st.Tries >= MaxTries) continue;
            ct.ThrowIfCancellationRequested();
            var due = st.Seen + delay;
            if (due > AppInfo.Now) { pending++; if (next == 0 || due < next) next = due; continue; }
            var path = Path.Combine(pair.Local, rel.Replace('/', '\\'));
            if (!CanRead(path)) { pending++; var d2 = AppInfo.Now + 5000; if (next == 0 || d2 < next) next = d2; continue; }
            try
            {
                SetStatus($"Nahrávam {rel}…");
                var akey = "sync:" + pair.Id + ":" + rel;
                var folderPath = RemoteFolderOf(pair, rel);
                Activity.Begin(akey, Path.GetFileName(path), folderPath, st.Size);
                JsonElement res;
                try
                {
                    res = api.UploadFile(path, pair.RemoteId, rel, st.UploadId, id => { st.UploadId = id; SaveState(pair.Id, state); },
                        (d, t) => Activity.Progress(akey, d, t), ct).GetAwaiter().GetResult();
                }
                finally { Activity.End(akey); }
                st.Done = true; st.Error = null; st.Tries = 0; st.UploadId = null;
                uploaded++;
                var how = res.Bool("unchanged") ? "bez zmeny" : res.Bool("versioned") ? "nová verzia" : "nahraté";
                Log.Info($"{pair.LocalName}/{rel} → {pair.RemotePath} ({how})");
                if (!res.Bool("unchanged"))
                    Activity.Add(new Activity.Item { Name = Path.GetFileName(path), Folder = folderPath, FolderId = pair.RemoteId, Kind = res.Bool("versioned") ? "ver" : "up", Local = pair.DeleteAfter ? null : path, Size = st.Size });
                try { Uploaded?.Invoke(rel, true); } catch { }
                if (pair.DeleteAfter) Recycle(path);
            }
            catch (OperationCanceledException) { throw; }
            catch (ApiException ex) when (ex.Code == 401)
            {
                SaveState(pair.Id, state);
                SetStatus("Prihlásenie vypršalo");
                try { AuthFailed?.Invoke(ex.Message); } catch { }
                throw new OperationCanceledException();
            }
            catch (Exception ex)
            {
                st.Tries++; st.Error = ex.Message;
                Log.Error($"{pair.LocalName}/{rel}: {ex.Message}");
                if (st.Tries >= MaxTries)
                    Activity.Add(new Activity.Item { Name = Path.GetFileName(path), Folder = RemoteFolderOf(pair, rel), FolderId = pair.RemoteId, Kind = "err", Msg = ex.Message, Local = path });
                if (st.Tries < MaxTries) { st.Seen = AppInfo.Now; pending++; var d3 = AppInfo.Now + 30_000L * st.Tries; if (next == 0 || d3 < next) next = d3; }
                try { Uploaded?.Invoke(rel, false); } catch { }
            }
            SaveState(pair.Id, state);
        }
        var errs = state.Values.Count(s => !s.Done && s.Tries >= MaxTries);
        SetPairError(pair, errs > 0 ? $"Nepodarilo sa nahrať: {errs}" : null);
        return (uploaded, pending, next);
    }

    private static string RemoteFolderOf(SyncPair p, string rel)
    {
        var dir = Path.GetDirectoryName(rel.Replace('/', '\\'))?.Replace('\\', '/');
        return string.IsNullOrEmpty(dir) ? p.RemotePath : p.RemotePath + " / " + dir.Replace("/", " / ");
    }

    /// <summary>Súhrn pre panel: čaká, chyby, najbližší termín.</summary>
    public long LastRun => _lastFull;

    private static void SetPairError(SyncPair p, string err)
    {
        if (p.LastError == err) return;
        p.LastError = err;
        Settings.Save();
    }

    private static List<FileInfo> Scan(SyncPair pair)
    {
        var opt = new EnumerationOptions { RecurseSubdirectories = pair.Subfolders, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.Temporary };
        var list = new List<FileInfo>();
        foreach (var f in new DirectoryInfo(pair.Local).EnumerateFiles("*", opt))
        {
            var n = f.Name.ToLowerInvariant();
            if (n.StartsWith("~$") || n.StartsWith(".~") || SkipNames.Contains(n) || SkipExt.Any(e => n.EndsWith(e))) continue;
            if ((f.Attributes & FileAttributes.Offline) != 0) continue;
            list.Add(f);
        }
        return list;
    }

    private static bool CanRead(string path)
    {
        try { using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); return true; }
        catch { return false; }
    }

    private static void Recycle(string path)
    {
        try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); }
        catch (Exception ex)
        {
            try { File.Delete(path); }
            catch { Log.Error($"Súbor {path} sa nedá zmazať: {ex.Message}"); }
        }
    }

    // ---------- stav ----------
    private static readonly object StateLock = new();

    public static Dictionary<string, FileState> LoadState(string pairId)
    {
        lock (StateLock)
        {
            var f = Path.Combine(StateDir, pairId + ".json");
            try { if (File.Exists(f)) return JsonSerializer.Deserialize<Dictionary<string, FileState>>(File.ReadAllText(f)) ?? new(); }
            catch { }
            return new Dictionary<string, FileState>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static void SaveState(string pairId, Dictionary<string, FileState> st)
    {
        lock (StateLock)
        {
            Directory.CreateDirectory(StateDir);
            var f = Path.Combine(StateDir, pairId + ".json");
            File.WriteAllText(f + ".tmp", JsonSerializer.Serialize(st));
            File.Move(f + ".tmp", f, true);
        }
    }

    public static void DeleteState(string pairId) { try { File.Delete(Path.Combine(StateDir, pairId + ".json")); } catch { } }

    public static PairStats Stats(string pairId)
    {
        var st = LoadState(pairId);
        return new PairStats(st.Values.Count(s => s.Done), st.Values.Count(s => !s.Done && s.Tries < MaxTries), st.Values.Count(s => !s.Done && s.Tries >= MaxTries));
    }

    /// <summary>Chybné súbory skúsiť nahrať znova.</summary>
    public void Requeue(string pairId)
    {
        var st = LoadState(pairId);
        foreach (var s in st.Values.Where(s => !s.Done)) { s.Tries = 0; s.Error = null; s.Seen = 0; }
        SaveState(pairId, st);
        Kick();
    }

    public static List<(string rel, string err)> Errors(string pairId) =>
        LoadState(pairId).Where(k => !k.Value.Done && k.Value.Error != null).Select(k => (k.Key, k.Value.Error)).ToList();
}
