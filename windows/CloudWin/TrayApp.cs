using System.Text.Json;

namespace CloudWin;

/// <summary>Beh aplikácie v systémovej lište: okná, synchronizácia, upozornenia, screenshoty, aktualizácie.</summary>
public class TrayApp : ApplicationContext
{
    private readonly Form _ui = new() { ShowInTaskbar = false, WindowState = FormWindowState.Minimized, FormBorderStyle = FormBorderStyle.None, Size = new Size(1, 1), Opacity = 0 };
    private readonly NotifyIcon _icon = new() { Icon = AppInfo.Icon, Text = "Cloud", Visible = true };
    private readonly SyncEngine _sync = new();
    private readonly ScreenshotWatcher _shots;
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 60_000 };
    private MainForm _main;
    private CanvasForm _canvas;
    private SyncForm _syncForm;
    private SettingsForm _settingsForm;
    private Action _balloonClick;
    private bool _loginOpen;

    public TrayApp(string[] args)
    {
        _ = _ui.Handle; // handle pre Invoke z iných vlákien
        _shots = new ScreenshotWatcher();
        _shots.Captured += (png, name) => _ui.BeginInvoke(() => OnShot(png, name));
        _shots.Apply();

        _icon.DoubleClick += (_, _) => ShowMain();
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowMain(); };
        _icon.BalloonTipClicked += (_, _) => { var a = _balloonClick; _balloonClick = null; a?.Invoke(); };
        _icon.ContextMenuStrip = new ContextMenuStrip();
        _icon.ContextMenuStrip.Opening += (_, _) => BuildMenu();
        BuildMenu();

        _sync.StatusChanged += () => _ui.BeginInvoke(UpdateTooltip);
        _sync.AuthFailed += msg => _ui.BeginInvoke(() => Balloon("Cloud – synchronizácia", msg + " Klikni sem.", ToolTipIcon.Warning, () => Login()));
        _sync.Start();

        _poll.Tick += async (_, _) => await Poll();
        _poll.Start();
        SingleInstance.Listen(a => _ui.BeginInvoke(() => HandleArgs(a, false)));
        Installer.Integrate();

        _ui.BeginInvoke(async () =>
        {
            if (!Settings.LoggedIn) { if (!Login()) { ExitThread(); return; } }
            HandleArgs(args, true);
            await Poll();
            await AutoUpdate();
        });
    }

    /// <summary>Argumenty príkazového riadku: --upload súbory, --canvas, --minimized, --show.</summary>
    private void HandleArgs(string[] args, bool startup)
    {
        args ??= Array.Empty<string>();
        var files = args.Where(a => !a.StartsWith("--")).ToList();
        if (args.Contains("--upload") || files.Count > 0) { Upload(files); return; }
        if (args.Contains("--canvas")) { ShowCanvas(); return; }
        if (args.Contains("--updated")) Balloon("Cloud", "Aplikácia bola aktualizovaná na verziu " + AppInfo.Version + ".", ToolTipIcon.Info, null);
        if (startup && args.Contains("--minimized")) return;
        ShowMain();
    }

    private void BuildMenu()
    {
        var m = _icon.ContextMenuStrip;
        m.Items.Clear();
        var open = new ToolStripMenuItem("Otvoriť Cloud", null, (_, _) => ShowMain()) { Font = new Font(m.Font, FontStyle.Bold) };
        m.Items.Add(open);
        m.Items.Add("Plátno (screenshoty)", null, (_, _) => ShowCanvas());
        m.Items.Add("Nahrať súbory…", null, (_, _) => Upload(null));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Synchronizácia zložiek…", null, (_, _) => ShowSync());
        m.Items.Add("Synchronizovať teraz", null, (_, _) => _sync.Kick());
        if (!string.IsNullOrEmpty(_sync.Status)) m.Items.Add(new ToolStripMenuItem(_sync.Status) { Enabled = false });
        m.Items.Add(new ToolStripSeparator());
        var acc = new ToolStripMenuItem("Účty");
        foreach (var a in Settings.S.Accounts)
        {
            var it = new ToolStripMenuItem(a.ToString(), null, (_, _) => Switch(a)) { Checked = a.Key == Settings.S.Current };
            acc.DropDownItems.Add(it);
        }
        if (Settings.S.Accounts.Count > 0) acc.DropDownItems.Add(new ToolStripSeparator());
        acc.DropDownItems.Add("Pridať účet…", null, (_, _) => Login());
        if (Settings.Current != null) acc.DropDownItems.Add("Odhlásiť " + Settings.Current.Email, null, async (_, _) => await Logout());
        m.Items.Add(acc);
        m.Items.Add("Nastavenia…", null, (_, _) => ShowSettings());
        m.Items.Add("Denník", null, (_, _) => new LogForm().Show());
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Ukončiť", null, (_, _) => Quit());
    }

    private void UpdateTooltip()
    {
        var t = "Cloud" + (string.IsNullOrEmpty(_sync.Status) ? "" : " – " + _sync.Status);
        _icon.Text = t.Length > 63 ? t[..63] : t;
    }

    public void Balloon(string title, string text, ToolTipIcon icon, Action click)
    {
        _balloonClick = click;
        _icon.ShowBalloonTip(6000, title, string.IsNullOrEmpty(text) ? " " : text, icon);
    }

    // ---------- okná ----------
    private void ShowMain()
    {
        if (!Settings.LoggedIn) { Login(); return; }
        if (_main == null || _main.IsDisposed)
        {
            _main = new MainForm();
            _main.LoginRequired += logout => _ui.BeginInvoke(async () =>
            {
                if (logout) await Logout(); else Login(Settings.Current?.Server, Settings.Current?.Email);
            });
            _main.AppLink += link => _ui.BeginInvoke(async () =>
            {
                switch (link)
                {
                    case "sync": ShowSync(); break;
                    case "canvas": ShowCanvas(); break;
                    case "settings": ShowSettings(); break;
                    case "update": await CheckUpdate(true); break;
                    case "upload-folder": Upload(null); break;
                    case "account-add": Login(); break;
                    case "logout": await Logout(); break;
                }
            });
        }
        Native.BringToFront(_main);
    }

    private CanvasForm Canvas()
    {
        if (_canvas == null || _canvas.IsDisposed) { _canvas = new CanvasForm(_shots); }
        return _canvas;
    }

    private void ShowCanvas() => Canvas().ShowFront();

    private void ShowSync()
    {
        if (_syncForm == null || _syncForm.IsDisposed) _syncForm = new SyncForm(_sync);
        Native.BringToFront(_syncForm);
    }

    private void ShowSettings()
    {
        if (_settingsForm == null || _settingsForm.IsDisposed)
        {
            _settingsForm = new SettingsForm();
            _settingsForm.Changed += () => _shots.Apply();
            _settingsForm.CheckUpdate += async () => await CheckUpdate(true);
        }
        Native.BringToFront(_settingsForm);
    }

    private void Upload(List<string> files)
    {
        if (!Settings.LoggedIn) { Login(); return; }
        var f = new UploadForm(files ?? new List<string>());
        f.Show();
        Native.BringToFront(f);
    }

    // ---------- účty ----------
    private bool Login(string server = null, string email = null)
    {
        if (_loginOpen) return false;
        _loginOpen = true;
        try
        {
            using var f = new LoginForm(server, email);
            if (f.ShowDialog() != DialogResult.OK) return false;
            Settings.AddAccount(f.Result);
            _main?.OpenAccount(force: true);
            _ = _canvas?.SendFolders();
            _sync.Kick();
            BuildMenu();
            if (_main == null || !_main.Visible) ShowMain();
            return true;
        }
        finally { _loginOpen = false; }
    }

    private void Switch(Account a)
    {
        Settings.S.Current = a.Key;
        Settings.S.LastNotifId = 0;
        Settings.Save();
        _main?.OpenAccount(force: true);
        _ = _canvas?.SendFolders();
        BuildMenu();
        ShowMain();
    }

    private async Task Logout()
    {
        var a = Settings.Current;
        if (a == null) return;
        await new Api(a.Server, a.Token).Logout();
        Settings.RemoveAccount(a.Key);
        Log.Info("Odhlásený " + a.Email);
        BuildMenu();
        if (Settings.LoggedIn) { _main?.OpenAccount(force: true); return; }
        _main?.Hide();
        if (!Login()) Balloon("Cloud", "Nie si prihlásený. Klikni sem a prihlás sa.", ToolTipIcon.Info, () => Login());
    }

    // ---------- screenshoty ----------
    private void OnShot(byte[] png, string name)
    {
        var c = Canvas();
        c.AddImage(png, name);
        if (Settings.S.ShotsAutoUpload && Api.ForCurrent() is { } api)
        {
            var folder = Settings.S.ShotsUploadFolder;
            Task.Run(async () =>
            {
                try { await api.UploadBytes(png, name + ".png", folder); Log.Info("Screenshot nahraný: " + name); }
                catch (Exception ex) { Log.Error("Screenshot sa nepodarilo nahrať: " + ex.Message); }
            });
        }
        if (Settings.S.ShotsOpen) c.ShowFront();
        else Balloon("Screenshot zachytený", "Klikni sem a uprav ho na plátne.", ToolTipIcon.Info, () => c.ShowFront());
    }

    // ---------- upozornenia ----------
    private async Task Poll()
    {
        var api = Api.ForCurrent();
        if (api == null || !Settings.S.Notify) return;
        try
        {
            var j = await api.Notifications(Settings.S.LastNotifId);
            var last = (int)j.Long("last");
            if (Settings.S.LastNotifId > 0 && j.TryGetProperty("items", out var items))
            {
                var list = items.EnumerateArray().ToList();
                if (list.Count == 1)
                {
                    var it = list[0];
                    var link = it.Str("link");
                    Balloon(it.Str("title", "Cloud"), it.Str("body"), ToolTipIcon.Info, () => { ShowMain(); _main.OpenLink(link); });
                }
                else if (list.Count > 1)
                    Balloon("Cloud", $"Máš {list.Count} nové upozornenia.", ToolTipIcon.Info, () => { ShowMain(); _main.OpenLink("index.php#notifications"); });
            }
            if (last != Settings.S.LastNotifId) { Settings.S.LastNotifId = last; Settings.Save(); }
        }
        catch (ApiException ex) when (ex.Code == 401)
        {
            Balloon("Cloud", "Prihlásenie vypršalo – klikni sem a prihlás sa znova.", ToolTipIcon.Warning, () => Login(Settings.Current?.Server, Settings.Current?.Email));
            _poll.Stop(); _poll.Start();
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
            Settings.S.LastUpdateCheck = AppInfo.Now; Settings.Save();
            if (!Updater.IsNewer(r)) { if (manual) MessageBox.Show($"Máš najnovšiu verziu ({AppInfo.Version}).", "Cloud"); return; }
            if (!manual && Settings.S.SkippedVersion == r.Name) return;
            Balloon("Nová verzia Cloudu " + r.Name, "Klikni sem a nainštaluj ju.", ToolTipIcon.Info, async () => await AskInstall(r));
            if (manual) await AskInstall(r);
        }
        catch (Exception ex) { if (manual) MessageBox.Show("Aktualizácie sa nedajú skontrolovať: " + ex.Message, "Cloud"); }
    }

    private async Task AskInstall(Updater.Release r)
    {
        var notes = string.IsNullOrWhiteSpace(r.Notes) ? "" : "\n\n" + (r.Notes.Length > 900 ? r.Notes[..900] + "…" : r.Notes);
        var a = MessageBox.Show($"Je dostupná verzia {r.Name} (máš {AppInfo.Version}).{notes}\n\nNainštalovať teraz? Aplikácia sa reštartuje.", "Aktualizácia Cloudu", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
        if (a == DialogResult.No) { Settings.S.SkippedVersion = r.Name; Settings.Save(); return; }
        if (a != DialogResult.Yes) return;
        try
        {
            _icon.Text = "Cloud – sťahujem aktualizáciu…";
            await Updater.Install(r);
            Quit();
        }
        catch (Exception ex) { MessageBox.Show("Aktualizácia zlyhala: " + ex.Message, "Cloud"); UpdateTooltip(); }
    }

    private void Quit()
    {
        _poll.Stop();
        _sync.Stop();
        _shots.Dispose();
        if (_main != null) { _main.AllowClose = true; _main.Close(); }
        if (_canvas != null) { _canvas.AllowClose = true; _canvas.Close(); }
        _icon.Visible = false;
        _icon.Dispose();
        ExitThread();
    }
}
