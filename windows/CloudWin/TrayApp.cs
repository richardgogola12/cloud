using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace CloudWin;

/// <summary>
/// Klient v systémovej lište (ako Disk Google pre počítač): panel s aktivitou, predvoľby, prihlásenie,
/// synchronizácia zložiek, nahrávanie, upozornenia, screenshoty a aktualizácie. Webové rozhranie sa otvára v prehliadači.
/// </summary>
public class TrayApp : ApplicationContext
{
    private readonly Form _ui = new() { ShowInTaskbar = false, Size = new Size(1, 1) };
    private readonly NotifyIcon _icon = new() { Icon = AppInfo.Icon, Text = "Cloud", Visible = true };
    private readonly SyncEngine _sync = new();
    private readonly ScreenshotWatcher _shots;
    private readonly Hotkey _hotkey;
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 60_000 };
    private readonly System.Windows.Forms.Timer _push = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };
    private readonly PanelForm _panel;
    private UiForm _prefs, _login;
    private CanvasForm _canvas;
    private Action _balloonClick;
    private List<RemoteFolder> _folders;
    private JsonElement _notifs;
    private JsonElement _quota;
    private Updater.Release _update;
    private string _iconState = "";
    private readonly ConcurrentQueue<(string path, string rel, int folder, string folderPath)> _jobs = new();
    private int _queued;
    private Task _uploader;
    private string _prefsSection;
    private bool _prefsAdd;

    /// <summary>samotest: bez odkazov v systéme a bez pipe</summary>
    public static bool TestMode { get; set; }
    internal PanelForm Panel => _panel;
    internal UiForm Prefs => _prefs;
    internal UiForm Login => _login;
    internal void OpenPrefs(string section) => ShowPrefs(section, false);
    internal void OpenLogin() => ShowLogin();
    internal void Exit() => Quit();

    public TrayApp(string[] args)
    {
        _ = _ui.Handle; // handle pre BeginInvoke z iných vlákien
        _panel = new PanelForm();
        Wire(_panel);
        _ = _panel.Handle;

        _shots = new ScreenshotWatcher();
        _shots.Captured += (png, name) => _ui.BeginInvoke(() => OnShot(png, name));
        _shots.Apply();
        _hotkey = new Hotkey();
        _hotkey.Pressed += StartSnip;
        _hotkey.Apply(Settings.S.SnipHotkey);

        _icon.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) _panel.Toggle(); };
        _icon.BalloonTipClicked += (_, _) => { var a = _balloonClick; _balloonClick = null; a?.Invoke(); };
        _icon.ContextMenuStrip = new ContextMenuStrip();
        _icon.ContextMenuStrip.Items.Add("Otvoriť Cloud", null, (_, _) => _panel.ShowAtTray());
        _icon.ContextMenuStrip.Items.Add("Otvoriť Cloud v prehliadači", null, (_, _) => OpenWeb(null));
        _icon.ContextMenuStrip.Items.Add("Plátno (screenshoty)", null, (_, _) => ShowCanvas());
        _icon.ContextMenuStrip.Items.Add("Predvoľby", null, (_, _) => ShowPrefs(null, false));
        _icon.ContextMenuStrip.Items.Add(new ToolStripSeparator());
        _icon.ContextMenuStrip.Items.Add("Ukončiť Cloud", null, (_, _) => Quit());

        _sync.StatusChanged += Changed;
        _sync.AuthFailed += msg => _ui.BeginInvoke(() => Balloon("Cloud", msg + " Klikni sem.", ToolTipIcon.Warning, ShowLogin));
        Activity.Changed += Changed;
        Log.Added += _ => { if (_prefs is { IsDisposed: false, Visible: true }) Changed(); };
        _sync.Start();

        _push.Tick += (_, _) => { _push.Stop(); PushState(); };
        _tick.Tick += (_, _) => { if (_panel.Visible) PushState(); else UpdateIcon(); };
        _tick.Start();
        _poll.Tick += async (_, _) => await Poll();
        _poll.Start();
        if (!TestMode)
        {
            SingleInstance.Listen(a => _ui.BeginInvoke(() => HandleArgs(a, false)));
            Installer.Integrate();
        }
        CanvasForm.FolderPath = id => _folders?.FirstOrDefault(f => f.Id == id)?.Path ?? (id == 0 ? "Môj disk" : "Cloud");

        _ui.BeginInvoke(async () =>
        {
            if (!Settings.LoggedIn) ShowLogin();
            else HandleArgs(args, true);
            _ = Drive.Reconnect().ContinueWith(_ => Changed());
            await Poll();
            await AutoUpdate();
        });
    }

    /// <summary>Argumenty: --upload súbory (Odoslať do), --canvas, --minimized (po štarte Windows), --show.</summary>
    private void HandleArgs(string[] args, bool startup)
    {
        args ??= Array.Empty<string>();
        var ssoUrl = args.FirstOrDefault(a => a.StartsWith("cloudwin://", StringComparison.OrdinalIgnoreCase));
        if (ssoUrl != null) { _ = FinishSso(ssoUrl); return; }
        var files = args.Where(a => !a.StartsWith("--")).ToList();
        if (args.Contains("--upload") || files.Count > 0) { AskUpload(files); return; }
        if (args.Contains("--canvas")) { ShowCanvas(); return; }
        if (args.Contains("--snip")) { StartSnip(); return; }
        if (args.Contains("--updated")) Balloon("Cloud", "Aplikácia bola aktualizovaná na verziu " + AppInfo.Version + ".", ToolTipIcon.Info, () => _panel.ShowAtTray());
        if (startup && args.Contains("--minimized")) return;
        _panel.ShowAtTray();
    }

    // ======================================================================
    // stav pre rozhranie
    // ======================================================================
    private void Changed()
    {
        if (_ui.InvokeRequired) { try { _ui.BeginInvoke(Changed); } catch { } return; }
        if (!_push.Enabled) _push.Start();
    }

    private object BuildState()
    {
        var s = Settings.S;
        var acc = Settings.Current;
        var syncAcc = SyncEngine.SyncAccount();
        var stats = s.Pairs.ToDictionary(p => p.Id, p => SyncEngine.Stats(p.Id));
        var active = Activity.ActiveList();
        var now = AppInfo.Now;
        string offline = SyncEngine.NetworkOk(out var why) ? null : why;
        string folderOf(int id) => _folders?.FirstOrDefault(f => f.Id == id)?.Path;
        var showLog = _prefs is { IsDisposed: false, Visible: true };
        return new
        {
            version = AppInfo.Version,
            update = Updater.IsNewer(_update) ? _update.Name : null,
            servers = s.ServerHistory,
            account = acc == null ? null : new { name = acc.Name, email = acc.Email, host = Host(acc.Server) },
            accounts = s.Accounts.Select(a => new { key = a.Key, name = a.Name, email = a.Email, host = Host(a.Server), current = a.Key == s.Current, sync = a.Key == syncAcc?.Key }),
            quota = _quota.ValueKind == JsonValueKind.Object ? new { used = _quota.Long("used"), quota = _quota.Long("quota"), used_h = _quota.Str("used_h"), quota_h = _quota.Str("quota_h") } : null,
            sync = new
            {
                enabled = s.SyncEnabled,
                pairs = s.Pairs.Count(p => p.Enabled),
                pending = s.Pairs.Where(p => p.Enabled).Sum(p => stats[p.Id].Pending),
                errors = s.Pairs.Where(p => p.Enabled).Sum(p => stats[p.Id].Errors),
                queue = Math.Max(active.Count, _queued),
                problem = s.Pairs.Where(p => p.Enabled && p.LastError != null && !p.LastError.StartsWith("Nepodarilo")).Select(p => p.LastError).FirstOrDefault(),
                uploading = active.Count > 0 ? new { name = active[0].Name, pct = active[0].Pct } : null,
                active = active.Select(a => new { name = a.Name, folder = a.Folder, size = a.Size, pct = a.Pct }),
                offline = s.SyncEnabled && s.Pairs.Any(p => p.Enabled) ? offline : null,
                last = _sync.LastRun,
                nextIn = _sync.NextDue > now ? (_sync.NextDue - now + 999) / 1000 : 0,
            },
            activity = Activity.Items.Select(a => new { name = a.Name, folder = a.Folder, time = a.Time, kind = a.Kind, local = a.Local, msg = a.Msg, size = a.Size, link = a.FolderId > 0 ? "index.php#folder/" + a.FolderId : "index.php" }),
            notifications = _notifs.ValueKind == JsonValueKind.Array ? (JsonElement?)_notifs : null,
            pairs = s.Pairs.Select(p => new
            {
                id = p.Id, name = p.LocalName, local = p.Local, remoteId = p.RemoteId, remotePath = folderOf(p.RemoteId) ?? p.RemotePath,
                delay = p.UploadDelay, subfolders = p.Subfolders, deleteAfter = p.DeleteAfter, enabled = p.Enabled,
                done = stats[p.Id].Done, pending = stats[p.Id].Pending, errors = stats[p.Id].Errors, lastError = p.LastError,
            }),
            drive = new
            {
                enabled = s.DriveEnabled, letter = s.DriveLetter, connected = Drive.Connected, busy = Drive.Busy, status = Drive.Status,
                letters = Drive.FreeLetters(), mine = s.DriveAccount == "" || s.DriveAccount == s.Current,
            },
            snip = new { hotkey = s.SnipHotkey, error = _hotkey?.Error, options = Hotkey.Options },
            settings = new Dictionary<string, object>
            {
                ["SyncEnabled"] = s.SyncEnabled, ["UnmeteredOnly"] = s.UnmeteredOnly, ["IntervalMin"] = s.IntervalMin, ["Autostart"] = s.Autostart,
                ["SendTo"] = s.SendTo, ["Notify"] = s.Notify, ["AutoUpdate"] = s.AutoUpdate, ["ShotsEnabled"] = s.ShotsEnabled, ["ShotsMode"] = s.ShotsMode,
                ["ShotsOpen"] = s.ShotsOpen, ["ShotsFolder"] = s.ShotsFolder, ["ShotsAutoUpload"] = s.ShotsAutoUpload, ["ShotsUploadFolder"] = s.ShotsUploadFolder,
            },
            log = showLog ? Log.All().AsEnumerable().Reverse().Take(300).Select(e => new { ts = e.Ts.ToString(e.Ts.Date == DateTime.Today ? "HH:mm:ss" : "d.M. HH:mm"), msg = e.Msg, ok = e.Ok }).ToList() : null,
        };
    }

    private static string Host(string server) { try { return new Uri(server).Host; } catch { return server; } }

    private void PushState()
    {
        object st = null;
        foreach (var f in new UiForm[] { _panel, _prefs })
        {
            if (f == null || f.IsDisposed || !f.Ready) continue;
            st ??= BuildState();
            f.Post(new { type = "state", state = st });
        }
        UpdateIcon();
    }

    /// <summary>Ikona v lište so stavom: nahrávanie (modrá šípka), pozastavené, chyba, neprihlásený.</summary>
    private void UpdateIcon()
    {
        var s = Settings.S;
        var active = Activity.ActiveList();
        var errors = s.Pairs.Where(p => p.Enabled).Sum(p => SyncEngine.Stats(p.Id).Errors) > 0 || s.Pairs.Any(p => p.Enabled && p.LastError != null);
        var st = !Settings.LoggedIn ? "off" : active.Count > 0 ? "up" : errors ? "err" : !s.SyncEnabled && s.Pairs.Count > 0 ? "pause" : "";
        var tip = st switch
        {
            "off" => "Cloud – nie si prihlásený",
            "up" => "Cloud – nahrávam " + active[0].Name,
            "err" => "Cloud – niektoré súbory sa nepodarilo nahrať",
            "pause" => "Cloud – synchronizácia pozastavená",
            _ => "Cloud – " + (_sync.Status is { Length: > 0 } x ? x : "všetko je zálohované"),
        };
        _icon.Text = tip.Length > 63 ? tip[..62] + "…" : tip;
        if (st == _iconState) return;
        _iconState = st;
        var old = _icon.Icon;
        _icon.Icon = st == "" ? AppInfo.Icon : TrayIcons.Badge(st);
        if (old != AppInfo.Icon) TrayIcons.Destroy(old);
    }

    // ======================================================================
    // správy z rozhrania
    // ======================================================================
    private void Wire(UiForm f) => f.PageMessage += async (form, m) =>
    {
        try { await OnMessage(form, m); }
        catch (Exception ex) { Log.Error("Rozhranie (" + m.Str("type") + "): " + ex.Message); form.Post(new { type = "toast", msg = ex.Message }); }
    };

    private async Task OnMessage(UiForm form, JsonElement m)
    {
        switch (m.Str("type"))
        {
            case "ready":
                if (form.View == "login") form.Post(new { type = "state", state = new { servers = Settings.S.ServerHistory, accounts = Settings.S.Accounts.Select(a => a.Email) } });
                else form.Post(new { type = "state", state = BuildState(), section = _prefsSection, add = form == _prefs && _prefsAdd });
                if (form == _prefs) _prefsAdd = false;
                break;
            case "hide": if (form is PanelForm) form.Hide(); break;
            case "close": form.Close(); break;
            case "open-web": OpenWeb(m.Str("link", null)); break;
            case "open-local": _panel.Hide(); Shell.Reveal(m.Str("path")); break;
            case "open-canvas": ShowCanvas(); break;
            case "open-data": Shell.Open(AppInfo.DataDir); break;
            case "open-logfile": Shell.Open(Path.Combine(AppInfo.DataDir, "cloud.log")); break;
            case "prefs": ShowPrefs(m.Str("section", null), m.Bool("add")); break;
            case "quit": Quit(); break;
            case "sync-now": _sync.Kick(); break;
            case "requeue": _sync.Requeue(m.Str("id")); Changed(); break;
            case "requeue-all": foreach (var p in Settings.S.Pairs) _sync.Requeue(p.Id); Changed(); break;
            case "set": SetSetting(m.Str("key"), m.GetProperty("value")); break;
            case "log": Changed(); break;
            case "check-update": await CheckUpdate(true); break;
            case "install-update": if (_update != null && Updater.IsNewer(_update)) await AskInstall(_update); else await CheckUpdate(true); break;
            case "notif-read":
                if (Api.ForCurrent() is { } napi)
                {
                    try { await napi.NotificationsRead(); _notifs = (await napi.NotificationList()).GetProperty("items").Clone(); Changed(); } catch { }
                }
                break;
            case "folders": form.Post(new { type = "folders", list = FolderList(await Folders()) }); break;
            case "mkdir":
                try
                {
                    var api = Api.ForCurrent() ?? throw new ApiException("Nie si prihlásený.");
                    var id = await api.Mkdir((int)m.Long("parent"), m.Str("name").Trim());
                    _folders = null;
                    form.Post(new { type = "mkdir", ok = true, id, list = FolderList(await Folders()) });
                }
                catch (Exception ex) { form.Post(new { type = "mkdir", ok = false, error = ex.Message }); }
                break;
            case "pick-folder":
                {
                    using var d = new FolderBrowserDialog { Description = "Zložka, ktorá sa bude zálohovať do Cloudu", UseDescriptionForTitle = true, SelectedPath = m.Str("path") };
                    if (d.ShowDialog(form) == DialogResult.OK) form.Post(new { type = "picked", path = d.SelectedPath });
                    break;
                }
            case "pair-save": SavePair(form, m.GetProperty("pair")); break;
            case "pair-remove":
                {
                    var id = m.Str("id");
                    Settings.S.Pairs.RemoveAll(p => p.Id == id);
                    Settings.Save(); SyncEngine.DeleteState(id); _sync.RefreshWatchers(); Changed();
                    break;
                }
            case "pair-toggle":
                {
                    var p = Settings.S.Pairs.FirstOrDefault(x => x.Id == m.Str("id"));
                    if (p != null) { p.Enabled = m.Bool("value"); Settings.Save(); _sync.RefreshWatchers(); _sync.Kick(); Changed(); }
                    break;
                }
            case "pick-files":
                {
                    _panel.AllowStay = true;
                    bool ok; string[] names;
                    using (var d = new OpenFileDialog { Multiselect = true, Title = "Nahrať do Cloudu" })
                    {
                        ok = d.ShowDialog(_panel) == DialogResult.OK;
                        names = d.FileNames;
                    }
                    _panel.AllowStay = false;
                    if (ok) AskUpload(names.ToList());
                    break;
                }
            case "upload-start":
                {
                    var folder = (int)m.Long("folder");
                    Settings.S.UploadFolder = folder; Settings.Save();
                    Enqueue(m.GetProperty("files").EnumerateArray().Select(x => x.GetString()).ToList(), folder);
                    break;
                }
            case "snip": StartSnip(); break;
            case "drive-connect":
                {
                    Changed();
                    var r = await Drive.Connect(m.Str("letter"));
                    form.Post(new { type = "toast", msg = r.ok ? $"Cloud je v Prieskumníkovi ako jednotka {Settings.S.DriveLetter}:" : r.msg });
                    if (r.ok) Shell.Open(Settings.S.DriveLetter + ":\\");
                    Changed();
                    break;
                }
            case "drive-disconnect": Changed(); await Drive.Disconnect(); Changed(); break;
            case "drive-open":
                _panel.Hide();
                if (Drive.Connected) Shell.Open(Settings.S.DriveLetter + ":\\");
                else { await Drive.Reconnect(); if (Drive.Connected) Shell.Open(Settings.S.DriveLetter + ":\\"); else ShowPrefs("drive", false); }
                Changed();
                break;
            case "switch-account": Switch(m.Str("key")); break;
            case "add-account": ShowLogin(); break;
            case "logout": await Logout(m.Str("key")); break;
            case "login": await DoLogin(form, m); break;
            case "sso-login": await StartSso(form, m); break;
        }
    }

    private static object FolderList(List<RemoteFolder> l) => l.Select(f => new { id = f.Id, path = f.Path }).ToList();

    private void ShowPrefs(string section, bool add)
    {
        _prefsSection = section ?? "pc"; _prefsAdd = add;
        if (_panel.Visible) _panel.Hide();
        if (_prefs == null || _prefs.IsDisposed)
        {
            _prefs = new UiForm("prefs", "Cloud – predvoľby", new Size(980, 660), "&section=" + _prefsSection) { MinimumSize = new Size(760, 480) };
            Wire(_prefs);
            _prefs.FormClosed += (_, _) => _prefs = null;
        }
        else if (_prefs.Ready) { _prefs.Post(new { type = "section", section = _prefsSection, add }); _prefsAdd = false; }
        Native.BringToFront(_prefs);
        Changed();
    }

    private void ShowLogin()
    {
        if (_login != null && !_login.IsDisposed) { Native.BringToFront(_login); return; }
        _panel.Hide();
        _login = new UiForm("login", "Cloud – prihlásenie", new Size(460, 640)) { FormBorderStyle = FormBorderStyle.FixedSingle, MaximizeBox = false };
        Wire(_login);
        _login.FormClosed += (_, _) => _login = null;
        Native.BringToFront(_login);
    }

    private CanvasForm Canvas()
    {
        if (_canvas is { IsDisposed: false }) return _canvas;
        _canvas = new CanvasForm(_shots);
        _canvas.SnipRequested += StartSnip;
        return _canvas;
    }
    private void ShowCanvas() { _panel.Hide(); Canvas().ShowFront(); }

    private void OpenWeb(string link)
    {
        var acc = Settings.Current;
        if (acc == null) { ShowLogin(); return; }
        _panel.Hide();
        Shell.Open(string.IsNullOrEmpty(link) ? acc.Server + "/index.php"
            : link.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? link : acc.Server + "/" + link.TrimStart('/'));
    }

    public void Balloon(string title, string text, ToolTipIcon icon, Action click)
    {
        _balloonClick = click;
        _icon.ShowBalloonTip(6000, title, string.IsNullOrEmpty(text) ? " " : text, icon);
    }

    // ---------- nastavenia ----------
    private static readonly HashSet<string> Allowed = new()
    {
        "SyncEnabled", "UnmeteredOnly", "IntervalMin", "SyncOwner", "Autostart", "SendTo", "Notify", "AutoUpdate",
        "ShotsEnabled", "ShotsMode", "ShotsOpen", "ShotsFolder", "ShotsAutoUpload", "ShotsUploadFolder", "SnipHotkey",
    };

    private void SetSetting(string key, JsonElement v)
    {
        if (!Allowed.Contains(key)) return;
        var prop = typeof(AppSettings).GetProperty(key, BindingFlags.Public | BindingFlags.Instance);
        if (prop == null) return;
        object val;
        if (prop.PropertyType == typeof(bool)) val = v.ValueKind == JsonValueKind.True;
        else if (prop.PropertyType == typeof(int)) val = v.ValueKind == JsonValueKind.Number ? v.GetInt32() : int.TryParse(v.ToString(), out var i) ? i : 0;
        else val = v.ToString();
        if (key == "IntervalMin") val = Math.Clamp((int)val, 1, 1440);
        if (key == "ShotsMode") val = Math.Clamp((int)val, 0, 1);
        if (key == "SnipHotkey" && !Hotkey.Options.Contains((string)val)) return;
        prop.SetValue(Settings.S, val);
        Settings.Save();
        if (key is "Autostart" or "SendTo") Installer.Integrate();
        if (key.StartsWith("Shots")) _shots.Apply();
        if (key == "SnipHotkey")
        {
            if (!Hotkey.Options.Contains((string)val)) return;
            _hotkey.Apply((string)val);
            if (_hotkey.Error != null) Toast($"Skratku {_hotkey.Error} už používa iný program – vyber inú.");
        }
        if (key is "SyncEnabled" or "UnmeteredOnly" or "SyncOwner" or "IntervalMin") _sync.Kick();
        Changed();
    }

    private void SavePair(UiForm form, JsonElement j)
    {
        var local = j.Str("local").Trim();
        if (!Directory.Exists(local)) { form.Post(new { type = "pair-saved", ok = false, error = "Zložka v počítači neexistuje." }); return; }
        var id = j.Str("id");
        if (Settings.S.Pairs.Any(x => x.Id != id && string.Equals(x.Local.TrimEnd('\\'), local.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
        { form.Post(new { type = "pair-saved", ok = false, error = "Táto zložka sa už zálohuje." }); return; }
        var p = Settings.S.Pairs.FirstOrDefault(x => x.Id == id);
        var isNew = p == null;
        if (isNew) { p = new SyncPair { IncludeExisting = j.Bool("includeExisting") }; Settings.S.Pairs.Add(p); }
        else if (!string.Equals(p.Local, local, StringComparison.OrdinalIgnoreCase)) { SyncEngine.DeleteState(p.Id); p.Initialized = false; }
        p.Local = local;
        p.RemoteId = (int)j.Long("remoteId");
        p.RemotePath = j.Str("remotePath", "Môj disk");
        p.UploadDelay = Math.Clamp((int)j.Long("delay", 10), 1, 250);
        p.Subfolders = j.Bool("subfolders");
        p.DeleteAfter = j.Bool("deleteAfter");
        p.LastError = null;
        if (string.IsNullOrEmpty(Settings.S.SyncOwner) && Settings.Current != null) Settings.S.SyncOwner = Settings.Current.Key;
        Settings.Save();
        _sync.RefreshWatchers();
        _sync.Kick();
        form.Post(new { type = "pair-saved", ok = true, msg = isNew ? "Zložka sa bude zálohovať" : "Uložené" });
        Changed();
    }

    private async Task<List<RemoteFolder>> Folders()
    {
        if (_folders != null) return _folders;
        var api = Api.ForCurrent();
        if (api == null) return new List<RemoteFolder>();
        try { _folders = await Task.Run(() => api.Folders()); }
        catch (Exception ex) { Log.Error("Zložky v Cloude: " + ex.Message); return new List<RemoteFolder> { new(0, "Môj disk", false) }; }
        return _folders;
    }

    // ---------- nahrávanie ----------
    private void AskUpload(List<string> paths)
    {
        if (!Settings.LoggedIn) { ShowLogin(); return; }
        _panel.ShowAtTray();
        if (paths == null || paths.Count == 0) return;
        var files = paths.Where(p => File.Exists(p) || Directory.Exists(p)).Select(p => new
        {
            name = Path.GetFileName(p.TrimEnd('\\')), path = p, dir = Directory.Exists(p),
            size = File.Exists(p) ? new FileInfo(p).Length : 0,
        }).ToList();
        _panel.Post(new { type = "upload", files, folder = Settings.S.UploadFolder });
    }

    private void Enqueue(List<string> paths, int folder)
    {
        var api = Api.ForCurrent();
        if (api == null) return;
        var fpath = _folders?.FirstOrDefault(f => f.Id == folder)?.Path ?? "Môj disk";
        foreach (var p in paths)
        {
            if (File.Exists(p)) { _jobs.Enqueue((p, "", folder, fpath)); Interlocked.Increment(ref _queued); }
            else if (Directory.Exists(p))
            {
                var root = Path.GetDirectoryName(p.TrimEnd('\\')) ?? p;
                foreach (var f in Directory.EnumerateFiles(p, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }))
                { _jobs.Enqueue((f, Path.GetRelativePath(root, f).Replace('\\', '/'), folder, fpath)); Interlocked.Increment(ref _queued); }
            }
        }
        if (_uploader == null || _uploader.IsCompleted) _uploader = Task.Run(() => UploadLoop(api));
        Changed();
    }

    private async Task UploadLoop(Api api)
    {
        while (_jobs.TryDequeue(out var j))
        {
            var key = "up:" + j.path;
            var dir = Path.GetDirectoryName(j.rel.Replace('/', '\\'))?.Replace('\\', '/');
            var where = string.IsNullOrEmpty(dir) ? j.folderPath : j.folderPath + " / " + dir.Replace("/", " / ");
            long size = 0;
            try
            {
                size = new FileInfo(j.path).Length;
                Activity.Begin(key, Path.GetFileName(j.path), where, size);
                var res = await api.UploadFile(j.path, j.folder, j.rel, null, null, (d, t) => Activity.Progress(key, d, t), CancellationToken.None);
                Activity.Add(new Activity.Item { Name = Path.GetFileName(j.path), Folder = where, FolderId = j.folder, Kind = res.Bool("versioned") ? "ver" : "up", Local = j.path, Size = size });
                Log.Info($"Nahraté: {j.path} → {where}");
            }
            catch (Exception ex)
            {
                Activity.Add(new Activity.Item { Name = Path.GetFileName(j.path), Folder = where, FolderId = j.folder, Kind = "err", Msg = ex.Message, Local = j.path });
                Log.Error($"{Path.GetFileName(j.path)}: {ex.Message}");
            }
            finally { Activity.End(key); Interlocked.Decrement(ref _queued); }
        }
        Changed();
    }

    // ---------- účty ----------
    private async Task DoLogin(UiForm form, JsonElement m)
    {
        var server = Api.Normalize(m.Str("server"));
        try
        {
            if (!Uri.TryCreate(server, UriKind.Absolute, out _)) throw new ApiException("Neplatná adresa servera.");
            var api = new Api(server);
            for (int attempt = 0; ; attempt++)
            {
                try { await api.Info(); break; }
                catch (ApiException ex) when (ex.Code == -1 && attempt == 0 && Trust.PendingFor(server) is { } p)
                {
                    if (!Trust.Ask(form, p)) throw;
                }
            }
            var j = await api.Login(m.Str("email"), m.Str("password"), m.Str("code"));
            await FinishLogin(form, server, j, m.Str("email"));
        }
        catch (ApiException ex) { form.Post(new { type = "login-result", ok = false, error = ex.Message, needCode = ex.NeedCode }); }
        catch (Exception ex) { form.Post(new { type = "login-result", ok = false, error = ex.Message }); }
    }

    private async Task FinishLogin(UiForm form, string server, JsonElement j, string fallbackEmail)
    {
        var user = j.GetProperty("user");
        var acc = new Account { Server = server, Email = user.Str("email", fallbackEmail), Name = user.Str("name") };
        acc.Token = j.Str("token");
        Settings.AddAccount(acc);
        Settings.S.LastNotifId = 0; Settings.Save();
        Log.Info($"Prihlásený {acc.Email} na {server}");
        _folders = null; _quota = default; _notifs = default;
        if (form is { IsDisposed: false })
        {
            form.Post(new { type = "login-result", ok = true });
            form.AllowClose = true; form.Close();
        }
        _ = _canvas?.SendFolders();
        _sync.Kick();
        await Poll();
        if (Settings.S.Pairs.Count == 0) ShowPrefs("pc", true); else _panel.ShowAtTray();
    }

    // ---------- spoločné prihlásenie (SSO) ----------
    private (string server, string verifier, DateTime at)? _sso;

    private static string B64u(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Otvorí prihlásenie v prehliadači; návrat príde ako cloudwin://sso?code=… (cez druhú inštanciu a pipe).</summary>
    private async Task StartSso(UiForm form, JsonElement m)
    {
        var server = Api.Normalize(m.Str("server"));
        try
        {
            if (!Uri.TryCreate(server, UriKind.Absolute, out _)) throw new ApiException("Neplatná adresa servera.");
            var api = new Api(server);
            JsonElement info = default;
            for (int attempt = 0; ; attempt++)
            {
                try { info = await api.Info(); break; }
                catch (ApiException ex) when (ex.Code == -1 && attempt == 0 && Trust.PendingFor(server) is { } p)
                {
                    if (!Trust.Ask(form, p)) throw;
                }
            }
            if (!(info.TryGetProperty("sso", out var on) && on.ValueKind == JsonValueKind.True))
                throw new ApiException("Server nemá zapnuté spoločné prihlásenie – prihlás sa e-mailom a heslom.");
            Installer.RegisterProtocol(Installer.Exe);
            var verifier = B64u(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
            var challenge = B64u(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier)));
            _sso = (server, verifier, DateTime.UtcNow);
            Shell.Open(server.TrimEnd('/') + "/sso_app.php?scheme=cloudwin&challenge=" + challenge
                + "&device=" + Uri.EscapeDataString(AppInfo.DeviceName));
            form.Post(new { type = "sso-wait" });
        }
        catch (ApiException ex) { form.Post(new { type = "login-result", ok = false, error = ex.Message }); }
        catch (Exception ex) { form.Post(new { type = "login-result", ok = false, error = ex.Message }); }
    }

    private async Task FinishSso(string url)
    {
        var pending = _sso;
        _sso = null;
        string code = null;
        try
        {
            var q = new Uri(url).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                .ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1]));
            q.TryGetValue("code", out code);
        }
        catch { }
        if (pending == null || code == null || DateTime.UtcNow - pending.Value.at > TimeSpan.FromMinutes(10))
        {
            Balloon("Cloud", "Prihlásenie vypršalo – skús to znova.", ToolTipIcon.Warning, ShowLogin);
            return;
        }
        try
        {
            var j = await new Api(pending.Value.server).SsoExchange(code, pending.Value.verifier);
            await FinishLogin(_login, pending.Value.server, j, "");
        }
        catch (Exception ex)
        {
            if (_login is { IsDisposed: false }) { _login.Post(new { type = "login-result", ok = false, error = ex.Message }); Native.BringToFront(_login); }
            else Balloon("Cloud", "Prihlásenie zlyhalo: " + ex.Message, ToolTipIcon.Error, ShowLogin);
        }
    }

    private void Switch(string key)
    {
        if (Settings.S.Accounts.All(a => a.Key != key)) return;
        Settings.S.Current = key;
        Settings.S.LastNotifId = 0;
        Settings.Save();
        _folders = null; _quota = default; _notifs = default;
        _ = _canvas?.SendFolders();
        _ = Poll();
        Changed();
    }

    private async Task Logout(string key)
    {
        var a = Settings.S.Accounts.FirstOrDefault(x => x.Key == key) ?? Settings.Current;
        if (a == null) return;
        if (Settings.S.DriveEnabled && Settings.S.DriveAccount == a.Key) await Drive.Disconnect();
        await new Api(a.Server, a.Token).Logout();
        Settings.RemoveAccount(a.Key);
        if (Settings.S.SyncOwner == a.Key) { Settings.S.SyncOwner = Settings.Current?.Key ?? ""; Settings.Save(); }
        Log.Info("Odhlásený " + a.Email);
        _folders = null; _quota = default; _notifs = default;
        Changed();
        if (!Settings.LoggedIn) ShowLogin(); else _ = Poll();
    }

    // ---------- výrez obrazovky ----------
    private bool _snipping;

    private async void StartSnip()
    {
        if (_snipping) return;
        _snipping = true;
        try
        {
            _panel.Hide();
            var canvasWasOpen = _canvas is { IsDisposed: false, Visible: true };
            if (canvasWasOpen) _canvas.Hide();
            await Task.Delay(250); // okná sa musia stihnúť skryť, inak by boli na snímke
            Snip.Start(png =>
            {
                if (png != null) OnShot(png, "Výrez " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss"), forceOpen: true);
                else if (canvasWasOpen && _canvas is { IsDisposed: false }) _canvas.ShowFront(); // zrušený výrez – plátno späť
            });
        }
        catch (Exception ex) { Log.Error("Výrez: " + ex.Message); }
        finally { _snipping = false; }
    }

    // ---------- screenshoty ----------
    private void OnShot(byte[] png, string name, bool forceOpen = false)
    {
        var c = Canvas();
        if (Settings.S.ShotsOpen || forceOpen) { _panel.Hide(); c.ShowFront(); } // najprv zobraziť, potom vložiť – stránka hneď prekreslí
        c.AddImage(png, name);
        if (Settings.S.ShotsAutoUpload && Api.ForCurrent() is { } api)
        {
            var folder = Settings.S.ShotsUploadFolder;
            var where = _folders?.FirstOrDefault(f => f.Id == folder)?.Path ?? "Môj disk";
            Task.Run(async () =>
            {
                try
                {
                    await api.UploadBytes(png, name + ".png", folder);
                    Activity.Add(new Activity.Item { Name = name + ".png", Folder = where, FolderId = folder, Kind = "shot", Size = png.Length });
                }
                catch (Exception ex) { Log.Error("Screenshot sa nepodarilo nahrať: " + ex.Message); }
            });
        }
        if (Settings.S.ShotsOpen || forceOpen) c.ShowFront(newest: true);
        else Balloon("Screenshot zachytený", "Klikni sem a uprav ho na plátne.", ToolTipIcon.Info, () => c.ShowFront(newest: true));
    }

    // ---------- upozornenia a úložisko ----------
    private async Task Poll()
    {
        var api = Api.ForCurrent();
        if (api == null) return;
        try
        {
            var me = await api.Me();
            if (me.TryGetProperty("quota", out var q)) _quota = q.Clone();
            var j = await api.NotificationList();
            var items = j.GetProperty("items").Clone();
            _notifs = items;
            int max = 0;
            var fresh = new List<JsonElement>();
            foreach (var it in items.EnumerateArray())
            {
                var id = (int)it.Long("id");
                max = Math.Max(max, id);
                if (Settings.S.LastNotifId > 0 && id > Settings.S.LastNotifId && !it.Bool("read")) fresh.Add(it);
            }
            if (Settings.S.Notify && fresh.Count == 1)
            {
                var it = fresh[0]; var link = it.Str("link");
                Balloon(it.Str("title", "Cloud"), it.Str("body"), ToolTipIcon.Info, () => OpenWeb(link));
            }
            else if (Settings.S.Notify && fresh.Count > 1)
                Balloon("Cloud", $"Máš {fresh.Count} nové upozornenia.", ToolTipIcon.Info, () => { _panel.ShowAtTray(); _panel.Post(new { type = "tab", tab = "notif" }); });
            if (max > 0 && max != Settings.S.LastNotifId) { Settings.S.LastNotifId = max; Settings.Save(); }
            if (_folders == null) await Folders();
            Changed();
        }
        catch (ApiException ex) when (ex.Code == 401)
        {
            Balloon("Cloud", "Prihlásenie vypršalo – klikni sem a prihlás sa znova.", ToolTipIcon.Warning, ShowLogin);
        }
        catch { }
    }

    // ---------- aktualizácie ----------
    private async Task AutoUpdate()
    {
        if (!Settings.S.AutoUpdate || AppInfo.Now - Settings.S.LastUpdateCheck < 12 * 3600_000L) return;
        await CheckUpdate(false);
    }

    private async Task CheckUpdate(bool manual)
    {
        try
        {
            var r = await Updater.Latest();
            _update = r;
            Settings.S.LastUpdateCheck = AppInfo.Now; Settings.Save();
            Changed();
            if (!Updater.IsNewer(r)) { if (manual) Toast("Máš najnovšiu verziu (" + AppInfo.Version + ")."); return; }
            if (!manual && Settings.S.SkippedVersion == r.Name) return;
            Balloon("Nová verzia Cloudu " + r.Name, "Klikni sem a nainštaluj ju.", ToolTipIcon.Info, async () => await AskInstall(r));
            if (manual) await AskInstall(r);
        }
        catch (Exception ex) { if (manual) Toast("Aktualizácie sa nedajú skontrolovať: " + ex.Message); }
    }

    private void Toast(string msg)
    {
        foreach (var f in new UiForm[] { _panel, _prefs }) if (f is { IsDisposed: false, Visible: true }) f.Post(new { type = "toast", msg });
    }

    private async Task AskInstall(Updater.Release r)
    {
        var notes = string.IsNullOrWhiteSpace(r.Notes) ? "" : "\n\n" + (r.Notes.Length > 900 ? r.Notes[..900] + "…" : r.Notes);
        var a = MessageBox.Show($"Je dostupná verzia {r.Name} (máš {AppInfo.Version}).{notes}\n\nNainštalovať teraz? Cloud sa reštartuje.", "Aktualizácia Cloudu", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
        if (a == DialogResult.No) { Settings.S.SkippedVersion = r.Name; Settings.Save(); return; }
        if (a != DialogResult.Yes) return;
        try
        {
            _icon.Text = "Cloud – sťahujem aktualizáciu…";
            await Updater.Install(r);
            Quit();
        }
        catch (Exception ex) { MessageBox.Show("Aktualizácia zlyhala: " + ex.Message, "Cloud"); }
    }

    private void Quit()
    {
        _poll.Stop(); _tick.Stop();
        _sync.Stop();
        _shots.Dispose();
        _hotkey.Dispose();
        foreach (var f in new Form[] { _panel, _prefs, _login, _canvas })
        {
            if (f == null || f.IsDisposed) continue;
            if (f is UiForm u) u.AllowClose = true;
            if (f is CanvasForm c) c.AllowClose = true;
            f.Close();
        }
        _icon.Visible = false;
        _icon.Dispose();
        ExitThread();
    }
}

/// <summary>Ikona v lište s odznakom stavu.</summary>
internal static class TrayIcons
{
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);

    public static Icon Badge(string state)
    {
        int sz = SystemInformation.SmallIconSize.Width > 16 ? 32 : 16;
        using var bmp = new Bitmap(sz, sz);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var baseIco = new Icon(AppInfo.Icon, sz, sz)) g.DrawIcon(baseIco, new Rectangle(0, 0, sz, sz));
            if (state == "off")
            {
                using var veil = new SolidBrush(Color.FromArgb(150, 255, 255, 255));
                g.FillRectangle(veil, 0, 0, sz, sz);
            }
            else
            {
                float d = sz * 0.56f, x = sz - d, y = sz - d;
                var col = state == "err" ? Color.FromArgb(217, 48, 37) : state == "pause" ? Color.FromArgb(95, 99, 104) : Color.FromArgb(26, 115, 232);
                using (var w = new SolidBrush(Color.White)) g.FillEllipse(w, x - 1, y - 1, d + 2, d + 2);
                using (var b = new SolidBrush(col)) g.FillEllipse(b, x, y, d, d);
                using var pen = new Pen(Color.White, Math.Max(1.5f, sz / 14f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
                float cx = x + d / 2, cy = y + d / 2, r = d * 0.26f;
                if (state == "up") { g.DrawLine(pen, cx, cy + r, cx, cy - r); g.DrawLine(pen, cx - r * 0.8f, cy - r * 0.2f, cx, cy - r); g.DrawLine(pen, cx + r * 0.8f, cy - r * 0.2f, cx, cy - r); }
                else if (state == "pause") { g.DrawLine(pen, cx - r * 0.45f, cy - r, cx - r * 0.45f, cy + r); g.DrawLine(pen, cx + r * 0.45f, cy - r, cx + r * 0.45f, cy + r); }
                else { g.DrawLine(pen, cx, cy - r, cx, cy + r * 0.25f); g.DrawLine(pen, cx, cy + r * 0.85f, cx, cy + r * 0.9f); }
            }
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    public static void Destroy(Icon i)
    {
        if (i == null) return;
        try { DestroyIcon(i.Handle); i.Dispose(); } catch { }
    }
}
