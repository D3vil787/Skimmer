using System.Globalization;
using System.Text.RegularExpressions;

namespace Skimmer;

static class PhotoNavigation
{
    // Camera timestamps represent local wall time. Do not parse the address,
    // channel number or unrelated digits as a date.
    static readonly Regex Stamp = new(@"(?<![0-9])([0-9]{8})[_-]?([0-9]{6})([0-9]{3})?(?![0-9])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static DateTime Time(FileEntry file)
    {
        var m = Stamp.Match(file.Name);
        if (m.Success && DateTime.TryParseExact(m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value,
            m.Groups[3].Success ? "yyyyMMddHHmmssfff" : "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var value)) return value;
        return file.Modified;
    }

    public static int AtOrAfter(FileEntry[] files, DateTime time)
    {
        int best = -1;
        DateTime first = DateTime.MaxValue;
        for (int i = 0; i < files.Length; i++)
        {
            var stamp = Time(files[i]);
            if (stamp >= time && stamp < first) { best = i; first = stamp; }
        }
        return best;
    }

    static Form Dialog(string title, out TableLayoutPanel panel)
    {
        var form = new Form
        {
            Text = Lang.Get(title), FormBorderStyle = FormBorderStyle.FixedDialog,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
            StartPosition = FormStartPosition.CenterParent, Font = UiTheme.Default,
            AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96)
        };
        panel = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(14), Dock = DockStyle.Fill };
        form.Controls.Add(panel);
        return form;
    }

    static bool Show(Form form, TableLayoutPanel panel, IWin32Window owner, Func<bool> validate)
    {
        var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 12, 0, 0) };
        var ok = UiStyle.Button(Lang.Get("ok"), (_, _) =>
        {
            if (validate()) form.DialogResult = DialogResult.OK;
            else MessageBox.Show(form, Lang.Get("nav.missing"), form.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }, primary: true);
        var cancel = UiStyle.Button(Lang.Get("cancel"));
        cancel.DialogResult = DialogResult.Cancel;
        buttons.Controls.AddRange([ok, cancel]);
        panel.Controls.Add(buttons);
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        UiStyle.Attach(form);
        return form.ShowDialog(owner) == DialogResult.OK;
    }

    public static string Prompt(IWin32Window owner, string title, string initial, Func<string, bool> validate)
    {
        using var form = Dialog(title, out var panel);
        var input = new TextBox { Text = initial, Width = 420, AccessibleName = form.Text };
        panel.Controls.Add(input);
        form.Shown += (_, _) =>
        {
            input.Focus();
            input.Select(0, title == "nav.rename" ? Path.GetFileNameWithoutExtension(initial).Length : input.TextLength);
        };
        return Show(form, panel, owner, () => input.Text.Trim().Length > 0 && validate(input.Text.Trim()))
            ? input.Text.Trim() : null;
    }

    public static int Jump(IWin32Window owner, FileEntry[] files, int current)
    {
        if (files.Length == 0) return -1;
        current = Math.Clamp(current, 0, files.Length - 1);
        using var form = Dialog("nav.goto", out var panel);
        var byTime = new RadioButton { Text = Lang.Get("nav.time"), Checked = true, AutoSize = true };
        var byNumber = new RadioButton { Text = Lang.Format("nav.number", files.Length), AutoSize = true };
        var initial = Time(files[current]);
        var date = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 145,
            Value = initial < DateTimePicker.MinimumDateTime || initial > DateTimePicker.MaximumDateTime ? DateTime.Today : initial };
        var clock = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm:ss",
            ShowUpDown = true, Width = 130, Value = date.Value };
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        row.Controls.AddRange([date, clock]);
        var number = new NumericUpDown { Width = 150, Minimum = 1, Maximum = files.Length, Value = current + 1 };
        date.Enter += (_, _) => byTime.Checked = true;
        clock.Enter += (_, _) => byTime.Checked = true;
        number.Enter += (_, _) => { byNumber.Checked = true; number.Select(0, number.Text.Length); };
        panel.Controls.AddRange([byTime, row, byNumber, number]);
        int result = -1;
        return Show(form, panel, owner, () =>
        {
            var time = date.Value.Date.Add(new TimeSpan(clock.Value.Hour, clock.Value.Minute, clock.Value.Second));
            result = byNumber.Checked ? (int)number.Value - 1 : AtOrAfter(files, time);
            return result >= 0;
        }) ? result : -1;
    }
}
