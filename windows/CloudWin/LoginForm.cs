namespace CloudWin;

internal static class Ui
{
    public static readonly Font Base = new("Segoe UI", 9.75f);
    public static readonly Font Title = new("Segoe UI Semibold", 15f);
    public static readonly Font Small = new("Segoe UI", 8.75f);

    public static Label Label(string text, Font font = null, Color? color = null) =>
        new() { Text = text, AutoSize = true, Font = font ?? Base, ForeColor = color ?? SystemColors.ControlText, Margin = new Padding(0, 6, 0, 2) };

    public static Button Button(string text, EventHandler click = null, bool primary = false)
    {
        var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10, 3, 10, 3), Font = Base, Margin = new Padding(0, 4, 8, 4), UseVisualStyleBackColor = !primary };
        if (primary) { b.BackColor = Color.FromArgb(37, 99, 235); b.ForeColor = Color.White; b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0; }
        if (click != null) b.Click += click;
        return b;
    }

    public static CheckBox Check(string text, bool value) => new() { Text = text, Checked = value, AutoSize = true, Font = Base, Margin = new Padding(0, 4, 0, 4) };

    public static FlowLayoutPanel Row(params Control[] c)
    {
        var p = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0), FlowDirection = FlowDirection.LeftToRight };
        p.Controls.AddRange(c);
        return p;
    }

    public static FlowLayoutPanel Column()
    {
        return new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(18, 14, 18, 14) };
    }

    public static void Dialog(Form f, string title, int w, int h)
    {
        f.Text = title;
        f.Icon = AppInfo.Icon;
        f.Font = Base;
        f.StartPosition = FormStartPosition.CenterScreen;
        f.ClientSize = new Size(w, h);
        f.FormBorderStyle = FormBorderStyle.FixedDialog;
        f.MaximizeBox = false;
        f.MinimizeBox = false;
        f.AutoScaleMode = AutoScaleMode.Dpi;
    }

    public static string Delay(int s) => s == 1 ? "1 sekunda" : s is >= 2 and <= 4 ? $"{s} sekundy" : $"{s} sekúnd";
}

/// <summary>Prihlásenie: adresa servera, e-mail, heslo (a kód dvojstupňového overenia, ak ho server pýta).</summary>
public class LoginForm : Form
{
    private readonly ComboBox _server = new() { Width = 380, Font = Ui.Base };
    private readonly TextBox _email = new() { Width = 380, Font = Ui.Base };
    private readonly TextBox _pass = new() { Width = 380, Font = Ui.Base, UseSystemPasswordChar = true };
    private readonly TextBox _code = new() { Width = 180, Font = Ui.Base };
    private readonly Label _codeLabel = Ui.Label("Overovací kód (z aplikácie alebo záložný kód)");
    private readonly Label _err = Ui.Label("", null, Color.FromArgb(180, 35, 24));
    private readonly Button _ok;
    public Account Result { get; private set; }

    public LoginForm(string server = null, string email = null)
    {
        Ui.Dialog(this, "Cloud – prihlásenie", 430, 400);
        var col = Ui.Column();
        col.Controls.Add(Ui.Label("Prihlásenie do Cloudu", Ui.Title));
        col.Controls.Add(Ui.Label("Adresa servera"));
        _server.Items.AddRange(Settings.S.ServerHistory.Cast<object>().ToArray());
        _server.Text = server ?? Settings.S.ServerHistory.FirstOrDefault() ?? "";
        col.Controls.Add(_server);
        col.Controls.Add(Ui.Label("E-mail"));
        _email.Text = email ?? "";
        col.Controls.Add(_email);
        col.Controls.Add(Ui.Label("Heslo"));
        col.Controls.Add(_pass);
        col.Controls.Add(_codeLabel);
        col.Controls.Add(_code);
        _codeLabel.Visible = _code.Visible = false;
        _err.MaximumSize = new Size(380, 0);
        col.Controls.Add(_err);
        _ok = Ui.Button("Prihlásiť sa", async (_, _) => await DoLogin(), true);
        col.Controls.Add(Ui.Row(_ok, Ui.Button("Zrušiť", (_, _) => Close())));
        Controls.Add(col);
        AcceptButton = _ok;
        Shown += (_, _) => (string.IsNullOrEmpty(_server.Text) ? (Control)_server : string.IsNullOrEmpty(_email.Text) ? _email : _pass).Focus();
    }

    private async Task DoLogin()
    {
        _err.Text = "";
        var server = Api.Normalize(_server.Text);
        if (server == "" || _email.Text.Trim() == "" || _pass.Text == "") { _err.Text = "Vyplň adresu servera, e-mail aj heslo."; return; }
        if (!Uri.TryCreate(server, UriKind.Absolute, out _)) { _err.Text = "Neplatná adresa servera."; return; }
        _ok.Enabled = false;
        UseWaitCursor = true;
        try
        {
            var api = new Api(server);
            for (int attempt = 0; ; attempt++)
            {
                try { await api.Info(); break; }
                catch (ApiException ex) when (ex.Code == -1 && attempt == 0 && Trust.PendingFor(server) is { } p)
                {
                    if (!Trust.Ask(this, p)) throw;
                }
            }
            var j = await api.Login(_email.Text.Trim(), _pass.Text, _code.Visible ? _code.Text.Trim() : "");
            var user = j.GetProperty("user");
            Result = new Account { Server = server, Email = user.Str("email", _email.Text.Trim()), Name = user.Str("name") };
            Result.Token = j.Str("token");
            Log.Info($"Prihlásený {Result.Email} na {server}");
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (ApiException ex)
        {
            if (ex.NeedCode)
            {
                _codeLabel.Visible = _code.Visible = true;
                _code.Focus();
            }
            _err.Text = ex.Message;
        }
        catch (Exception ex) { _err.Text = ex.Message; }
        finally { _ok.Enabled = true; UseWaitCursor = false; }
    }
}
