using System.Drawing;

namespace CloudWin;

/// <summary>Okienko na heslo k zamknutej zložke (nahrávanie z panela, „Odoslať do“, automatické screenshoty).</summary>
public static class LockPrompt
{
    /// <summary>Vráti heslo, alebo null ak používateľ zrušil. Bezpečné volať z ľubovoľného vlákna.</summary>
    public static Task<string> Ask(Control ui, string folderName, string error)
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Show()
        {
            try
            {
                using var f = new LockPromptForm(folderName, error);
                tcs.TrySetResult(f.ShowDialog() == DialogResult.OK ? f.Password : null);
            }
            catch (Exception ex) { Log.Error("Heslo zložky: " + ex.Message); tcs.TrySetResult(null); }
        }
        ui.BeginInvoke(Show);
        return tcs.Task;
    }
}

internal sealed class LockPromptForm : Form
{
    private readonly TextBox _pw = new() { UseSystemPasswordChar = true, Width = 300 };
    public string Password => _pw.Text;

    public LockPromptForm(string folderName, string error)
    {
        Text = "Zamknutá zložka – Cloud";
        Icon = AppInfo.Icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10f);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(18);

        var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
        var head = new Label { AutoSize = true, Font = new Font("Segoe UI Semibold", 11.5f), Text = "🔒  Zložka „" + folderName + "“ je zamknutá", MaximumSize = new Size(360, 0), Margin = new Padding(0, 0, 0, 6) };
        var info = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(360, 0), Text = "Zadaj heslo zložky, aby sa do nej dalo nahrať. Aplikácia si ho zapamätá, kým ju nezavrieš (pri zložke „pri každom otvorení“ najviac 30 minút).", Margin = new Padding(0, 0, 0, 10) };
        _pw.Margin = new Padding(0, 0, 0, 4);
        _pw.Width = 360;
        var err = new Label { AutoSize = true, ForeColor = Color.FromArgb(180, 35, 24), MaximumSize = new Size(360, 0), Text = error ?? "", Visible = !string.IsNullOrEmpty(error), Margin = new Padding(0, 2, 0, 4) };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Width = 360, Margin = new Padding(0, 10, 0, 0) };
        var ok = new Button { Text = "Odomknúť", DialogResult = DialogResult.OK, AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
        var cancel = new Button { Text = "Zrušiť", DialogResult = DialogResult.Cancel, AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
        buttons.Controls.Add(ok); buttons.Controls.Add(cancel);
        buttons.MinimumSize = new Size(360, 0);
        col.Controls.AddRange(new Control[] { head, info, _pw, err, buttons });
        Controls.Add(col);
        AcceptButton = ok; CancelButton = cancel;
        Shown += (_, _) => { Activate(); _pw.Focus(); };
    }
}
