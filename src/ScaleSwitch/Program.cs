using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScaleSwitch;

internal static class Loc
{
    internal enum Language { Arabic, English }

    internal static Language Current { get; set; } = Language.Arabic;

    private static readonly Dictionary<string, (string Ar, string En)> Map = new()
    {
        ["MenuTitle"] = ("تحجيم عرض الشاشات", "Display scaling"),
        ["Screen"] = ("الشاشة", "Screen"),
        ["NoMonitors"] = ("لا توجد شاشات متصلة", "No displays connected"),
        ["Default"] = ("الافتراضي", "default"),
        ["Settings"] = ("الإعدادات…", "Settings…"),
        ["Exit"] = ("خروج", "Exit"),
        ["LeftClick"] = ("نقرة يسار", "Left click"),
        ["Previous"] = ("السابق — بين آخر مقياسين", "Previous — last two scales"),
        ["PreviousShort"] = ("السابق", "Previous"),
        ["SettingsTitle"] = ("إعدادات ScaleSwitch", "ScaleSwitch settings"),
        ["QuickGroup"] = ("التبديل السريع (نقرة يسار)", "Quick switch (left click)"),
        ["QuickMonitor"] = ("الشاشة", "Monitor"),
        ["QuickScale"] = ("المقياس", "Scale"),
        ["Startup"] = ("التشغيل عند تسجيل الدخول", "Start with Windows"),
        ["TabGeneral"] = ("الإعدادات", "Settings"),
        ["TabLanguage"] = ("اللغة", "Language"),
        ["Arabic"] = ("العربية", "Arabic"),
        ["English"] = ("English", "English"),
        ["Save"] = ("حفظ", "Save"),
        ["Cancel"] = ("إلغاء", "Cancel"),
        ["ScaleError"] = ("تعذّر تغيير المقياس (رمز {0}).", "Couldn't change the scale (code {0})."),
        ["NotUpdated"] = ("صدر أمر التغيير، لكن الشاشة لم تتحدّث بعد. افتح القائمة للتأكد.", "The change was sent, but the display hasn't updated yet. Open the menu to check."),
        ["Unsupported"] = ("هذه الشاشة لا تدعم تغيير المقياس.", "This display doesn't support scaling."),
        ["NoAlt"] = ("لا يوجد مقياس بديل على هذه الشاشة.", "This display has no alternative scale."),
        ["QuickFailed"] = ("تعذّر تنفيذ التبديل السريع.", "Quick switch failed."),
    };

    internal static string T(string key) =>
        Current == Language.Arabic ? Map[key].Ar : Map[key].En;

    internal static string F(string key, params object[] args) => string.Format(T(key), args);
}

internal static class MonitorKey
{
    internal static string For(DisplayApi.Monitor monitor) =>
        (string.IsNullOrWhiteSpace(monitor.Friendly) ? monitor.GdiName : monitor.Friendly)
        + "|" + monitor.Width + "x" + monitor.Height;
}

internal static class Program
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "ScaleSwitch";

    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\ScaleSwitch.SingleInstance", out bool isFirstInstance);
        if (!isFirstInstance) return;

        ApplicationConfiguration.Initialize();
        try
        {
            using var context = new TrayContext();
            Application.Run(context);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "ScaleSwitch", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return key?.GetValue(RunValueName) is string;
    }

    internal static void SetStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true);
        if (enabled) key.SetValue(RunValueName, $"\"{Application.ExecutablePath}\"");
        else key.DeleteValue(RunValueName, false);
    }
}

internal sealed class TrayContext : ApplicationContext
{
    private sealed record ScaleAction(DisplayApi.Monitor Monitor, int Rel);

    private readonly Settings _settings;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu;
    private readonly System.Windows.Forms.Timer _poll;
    private bool _busy;
    private long _lastLeftClick;

    public TrayContext()
    {
        _settings = Settings.Load();
        Loc.Current = _settings.Language == "en" ? Loc.Language.English : Loc.Language.Arabic;

        _menu = new ContextMenuStrip
        {
            RightToLeft = Loc.Current == Loc.Language.Arabic ? RightToLeft.Yes : RightToLeft.No,
            ShowImageMargin = false,
            Font = new Font("Segoe UI", 9.75f),
            Renderer = new RadioRenderer(),
        };
        _menu.Opening += (_, _) => BuildMenu();

        var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        _tray = new NotifyIcon
        {
            Icon = icon,
            Text = "ScaleSwitch",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) OnLeftClick();
        };

