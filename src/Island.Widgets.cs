using System.Diagnostics;

namespace Jpixel;

internal sealed partial class Island
{
    readonly Dictionary<string, Form> pinnedWidgets = [];

    void RenderWidgets()
    {
        body.Controls.Add(new Label { Text = "Pin a widget to your desktop", AutoSize = true, ForeColor = Muted });
        body.Controls.Add(Button("Clock", () => PinWidget("Clock", () => DateTime.Now.ToString("ddd, d MMM   HH:mm:ss"))));
        body.Controls.Add(Button("PC stats", () => PinWidget("PC stats", () => $"CPU {Native.CpuUsage()}    RAM {Native.MemoryUsage()}")));
        body.Controls.Add(Button("Battery", () => PinWidget("Battery", () =>
        {
            var power = SystemInformation.PowerStatus;
            return power.BatteryChargeStatus.HasFlag(BatteryChargeStatus.NoSystemBattery)
                ? "No battery detected"
                : $"{power.BatteryLifePercent:P0}    {(power.PowerLineStatus == PowerLineStatus.Online ? "Plugged in" : "On battery")}";
        })));
        body.Controls.Add(Button("Focus timer", () => PinWidget("Focus timer", () =>
        {
            var remaining = focusEnd - DateTimeOffset.UtcNow;
            return remaining > TimeSpan.Zero
                ? $"{timerName}    {remaining.Hours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}"
                : "No active timer";
        })));
    }

    void PinWidget(string name, Func<string> read)
    {
        if (pinnedWidgets.TryGetValue(name, out var existing))
        {
            existing.Activate();
            return;
        }
        var area = Screen.FromHandle(Handle).WorkingArea;
        int offset = Px(24 + pinnedWidgets.Count * 32);
        var widget = new Form
        {
            Text = name, FormBorderStyle = FormBorderStyle.FixedToolWindow,
            StartPosition = FormStartPosition.Manual, ShowInTaskbar = false,
            Location = new Point(area.Right - Px(248) - offset, area.Top + offset),
            ClientSize = new Size(Px(225), Px(48)), BackColor = Ink, ForeColor = TextColor
        };
        var value = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = read() };
        widget.Controls.Add(value);
        var clock = new System.Windows.Forms.Timer { Interval = 1000 };
        clock.Tick += (_, _) => value.Text = read();
        widget.FormClosed += (_, _) =>
        {
            clock.Dispose();
            pinnedWidgets.Remove(name);
            widget.Dispose();
        };
        pinnedWidgets.Add(name, widget);
        widget.Show();
        clock.Start();
    }

    void RenderQuickControls()
    {
        body.Controls.Add(Button("Mute microphone", ToggleMic));
        body.Controls.Add(Button("App mixer", () => { page = "Mixer"; RenderPanel(); }));
        body.Controls.Add(new Label { Text = "Open Windows settings", AutoSize = true, ForeColor = Muted });
        (string Label, string Uri)[] settingsLinks =
        [
            ("Display and brightness", "display"), ("Wi-Fi", "network-wifi"),
            ("Bluetooth", "bluetooth"), ("Focus", "focus"), ("Power", "powersleep")
        ];
        var links = new FlowLayoutPanel { Width = Px(436), Height = Px(94) };
        foreach (var (label, uri) in settingsLinks)
            links.Controls.Add(Button(label, () => Process.Start(new ProcessStartInfo("ms-settings:" + uri) { UseShellExecute = true })));
        body.Controls.Add(links);
    }
}
