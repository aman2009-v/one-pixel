using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Jpixel;

internal sealed partial class Island
{
    TaskbarDock? taskbar;

    void ToggleTaskbar()
    {
        if (taskbar is not null)
        {
            taskbar.Close();
            return;
        }
        try
        {
            var dock = new TaskbarDock(settings.Pins);
            taskbar = dock;
            dock.FormClosed += (_, _) => taskbar = null;
            dock.Show();
            dock.ReplaceShellTaskbar();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            taskbar?.Close();
            MessageBox.Show(this, ex.Message, "Jpixel taskbar");
        }
    }
}

internal sealed class TaskbarDock : Form
{
    const string ShellTaskbarClass = "Shell_TrayWnd";
    readonly System.Windows.Forms.Timer clock = new() { Interval = 1000 };
    IntPtr hiddenTaskbar;

    internal TaskbarDock(IEnumerable<string> pins)
    {
        var screen = Screen.PrimaryScreen!;
        Text = "Jpixel Taskbar";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(37, 39, 42);
        ForeColor = Color.FromArgb(244, 240, 233);
        Bounds = new Rectangle(screen.Bounds.Left, screen.Bounds.Bottom - 46, screen.Bounds.Width, 46);
        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
        var right = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 244, WrapContents = false };
        Controls.Add(row);
        Controls.Add(right);
        Add(row, "Start", () => SendKeys.Send("^{ESC}"));
        Add(row, "Open windows", () => SwitchToOpenWindow(row.Controls[1]));
        foreach (string pin in pins.Where(Path.Exists))
            Add(row, Path.GetFileNameWithoutExtension(pin), () => Launch(pin));
        var time = new Label { Width = 58, Height = 38, TextAlign = ContentAlignment.MiddleCenter };
        right.Controls.Add(time);
        Add(right, "Settings", () => Launch("ms-settings:"));
        Add(right, "Restore", Close);
        void UpdateClock() => time.Text = DateTime.Now.ToString("HH:mm");
        clock.Tick += (_, _) => UpdateClock();
        UpdateClock();
        clock.Start();
    }

    static void Add(Control row, string label, Action action)
    {
        var button = new Button { Text = label, AutoSize = true, Height = 34, FlatStyle = FlatStyle.Flat };
        button.Click += (_, _) => action();
        row.Controls.Add(button);
    }

    void Launch(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception ex) { MessageBox.Show(this, ex.Message); }
    }

    void SwitchToOpenWindow(Control anchor)
    {
        var menu = new ContextMenuStrip();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    IntPtr window = process.MainWindowHandle;
                    if (process.Id == Environment.ProcessId || window == IntPtr.Zero || process.MainWindowTitle.Length == 0) continue;
                    menu.Items.Add(process.MainWindowTitle, null, (_, _) =>
                    {
                        if (IsIconic(window)) ShowWindowAsync(window, 9);
                        SetForegroundWindow(window);
                    });
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        if (menu.Items.Count == 0) menu.Items.Add("No open windows").Enabled = false;
        menu.Closed += (_, _) => menu.Dispose();
        menu.Show(anchor, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
    }

    internal void ReplaceShellTaskbar()
    {
        var window = FindWindow(ShellTaskbarClass, null);
        if (window == IntPtr.Zero || !IsWindowVisible(window))
            throw new InvalidOperationException("The Windows taskbar is unavailable.");
        using var current = Process.GetCurrentProcess();
        using var guard = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "--restore-taskbar-on-exit", current.Id.ToString(), current.StartTime.ToUniversalTime().Ticks.ToString(), window.ToInt64().ToString() }
        }) ?? throw new InvalidOperationException("Could not start Windows taskbar recovery.");
        hiddenTaskbar = window;
        ShowWindowAsync(window, 0);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        clock.Dispose();
        if (hiddenTaskbar != IntPtr.Zero) ShowWindowAsync(hiddenTaskbar, 8);
        base.OnFormClosed(e);
    }

    internal static void RestoreWhenOwnerExits(string[] args)
    {
        if (args.Length != 4 || !int.TryParse(args[1], out int pid) ||
            !long.TryParse(args[2], out long started) || !long.TryParse(args[3], out long handle)) return;
        try
        {
            using var owner = Process.GetProcessById(pid);
            if (owner.StartTime.ToUniversalTime().Ticks == started) owner.WaitForExit();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
        var window = new IntPtr(handle);
        if (window == FindWindow(ShellTaskbarClass, null) && !IsWindowVisible(window)) ShowWindowAsync(window, 8);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindow(string className, string? title);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr window);
}