        _poll = new System.Windows.Forms.Timer { Interval = 4000 };
        _poll.Tick += (_, _) => UpdateTooltip();
        _poll.Start();
        UpdateTooltip();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _poll.Dispose();
            _tray.Dispose();
            _menu.Dispose();
        }
        base.Dispose(disposing);
    }

    private void BuildMenu()
    {
        var monitors = DisplayApi.Snapshot();
        _menu.RightToLeft = Loc.Current == Loc.Language.Arabic ? RightToLeft.Yes : RightToLeft.No;
        _menu.Items.Clear();

        _menu.Items.Add(new ToolStripMenuItem(Loc.T("MenuTitle"))
        {
            Enabled = false,
            Font = new Font(_menu.Font, FontStyle.Bold),
        });
        _menu.Items.Add(new ToolStripSeparator());

        if (monitors.Count == 0)
            _menu.Items.Add(new ToolStripMenuItem(Loc.T("NoMonitors")) { Enabled = false });

        for (int i = 0; i < monitors.Count; i++)
        {
            var monitor = monitors[i];
            var title = $"{Loc.T("Screen")} {i + 1} · \u202A{monitor.Width}×{monitor.Height}\u202C";
            if (!string.IsNullOrWhiteSpace(monitor.Friendly)) title += $" · {monitor.Friendly}";
            title += $" — {monitor.CurrentPercent}%";

            var top = new ToolStripMenuItem(title);
            if (monitor.CanScale)
            {
                foreach (var (rel, percent) in monitor.Options())
                {
                    var item = new ToolStripMenuItem(percent == monitor.RecommendedPercent
                        ? $"{percent}%   ({Loc.T("Default")})"
                        : $"{percent}%")
                    {
                        Checked = Math.Abs(percent - monitor.CurrentPercent) <= 1,
                    };
                    item.Tag = new ScaleAction(monitor, rel);
                    item.Click += OnScaleClicked;
                    top.DropDownItems.Add(item);
                }
            }
            else
            {
                top.Enabled = false;
            }
            _menu.Items.Add(top);
        }

        _menu.Items.Add(new ToolStripSeparator());

        var quick = PickQuickMonitor(monitors);
        if (quick != null)
        {
            string target = _settings.QuickPercent is int q && quick.Options().Any(o => o.Percent == q)
                ? $"{q}%"
                : Loc.T("PreviousShort");
            int number = monitors.IndexOf(quick) + 1;
            _menu.Items.Add(new ToolStripMenuItem($"{Loc.T("LeftClick")}: {Loc.T("Screen")} {number} · {target}")
            {
                Enabled = false,
            });
            _menu.Items.Add(new ToolStripSeparator());
        }

        _menu.Items.Add(new ToolStripMenuItem(Loc.T("Settings"), null, OnSettingsClicked));
        _menu.Items.Add(new ToolStripMenuItem(Loc.T("Exit"), null, (_, _) => ExitApp()));
    }

    private async void OnSettingsClicked(object? sender, EventArgs e)
    {
        await Task.Delay(80);
        using var form = new SettingsForm(_settings);
        form.ShowDialog();
    }

    private void OnLeftClick()
    {
        long now = Environment.TickCount64;
        if (now - _lastLeftClick < 450) return;
        _lastLeftClick = now;
        _ = QuickToggleAsync();
    }

    private async Task QuickToggleAsync()
    {
        if (_busy) return;
        try
        {
            var monitors = DisplayApi.Snapshot();
            var monitor = PickQuickMonitor(monitors);
            if (monitor == null) return;
            if (!monitor.CanScale)
            {
                Balloon(Loc.T("Unsupported"));
                return;
            }

            int current = monitor.CurrentPercent;
            int? chosen = _settings.QuickPercent is int q && monitor.Options().Any(o => o.Percent == q) ? q : null;
            int target = chosen is int c
                ? (Math.Abs(current - c) <= 1 ? Baseline(monitor) : c)
                : Baseline(monitor);

            if (Math.Abs(target - current) <= 1)
            {
                var percents = monitor.Options().Select(o => o.Percent).ToList();
                int index = percents.FindIndex(p => Math.Abs(p - current) <= 1);
                if (index < 0 || percents.Count < 2)
                {
                    Balloon(Loc.T("NoAlt"));
                    return;
                }
                target = index > 0 ? percents[index - 1] : percents[1];
            }

            var option = monitor.Options().First(o => o.Percent == target);
            _busy = true;
            try
            {
                _settings.Previous[MonitorKey.For(monitor)] = current;
                _settings.Save();

                int error = DisplayApi.SetScale(monitor, option.Rel);
                if (error != 0)
                {
                    Balloon(Loc.F("ScaleError", error));
                    return;
                }

                bool applied = await DisplayApi.WaitForPercentAsync(monitor.GdiName, target, 3000);
                UpdateTooltip();
                if (!applied) Balloon(Loc.T("NotUpdated"));
            }
            finally
            {
                _busy = false;
            }
        }
        catch
        {
            Balloon(Loc.T("QuickFailed"));
        }
    }

    private async void OnScaleClicked(object? sender, EventArgs e)
    {
        if (_busy || sender is not ToolStripMenuItem { Tag: ScaleAction action }) return;

        var monitor = DisplayApi.Snapshot().FirstOrDefault(m => m.GdiName == action.Monitor.GdiName) ?? action.Monitor;
        int expected = monitor.ExpectedPercent(action.Rel);
        if (Math.Abs(expected - monitor.CurrentPercent) <= 1) return;

        _busy = true;
        try
        {
            _settings.Previous[MonitorKey.For(monitor)] = monitor.CurrentPercent;
            _settings.Save();

            int error = DisplayApi.SetScale(monitor, action.Rel);
            if (error != 0)
            {
                Balloon(Loc.F("ScaleError", error), ToolTipIcon.Error);
                return;
            }

            bool applied = await DisplayApi.WaitForPercentAsync(monitor.GdiName, expected, 3000);
            UpdateTooltip();
            if (!applied) Balloon(Loc.T("NotUpdated"));
        }
        finally
        {
            _busy = false;
        }
    }

    private DisplayApi.Monitor? PickQuickMonitor(List<DisplayApi.Monitor> monitors)
    {
        if (monitors.Count == 0) return null;
        if (!string.IsNullOrEmpty(_settings.QuickMonitor))
            foreach (var monitor in monitors)
                if (MonitorKey.For(monitor) == _settings.QuickMonitor) return monitor;
        return monitors[0];
    }

    private int Baseline(DisplayApi.Monitor monitor)
    {
        if (_settings.Previous.TryGetValue(MonitorKey.For(monitor), out int previous)
            && monitor.Options().Any(o => o.Percent == previous))
            return previous;
        return monitor.RecommendedPercent;
    }

    private void Balloon(string message, ToolTipIcon icon = ToolTipIcon.Warning) =>
        _tray.ShowBalloonTip(4000, "ScaleSwitch", message, icon);

    private void UpdateTooltip()
    {
        try
        {
            var monitors = DisplayApi.Snapshot();
            var text = "ScaleSwitch  " + string.Join("  ", monitors.Select((m, i) => $"{i + 1}:{m.CurrentPercent}%"));
            _tray.Text = text.Length <= 63 ? text : text[..63];
        }
        catch
        {
            // tooltip is cosmetic; ignore transient failures during display changes
        }
    }

    private void ExitApp()
    {
        _poll.Stop();
        _tray.Visible = false;
        ExitThread();
    }

    private sealed class RadioRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var graphics = e.Graphics;
            var previous = graphics.SmoothingMode;
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var bounds = e.ImageRectangle;
            int size = Math.Max(7, (int)(Math.Min(bounds.Width, bounds.Height) * 0.62));
            using var brush = new SolidBrush(Color.FromArgb(37, 99, 235));
            graphics.FillEllipse(brush, bounds.X + (bounds.Width - size) / 2, bounds.Y + (bounds.Height - size) / 2, size, size);
            graphics.SmoothingMode = previous;
        }
    }
}