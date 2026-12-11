namespace CloudWin;

/// <summary>Nastavenia aplikácie: spúšťanie, upozornenia, zámok, screenshoty, aktualizácie.</summary>
public class SettingsForm : Form
{
    private readonly CheckBox _auto, _sendTo, _notify, _lock, _tray, _shots, _shotsOpen, _shotsFolder, _shotsUpload, _update;
    private readonly ComboBox _mode = new() { Width = 360, DropDownStyle = ComboBoxStyle.DropDownList, Font = Ui.Base };
    private readonly ComboBox _upFolder = new() { Width = 300, DropDownStyle = ComboBoxStyle.DropDownList, Font = Ui.Base };
    public event Action Changed;
    public event Action CheckUpdate;

    public SettingsForm()
    {
        Ui.Dialog(this, "Cloud – nastavenia", 500, 600);
        var s = Settings.S;
        var col = Ui.Column();
        col.Controls.Add(Ui.Label("Aplikácia", Ui.Title));
        _auto = Ui.Check("Spúšťať Cloud po prihlásení do Windows", s.Autostart);
        _tray = Ui.Check("Zavretím okna aplikáciu len skryť do systémovej lišty", s.CloseToTray);
        _sendTo = Ui.Check("Pridať „Cloud“ do ponuky Odoslať do (pravé tlačidlo na súbore)", s.SendTo);
        _notify = Ui.Check("Zobrazovať upozornenia z Cloudu (zdieľanie, komentáre…)", s.Notify);
        _lock = Ui.Check($"Zamykať aplikáciu cez Windows Hello (po {s.LockMinutes} min v pozadí)", s.Lock);
        col.Controls.AddRange(new Control[] { _auto, _tray, _sendTo, _notify, _lock });

        col.Controls.Add(Ui.Label("Screenshoty", Ui.Title));
        _shots = Ui.Check("Zachytávať screenshoty a otvárať ich na plátne", s.ShotsEnabled);
        _mode.Items.AddRange(new object[] { "Iba screenshoty (PrtScn, Win+Shift+S, výstrižky)", "Každý obrázok skopírovaný do schránky" });
        _mode.SelectedIndex = Math.Clamp(s.ShotsMode, 0, 1);
        _shotsOpen = Ui.Check("Plátno otvoriť hneď (inak len upozornenie)", s.ShotsOpen);
        _shotsFolder = Ui.Check("Sledovať aj zložku Snímky obrazovky (Win+PrtScn)", s.ShotsFolder);
        _shotsUpload = Ui.Check("Každý screenshot hneď nahrať aj do Cloudu:", s.ShotsAutoUpload);
        col.Controls.AddRange(new Control[] { _shots, _mode, _shotsOpen, _shotsFolder, _shotsUpload, _upFolder });
        _shots.CheckedChanged += (_, _) => Sync();
        _shotsUpload.CheckedChanged += (_, _) => Sync();

        col.Controls.Add(Ui.Label("Aktualizácie", Ui.Title));
        _update = Ui.Check("Automaticky kontrolovať nové verzie", s.AutoUpdate);
        col.Controls.Add(_update);
        col.Controls.Add(Ui.Row(Ui.Label("Verzia " + AppInfo.Version), Ui.Button("Skontrolovať teraz", (_, _) => CheckUpdate?.Invoke())));
        col.Controls.Add(Ui.Row(
            Ui.Button("Uložiť", (_, _) => Save(), true),
            Ui.Button("Zrušiť", (_, _) => Close()),
            Ui.Button("Zložka s dátami", (_, _) => MainForm.OpenExternal(AppInfo.DataDir))));
        Controls.Add(col);
        Sync();
        Load += async (_, _) => await LoadFolders();
    }

    private void Sync()
    {
        _mode.Enabled = _shotsOpen.Enabled = _shotsFolder.Enabled = _shotsUpload.Enabled = _shots.Checked;
        _upFolder.Enabled = _shots.Checked && _shotsUpload.Checked;
    }

    private async Task LoadFolders()
    {
        var api = Api.ForCurrent();
        if (api == null) return;
        try
        {
            var list = await Task.Run(() => api.Folders());
            foreach (var f in list) _upFolder.Items.Add(f);
            _upFolder.SelectedItem = list.FirstOrDefault(f => f.Id == Settings.S.ShotsUploadFolder) ?? list.FirstOrDefault();
        }
        catch { }
    }

    private void Save()
    {
        var s = Settings.S;
        s.Autostart = _auto.Checked; s.CloseToTray = _tray.Checked; s.SendTo = _sendTo.Checked; s.Notify = _notify.Checked; s.Lock = _lock.Checked;
        s.ShotsEnabled = _shots.Checked; s.ShotsMode = _mode.SelectedIndex; s.ShotsOpen = _shotsOpen.Checked; s.ShotsFolder = _shotsFolder.Checked;
        s.ShotsAutoUpload = _shotsUpload.Checked;
        if (_upFolder.SelectedItem is RemoteFolder rf) s.ShotsUploadFolder = rf.Id;
        s.AutoUpdate = _update.Checked;
        Settings.Save();
        Installer.Integrate();
        Changed?.Invoke();
        Close();
    }
}
