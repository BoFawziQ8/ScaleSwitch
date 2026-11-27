using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScaleSwitch;

internal sealed class SettingsForm : Form
{
    private sealed record MonitorItem(DisplayApi.Monitor Monitor, int Number)
    {
        public override string ToString() =>
            $"{Loc.T("Screen")} {Number}"
            + (string.IsNullOrWhiteSpace(Monitor.Friendly) ? "" : $" · {Monitor.Friendly}");
    }

    private sealed record ScaleItem(int? Percent)
    {
        public override string ToString() => Percent is int percent ? $"{percent}%" : Loc.T("Previous");
    }

    private readonly Settings _settings;
    private readonly float _k;
    private readonly List<DisplayApi.Monitor> _monitors = DisplayApi.Snapshot();
    private readonly ComboBox _monitorBox;
    private readonly ComboBox _scaleBox;
    private readonly CheckBox _startup;
    private readonly RadioButton _arabic;
    private readonly RadioButton _english;

    public SettingsForm(Settings settings)
    {
        _settings = settings;
        _k = PrimaryScaleFactor();
        bool rtl = Loc.Current == Loc.Language.Arabic;

        int S(int value) => (int)Math.Round(value * _k);

        _monitorBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(240), Margin = new Padding(0, S(3), 0, 0) };
        _scaleBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(240), Margin = new Padding(0, S(3), 0, 0) };
        _startup = new CheckBox { AutoSize = true, Text = Loc.T("Startup"), Margin = new Padding(0, S(12), 0, 0) };
        _arabic = new RadioButton { AutoSize = true, Text = Loc.T("Arabic"), Checked = Loc.Current == Loc.Language.Arabic, Margin = new Padding(0, S(4), 0, 0) };
        _english = new RadioButton { AutoSize = true, Text = Loc.T("English"), Checked = Loc.Current == Loc.Language.English, Margin = new Padding(0, S(10), 0, 0) };

        Text = Loc.T("SettingsTitle");
        Font = new Font("Segoe UI", 9.75f);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(420), S(300));
        RightToLeft = rtl ? RightToLeft.Yes : RightToLeft.No;
        RightToLeftLayout = rtl;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Padding = new Padding(0, S(10), S(4), 0),
        };
        var save = new Button
        {
            Text = Loc.T("Save"),
            AutoSize = true,
            MinimumSize = new Size(S(90), S(30)),
            Margin = new Padding(0, 0, S(8), 0),
        };
        var cancel = new Button
        {
            Text = Loc.T("Cancel"),
            AutoSize = true,
            MinimumSize = new Size(S(90), S(30)),
            DialogResult = DialogResult.Cancel,
            Margin = new Padding(0),
        };
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);

        var settingsTab = new TabPage(Loc.T("TabGeneral")) { Padding = new Padding(S(12)) };
        var languageTab = new TabPage(Loc.T("TabLanguage")) { Padding = new Padding(S(12)) };

        var quickHeader = new Label
        {
            Text = Loc.T("QuickGroup"),
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, S(10)),
        };

        var generalBody = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Dock = DockStyle.Top,
        };
        generalBody.Controls.Add(quickHeader);
        generalBody.Controls.Add(Row(S, Label(Loc.T("QuickMonitor"), rtl, S), _monitorBox));
        generalBody.Controls.Add(Row(S, Label(Loc.T("QuickScale"), rtl, S), _scaleBox));
        generalBody.Controls.Add(_startup);
        settingsTab.Controls.Add(generalBody);

        var languageBody = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Dock = DockStyle.Top,
        };
        languageBody.Controls.Add(_arabic);
        languageBody.Controls.Add(_english);
        languageTab.Controls.Add(languageBody);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(settingsTab);
        tabs.TabPages.Add(languageTab);

        Controls.Add(tabs);
        Controls.Add(buttons);
        AcceptButton = save;
        CancelButton = cancel;

        _startup.Checked = Program.IsStartupEnabled();
        FillMonitors();
        _monitorBox.SelectedIndexChanged += (_, _) => FillScales();
        FillScales();
        save.Click += (_, _) => SaveChanges();
    }

    

    private static float PrimaryScaleFactor()
    {
        IntPtr monitor = MonitorFromPoint(new Point(0, 0), 1);
        if (GetDpiForMonitor(monitor, 0, out uint dpiX, out _) == 0 && dpiX > 0)
            return dpiX / 96f;
        return 1f;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point point, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    private static Label Label(string text, bool rtl, Func<int, int> scale) => new()
    {
        Text = text,
        AutoSize = false,
        Width = scale(80),
        Height = scale(24),
        TextAlign = rtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft,
        Margin = new Padding(0, scale(3), scale(8), 0),
    };

    private static FlowLayoutPanel Row(Func<int, int> scale, params Control[] controls)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, scale(6)),
        };
        foreach (var control in controls) row.Controls.Add(control);
        return row;
    }

    private void FillMonitors()
    {
        for (int i = 0; i < _monitors.Count; i++)
            _monitorBox.Items.Add(new MonitorItem(_monitors[i], i + 1));

        int selected = 0;
        if (!string.IsNullOrEmpty(_settings.QuickMonitor))
            for (int i = 0; i < _monitors.Count; i++)
                if (MonitorKey.For(_monitors[i]) == _settings.QuickMonitor)
                {
                    selected = i;
                    break;
                }
        if (_monitorBox.Items.Count > 0) _monitorBox.SelectedIndex = selected;
    }

    private void FillScales()
    {
        _scaleBox.Items.Clear();
        _scaleBox.Items.Add(new ScaleItem(null));
        if (_monitorBox.SelectedItem is MonitorItem item && item.Monitor.CanScale)
            foreach (var (_, percent) in item.Monitor.Options())
                _scaleBox.Items.Add(new ScaleItem(percent));

        int selected = 0;
        if (_settings.QuickPercent is int chosen)
            for (int i = 1; i < _scaleBox.Items.Count; i++)
                if (_scaleBox.Items[i] is ScaleItem { Percent: int percent } && percent == chosen)
                {
                    selected = i;
                    break;
                }
        _scaleBox.SelectedIndex = selected;
    }

    private void SaveChanges()
    {
        if (_monitorBox.SelectedItem is MonitorItem monitor)
            _settings.QuickMonitor = MonitorKey.For(monitor.Monitor);
        _settings.QuickPercent = (_scaleBox.SelectedItem as ScaleItem)?.Percent;

        Program.SetStartup(_startup.Checked);

        Loc.Current = _english.Checked ? Loc.Language.English : Loc.Language.Arabic;
        _settings.Language = Loc.Current == Loc.Language.English ? "en" : "ar";

        _settings.Save();
        DialogResult = DialogResult.OK;
    }
}