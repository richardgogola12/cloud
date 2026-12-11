namespace CloudWin;

/// <summary>Zoznam synchronizovaných zložiek (počítač → Cloud) a ich nastavenia.</summary>
public class SyncForm : Form
{
    private readonly SyncEngine _engine;
    private readonly ListView _list = new() { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Dock = DockStyle.Fill, Font = Ui.Base };
    private readonly CheckBox _enabled, _unmetered;
    private readonly NumericUpDown _interval = new() { Minimum = 1, Maximum = 1440, Width = 70, Font = Ui.Base };
    private readonly Label _status = Ui.Label("");
    private readonly Button _edit, _remove, _toggle, _requeue;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };

    public SyncForm(SyncEngine engine)
    {
        _engine = engine;
        Text = "Cloud – synchronizácia zložiek";
        Icon = AppInfo.Icon;
        Font = Ui.Base;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(860, 520);
        MinimumSize = new Size(640, 400);
        AutoScaleMode = AutoScaleMode.Dpi;

        _list.Columns.Add("Zložka v počítači", 250);
        _list.Columns.Add("Zložka v Cloude", 190);
        _list.Columns.Add("Oneskorenie", 90);
        _list.Columns.Add("Po nahratí", 90);
        _list.Columns.Add("Stav", 210);
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.DoubleClick += (_, _) => Edit();

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(12, 10, 12, 4), WrapContents = true };
        _enabled = Ui.Check("Synchronizácia zapnutá", Settings.S.SyncEnabled);
        _enabled.CheckedChanged += (_, _) => { Settings.S.SyncEnabled = _enabled.Checked; Settings.Save(); _engine.Kick(); };
        _unmetered = Ui.Check("Iba na neobmedzenej sieti (nie mobilné dáta)", Settings.S.UnmeteredOnly);
        _unmetered.CheckedChanged += (_, _) => { Settings.S.UnmeteredOnly = _unmetered.Checked; Settings.Save(); _engine.Kick(); };
        _interval.Value = Math.Clamp(Settings.S.IntervalMin, 1, 1440);
        _interval.ValueChanged += (_, _) => { Settings.S.IntervalMin = (int)_interval.Value; Settings.Save(); };
        top.Controls.Add(_enabled);
        top.Controls.Add(new Label { Width = 16 });
        top.Controls.Add(_unmetered);
        top.Controls.Add(new Label { Width = 16 });
        top.Controls.Add(Ui.Row(Ui.Label("Kontrola každých"), _interval, Ui.Label("min (nové súbory sa zistia hneď)")));

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(12, 6, 12, 10), WrapContents = true };
        _edit = Ui.Button("Upraviť…", (_, _) => Edit());
        _remove = Ui.Button("Odstrániť", (_, _) => Remove());
        _toggle = Ui.Button("Pozastaviť", (_, _) => Toggle());
        _requeue = Ui.Button("Znova nahrať chybné", (_, _) => { if (Sel() is { } p) { _engine.Requeue(p.Id); Refresh2(); } });
        bottom.Controls.AddRange(new Control[]
        {
            Ui.Button("Pridať zložku…", (_, _) => Add(), true), _edit, _remove, _toggle, _requeue,
            Ui.Button("Synchronizovať teraz", (_, _) => _engine.Kick()),
            Ui.Button("Denník", (_, _) => new LogForm().Show(this)),
        });
        var st = new Panel { Dock = DockStyle.Bottom, Height = 28, Padding = new Padding(14, 0, 12, 0) };
        _status.Dock = DockStyle.Fill;
        st.Controls.Add(_status);

        Controls.Add(_list);
        Controls.Add(top);
        Controls.Add(st);
        Controls.Add(bottom);
        Refresh2();
        _timer.Tick += (_, _) => Refresh2(keepSel: true);
        _timer.Start();
        FormClosed += (_, _) => _timer.Dispose();
    }

    private SyncPair Sel() => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as SyncPair : null;

    private void UpdateButtons()
    {
        var p = Sel();
        _edit.Enabled = _remove.Enabled = _toggle.Enabled = p != null;
        _requeue.Enabled = p != null && SyncEngine.Stats(p.Id).Errors > 0;
        _toggle.Text = p is { Enabled: false } ? "Zapnúť" : "Pozastaviť";
    }

    private void Refresh2(bool keepSel = false)
    {
        var sel = Sel()?.Id;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var p in Settings.S.Pairs)
        {
            var s = SyncEngine.Stats(p.Id);
            var state = !p.Enabled ? "Pozastavené" : p.LastError ?? (s.Pending > 0 ? $"Čaká: {s.Pending} · hotovo: {s.Done}" : $"Hotovo: {s.Done}");
            var it = new ListViewItem(new[] { p.Local, p.RemotePath, p.UploadDelay + " s", p.DeleteAfter ? "do Koša" : "ponechať", state }) { Tag = p };
            if (!p.Enabled) it.ForeColor = SystemColors.GrayText;
            else if (p.LastError != null) it.ForeColor = Color.FromArgb(180, 35, 24);
            _list.Items.Add(it);
            if (p.Id == sel) it.Selected = true;
        }
        _list.EndUpdate();
        var acc = SyncEngine.SyncAccount();
        _status.Text = string.Join(" · ", new[] { acc != null ? "Účet: " + acc.Email : null, _engine.Status }.Where(x => !string.IsNullOrEmpty(x)));
        UpdateButtons();
    }

    private void Add()
    {
        using var d = new PairDialog(null);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        Settings.S.Pairs.Add(d.Pair);
        if (string.IsNullOrEmpty(Settings.S.SyncOwner) && Settings.Current != null) Settings.S.SyncOwner = Settings.Current.Key;
        Settings.Save();
        _engine.RefreshWatchers();
        _engine.Kick();
        Refresh2();
    }

    private void Edit()
    {
        var p = Sel(); if (p == null) return;
        using var d = new PairDialog(p);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        Settings.Save();
        _engine.RefreshWatchers();
        _engine.Kick();
        Refresh2();
    }

    private void Remove()
    {
        var p = Sel(); if (p == null) return;
        if (MessageBox.Show(this, $"Prestať synchronizovať zložku {p.Local}?\nSúbory v počítači ani v Cloude sa nezmažú.", "Cloud", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Settings.S.Pairs.Remove(p);
        Settings.Save();
        SyncEngine.DeleteState(p.Id);
        _engine.RefreshWatchers();
        Refresh2();
    }

    private void Toggle()
    {
        var p = Sel(); if (p == null) return;
        p.Enabled = !p.Enabled;
        Settings.Save();
        _engine.RefreshWatchers();
        _engine.Kick();
        Refresh2();
    }
}

/// <summary>Pridanie / úprava páru zložiek vrátane oneskorenia nahratia (1–250 s, predvolene 10 s).</summary>
public class PairDialog : Form
{
    private readonly TextBox _local = new() { Width = 330, Font = Ui.Base };
    private readonly ComboBox _remote = new() { Width = 330, DropDownStyle = ComboBoxStyle.DropDownList, Font = Ui.Base };
    private readonly CheckBox _existing, _sub, _delete;
    private readonly TrackBar _delay = new() { Minimum = 1, Maximum = 250, TickFrequency = 10, Width = 420, SmallChange = 1, LargeChange = 10 };
    private readonly Label _delayLabel = Ui.Label("");
    private readonly Label _err = Ui.Label("", null, Color.FromArgb(180, 35, 24));
    public SyncPair Pair { get; private set; }
    private readonly bool _isNew;

    public PairDialog(SyncPair p)
    {
        _isNew = p == null;
        Pair = p ?? new SyncPair();
        Ui.Dialog(this, _isNew ? "Pridať zložku" : "Upraviť zložku", 470, 470);
        var col = Ui.Column();
        col.Controls.Add(Ui.Label("Zložka v počítači"));
        _local.Text = Pair.Local;
        col.Controls.Add(Ui.Row(_local, Ui.Button("Vybrať…", (_, _) => Browse())));
        col.Controls.Add(Ui.Label("Nahrávať do zložky v Cloude"));
        col.Controls.Add(Ui.Row(_remote, Ui.Button("Nová…", async (_, _) => await NewFolder())));
        _existing = Ui.Check("Nahrať aj súbory, ktoré už v zložke sú", Pair.IncludeExisting);
        _existing.Enabled = _isNew;
        _sub = Ui.Check("Vrátane podzložiek", Pair.Subfolders);
        _delete = Ui.Check("Po nahratí presunúť súbor do Koša (uvoľní miesto v počítači)", Pair.DeleteAfter);
        col.Controls.Add(_existing);
        col.Controls.Add(_sub);
        col.Controls.Add(_delete);
        col.Controls.Add(_delayLabel);
        _delay.Value = Math.Clamp(Pair.UploadDelay, 1, 250);
        _delay.ValueChanged += (_, _) => ShowDelay();
        col.Controls.Add(_delay);
        var hint = Ui.Label("Nový alebo zmenený súbor sa nahrá až po tomto čase. Ak ho medzitým zmažeš (napr. nepodarený screenshot), nenahrá sa vôbec.", Ui.Small, SystemColors.GrayText);
        hint.MaximumSize = new Size(420, 0);
        col.Controls.Add(hint);
        _err.MaximumSize = new Size(420, 0);
        col.Controls.Add(_err);
        var ok = Ui.Button("Uložiť", (_, _) => Save(), true);
        col.Controls.Add(Ui.Row(ok, Ui.Button("Zrušiť", (_, _) => Close())));
        AcceptButton = ok;
        Controls.Add(col);
        ShowDelay();
        Load += async (_, _) => await LoadFolders(Pair.RemoteId);
    }

    private void ShowDelay() => _delayLabel.Text = "Počkať pred nahratím: " + Ui.Delay(_delay.Value);

    private void Browse()
    {
        using var d = new FolderBrowserDialog { Description = "Zložka, ktorej nové súbory sa budú nahrávať do Cloudu", UseDescriptionForTitle = true, SelectedPath = _local.Text };
        if (d.ShowDialog(this) == DialogResult.OK) _local.Text = d.SelectedPath;
    }

    private async Task LoadFolders(int select)
    {
        var api = Api.ForCurrent();
        if (api == null) { _err.Text = "Najprv sa prihlás."; return; }
        try
        {
            var list = await Task.Run(() => api.Folders());
            _remote.Items.Clear();
            foreach (var f in list) _remote.Items.Add(f);
            _remote.SelectedItem = list.FirstOrDefault(f => f.Id == select) ?? list.FirstOrDefault();
        }
        catch (Exception ex) { _err.Text = "Zložky v Cloude sa nedajú načítať: " + ex.Message; }
    }

    private async Task NewFolder()
    {
        var api = Api.ForCurrent();
        if (api == null) return;
        var parent = (_remote.SelectedItem as RemoteFolder)?.Id ?? 0;
        var name = Prompt.Show(this, "Nová zložka", "Názov novej zložky v " + ((_remote.SelectedItem as RemoteFolder)?.Path ?? "Môj disk") + ":",
            string.IsNullOrEmpty(_local.Text) ? "" : Path.GetFileName(_local.Text.TrimEnd('\\')));
        if (string.IsNullOrWhiteSpace(name)) return;
        try { var id = await api.Mkdir(parent, name.Trim()); await LoadFolders(id); }
        catch (Exception ex) { _err.Text = ex.Message; }
    }

    private void Save()
    {
        var local = _local.Text.Trim();
        if (!Directory.Exists(local)) { _err.Text = "Vyber existujúcu zložku v počítači."; return; }
        if (_remote.SelectedItem is not RemoteFolder rf) { _err.Text = "Vyber zložku v Cloude."; return; }
        if (Settings.S.Pairs.Any(x => x != Pair && string.Equals(x.Local.TrimEnd('\\'), local.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
        { _err.Text = "Táto zložka sa už synchronizuje."; return; }
        if (!_isNew && !string.Equals(Pair.Local, local, StringComparison.OrdinalIgnoreCase)) { SyncEngine.DeleteState(Pair.Id); Pair.Initialized = false; }
        Pair.Local = local;
        Pair.RemoteId = rf.Id;
        Pair.RemotePath = rf.Path;
        Pair.IncludeExisting = _existing.Checked;
        Pair.Subfolders = _sub.Checked;
        Pair.DeleteAfter = _delete.Checked;
        Pair.UploadDelay = _delay.Value;
        Pair.LastError = null;
        DialogResult = DialogResult.OK;
        Close();
    }
}

internal static class Prompt
{
    public static string Show(IWin32Window owner, string title, string text, string value = "")
    {
        using var f = new Form();
        Ui.Dialog(f, title, 380, 150);
        var col = Ui.Column();
        var tb = new TextBox { Width = 330, Text = value, Font = Ui.Base };
        var lbl = Ui.Label(text); lbl.MaximumSize = new Size(330, 0);
        col.Controls.Add(lbl);
        col.Controls.Add(tb);
        var ok = Ui.Button("OK", (_, _) => { f.DialogResult = DialogResult.OK; f.Close(); }, true);
        col.Controls.Add(Ui.Row(ok, Ui.Button("Zrušiť", (_, _) => f.Close())));
        f.Controls.Add(col);
        f.AcceptButton = ok;
        return f.ShowDialog(owner) == DialogResult.OK ? tb.Text : null;
    }
}

/// <summary>Denník synchronizácie a nahrávania.</summary>
public class LogForm : Form
{
    private readonly ListView _list = new() { View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true, Font = Ui.Base };

    public LogForm()
    {
        Text = "Cloud – denník";
        Icon = AppInfo.Icon;
        ClientSize = new Size(760, 440);
        StartPosition = FormStartPosition.CenterParent;
        _list.Columns.Add("Čas", 130);
        _list.Columns.Add("Udalosť", 600);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(10, 6, 10, 8) };
        bar.Controls.Add(Ui.Button("Vymazať", (_, _) => { Log.Clear(); _list.Items.Clear(); }));
        bar.Controls.Add(Ui.Button("Otvoriť súbor denníka", (_, _) => MainForm.OpenExternal(Path.Combine(AppInfo.DataDir, "cloud.log"))));
        Controls.Add(_list);
        Controls.Add(bar);
        foreach (var e in Log.All().AsEnumerable().Reverse()) Add(e, false);
        Action<Log.Entry> h = e => { if (IsHandleCreated) BeginInvoke(() => Add(e, true)); };
        Log.Added += h;
        FormClosed += (_, _) => Log.Added -= h;
    }

    private void Add(Log.Entry e, bool top)
    {
        var it = new ListViewItem(new[] { e.Ts.ToString("d.M. HH:mm:ss"), e.Msg });
        if (!e.Ok) it.ForeColor = Color.FromArgb(180, 35, 24);
        if (top) _list.Items.Insert(0, it); else _list.Items.Add(it);
    }
}
