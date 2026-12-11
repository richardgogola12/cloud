namespace CloudWin;

/// <summary>Ručné nahratie súborov a zložiek (menu v systémovej lište, „Odoslať do → Cloud“, pretiahnutie na ikonu).</summary>
public class UploadForm : Form
{
    private readonly List<(string path, string rel)> _items = new();
    private readonly ComboBox _folder = new() { Width = 360, DropDownStyle = ComboBoxStyle.DropDownList, Font = Ui.Base };
    private readonly ListBox _files = new() { Width = 440, Height = 150, Font = Ui.Base, HorizontalScrollbar = true };
    private readonly ProgressBar _bar = new() { Width = 440, Height = 16 };
    private readonly Label _state = Ui.Label("");
    private readonly Button _start, _cancel;
    private CancellationTokenSource _cts;
    private bool _running;

    public UploadForm(IEnumerable<string> paths)
    {
        Ui.Dialog(this, "Cloud – nahrať súbory", 480, 420);
        AllowDrop = true;
        var col = Ui.Column();
        col.Controls.Add(Ui.Label("Súbory na nahratie (môžeš sem pretiahnuť ďalšie)"));
        col.Controls.Add(_files);
        col.Controls.Add(Ui.Label("Nahrať do zložky v Cloude"));
        col.Controls.Add(Ui.Row(_folder, Ui.Button("Pridať…", (_, _) => Pick())));
        col.Controls.Add(_bar);
        _state.MaximumSize = new Size(440, 0);
        col.Controls.Add(_state);
        _start = Ui.Button("Nahrať", async (_, _) => await Run(), true);
        _cancel = Ui.Button("Zavrieť", (_, _) => { if (_running) _cts?.Cancel(); else Close(); });
        col.Controls.Add(Ui.Row(_start, _cancel));
        Controls.Add(col);
        DragEnter += (_, e) => e.Effect = e.Data!.GetDataPresent(DataFormats.FileDrop) && !_running ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) => { if (e.Data!.GetData(DataFormats.FileDrop) is string[] f) AddPaths(f); };
        AddPaths(paths);
        Load += async (_, _) => await LoadFolders();
        FormClosing += (_, e) => { if (_running) { e.Cancel = MessageBox.Show(this, "Zrušiť nahrávanie?", "Cloud", MessageBoxButtons.YesNo) != DialogResult.Yes; if (!e.Cancel) _cts?.Cancel(); } };
    }

    public void AddPaths(IEnumerable<string> paths)
    {
        foreach (var p in paths ?? Array.Empty<string>())
        {
            if (File.Exists(p)) Add(p, "");
            else if (Directory.Exists(p))
            {
                var root = Path.GetDirectoryName(p.TrimEnd('\\')) ?? p;
                foreach (var f in Directory.EnumerateFiles(p, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }))
                    Add(f, Path.GetRelativePath(root, f).Replace('\\', '/'));
            }
        }
        _state.Text = $"{_items.Count} súborov · {FmtSize(_items.Sum(i => new FileInfo(i.path).Length))}";
    }

    private void Add(string path, string rel)
    {
        if (_items.Any(i => string.Equals(i.path, path, StringComparison.OrdinalIgnoreCase))) return;
        _items.Add((path, rel));
        _files.Items.Add(rel != "" ? rel : Path.GetFileName(path));
    }

    private void Pick()
    {
        using var d = new OpenFileDialog { Multiselect = true, Title = "Vyber súbory" };
        if (d.ShowDialog(this) == DialogResult.OK) AddPaths(d.FileNames);
    }

    private async Task LoadFolders()
    {
        var api = Api.ForCurrent();
        if (api == null) { _state.Text = "Najprv sa prihlás."; _start.Enabled = false; return; }
        try
        {
            var list = await Task.Run(() => api.Folders());
            _folder.Items.Clear();
            foreach (var f in list) _folder.Items.Add(f);
            _folder.SelectedItem = list.FirstOrDefault(f => f.Id == Settings.S.UploadFolder) ?? list.FirstOrDefault();
        }
        catch (Exception ex) { _state.Text = "Zložky sa nedajú načítať: " + ex.Message; }
    }

    private async Task Run()
    {
        var api = Api.ForCurrent();
        if (api == null || _folder.SelectedItem is not RemoteFolder rf || _items.Count == 0) return;
        Settings.S.UploadFolder = rf.Id; Settings.Save();
        _running = true; _start.Enabled = false; _cancel.Text = "Zrušiť"; AllowDrop = false;
        _cts = new CancellationTokenSource();
        long total = Math.Max(1, _items.Sum(i => new FileInfo(i.path).Length)), doneBytes = 0;
        int ok = 0, fail = 0;
        try
        {
            for (int i = 0; i < _items.Count; i++)
            {
                var (path, rel) = _items[i];
                var size = new FileInfo(path).Length;
                _state.Text = $"Nahrávam {i + 1}/{_items.Count}: {Path.GetFileName(path)}";
                _files.SelectedIndex = i;
                try
                {
                    long baseBytes = doneBytes;
                    await Task.Run(() => api.UploadFile(path, rf.Id, rel, null, null,
                        (o, _) => BeginInvoke(() => _bar.Value = (int)Math.Min(1000, (baseBytes + o) * 1000 / total)), _cts.Token));
                    ok++;
                    Log.Info($"Nahraté: {Path.GetFileName(path)} → {rf.Path}");
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { fail++; Log.Error($"{Path.GetFileName(path)}: {ex.Message}"); }
                doneBytes += size;
            }
            _bar.Maximum = 1000; _bar.Value = 1000;
            _state.Text = fail == 0 ? $"Hotovo – nahraných {ok} súborov do {rf.Path}." : $"Nahraných {ok}, nepodarilo sa {fail} (podrobnosti v denníku).";
        }
        catch (OperationCanceledException) { _state.Text = "Nahrávanie zrušené."; }
        finally { _running = false; _start.Enabled = true; _cancel.Text = "Zavrieť"; AllowDrop = true; }
    }

    private static string FmtSize(long b) => b < 1024 * 1024 ? $"{b / 1024.0:0.#} kB" : b < 1024L * 1024 * 1024 ? $"{b / 1048576.0:0.#} MB" : $"{b / 1073741824.0:0.##} GB";

    protected override void OnLoad(EventArgs e) { _bar.Maximum = 1000; base.OnLoad(e); }
}
