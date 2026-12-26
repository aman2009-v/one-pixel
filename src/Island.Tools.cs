using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Jpixel;

internal static class NativeTools
{
    [DllImport("user32.dll")]
    internal static extern bool AddClipboardFormatListener(IntPtr window);
}

internal sealed partial class Island
{
    readonly List<(string Title, DateTimeOffset At)> alerts = [];
    sealed record ClipboardEntry(string Kind, string Content, bool Pinned)
    {
        public override string ToString()
        {
            string label = Kind switch
            {
                "Image" => "Image",
                "Files" => string.Join(", ", Content.Split('\n').Select(Path.GetFileName)),
                _ => Content.Replace('\r', ' ').Replace('\n', ' ')
            };
            return (Pinned ? "Pinned  " : "") + (label.Length > 95 ? label[..95] + "…" : label);
        }
    }

    readonly List<ClipboardEntry> clipboardItems = [];
    static string ClipboardPath => Path.Combine(Path.GetDirectoryName(ConfigPath)!, "clipboard-history.json");
    readonly System.Windows.Forms.Timer focusTimer = new() { Interval = 250 };
    DateTimeOffset focusEnd;
    Label? focusLabel;
    ListBox? clipboardList;

    void LoadClipboardHistory()
    {
        try
        {
            if (File.Exists(ClipboardPath) && new FileInfo(ClipboardPath).Length <= 72_000_000)
                clipboardItems.AddRange((System.Text.Json.JsonSerializer.Deserialize<ClipboardEntry[]>(File.ReadAllText(ClipboardPath)) ?? [])
                    .Where(item => item.Pinned || settings.PersistClipboard).Take(25));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
    }

    void SaveClipboardHistory()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ClipboardPath)!);
            File.WriteAllText(ClipboardPath + ".tmp",
                System.Text.Json.JsonSerializer.Serialize(clipboardItems.Where(item => item.Pinned || settings.PersistClipboard)));
            File.Move(ClipboardPath + ".tmp", ClipboardPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    void ReadClipboard()
    {
        try
        {
            ClipboardEntry entry;
            if (Clipboard.ContainsFileDropList())
                entry = new("Files", string.Join("\n", Clipboard.GetFileDropList().Cast<string>()), false);
            else if (Clipboard.ContainsImage())
            {
                using var image = Clipboard.GetImage();
                if (image is null || (long)image.Width * image.Height > 12_000_000) return;
                using var png = new MemoryStream();
                image.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                if (png.Length > 2_000_000) return;
                entry = new("Image", Convert.ToBase64String(png.ToArray()), false);
            }
            else if (Clipboard.ContainsText())
                entry = new("Text", Clipboard.GetText(), false);
            else return;

            if (entry.Content.Length == 0 || (entry.Kind != "Image" && entry.Content.Length > 65536)) return;
            var duplicate = clipboardItems.FindIndex(item => item.Kind == entry.Kind && item.Content == entry.Content);
            if (duplicate == 0) return;
            if (duplicate >= 0)
            {
                entry = clipboardItems[duplicate];
                clipboardItems.RemoveAt(duplicate);
            }
            if (clipboardItems.Count >= 25)
            {
                var removable = clipboardItems.FindLastIndex(item => !item.Pinned);
                if (removable < 0) return;
                clipboardItems.RemoveAt(removable);
            }
            clipboardItems.Insert(0, entry);
            if (settings.PersistClipboard || entry.Pinned) SaveClipboardHistory();
            FillClipboard();
        }
        catch (Exception ex) when (ex is ExternalException or ArgumentException) { }
    }

    void FillClipboard()
    {
        if (clipboardList is not { IsDisposed: false } list) return;
        list.BeginUpdate();
        list.Items.Clear();
        list.Items.AddRange(clipboardItems.OrderByDescending(item => item.Pinned).ToArray());
        list.EndUpdate();
    }

    void RenderTools()
    {
        var workspaces = new FlowLayoutPanel { Width = Math.Max(Px(260), deck.Width - Px(24)), Height = Px(70) };
        workspaces.Controls.Add(Button("Widgets", () => { page = "Widgets"; RenderPanel(); }));
        workspaces.Controls.Add(Button("Quick controls", () => { page = "Controls"; RenderPanel(); }));
        workspaces.Controls.Add(Button("Notifications", () => { page = "Notifications"; RenderPanel(); }));
        workspaces.Controls.Add(Button("Web and chat", () => { page = "Web"; RenderPanel(); }));
        workspaces.Controls.Add(Button("Codex", () => { page = "Codex"; RenderPanel(); }));
        workspaces.Controls.Add(Button("News", () => { page = "News"; RenderPanel(); }));
        body.Controls.Add(workspaces);
        var controls = new FlowLayoutPanel { Width = Px(436), Height = Px(48), WrapContents = false };
        controls.Controls.Add(Button("25 min focus", () => StartTimer(TimeSpan.FromMinutes(25))));
        controls.Controls.Add(Button("Reminder", SetReminder));
        controls.Controls.Add(Button("Cancel timer", () => { focusEnd = default; focusTimer.Stop(); UpdateFocus(); }));
        body.Controls.Add(controls);
        focusLabel = new Label { Width = Px(436), Height = Px(25), ForeColor = Accent };
        body.Controls.Add(focusLabel);
        UpdateFocus();

        body.Controls.Add(new Label { Text = "Clipboard history", Width = Px(436), ForeColor = TextColor });
        var list = new ListBox
        {
            Width = Px(436), Height = Px(87), BackColor = Surface,
            ForeColor = TextColor, BorderStyle = BorderStyle.None,
            AccessibleName = "Clipboard history"
        };
        clipboardList = list;
        body.Controls.Add(list);
        FillClipboard();
        var actions = new FlowLayoutPanel { Width = Px(544), Height = Px(76) };
        actions.Controls.Add(Button("Copy selected", CopySelected));
        actions.Controls.Add(Button("Pin or unpin", () =>
        {
            if (list.SelectedItem is not ClipboardEntry item) return;
            clipboardItems[clipboardItems.IndexOf(item)] = item with { Pinned = !item.Pinned };
            SaveClipboardHistory();
            FillClipboard();
        }));
        actions.Controls.Add(Button("Clear history", () =>
        {
            clipboardItems.Clear();
            SaveClipboardHistory();
            FillClipboard();
        }));
        actions.Controls.Add(Button("Sound settings", () =>
            Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true })));
        list.DoubleClick += (_, _) => CopySelected();
        body.Controls.Add(actions);

        void CopySelected()
        {
            if (list.SelectedItem is not ClipboardEntry item) return;
            try
            {
                switch (item.Kind)
                {
                    case "Image":
                        using (var stream = new MemoryStream(Convert.FromBase64String(item.Content)))
                        using (var image = Image.FromStream(stream))
                            Clipboard.SetImage(image);
                        break;
                    case "Files":
                        var paths = new System.Collections.Specialized.StringCollection();
                        paths.AddRange(item.Content.Split('\n'));
                        Clipboard.SetFileDropList(paths);
                        break;
                    default:
                        Clipboard.SetText(item.Content);
                        break;
                }
            }
            catch (Exception ex) when (ex is ExternalException or FormatException or ArgumentException) { }
        }
    }

    void SetReminder()
    {
        using var dialog = new Form
        {
            Text = "Jpixel reminder", StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            ClientSize = new Size(Px(269), Px(96)), BackColor = Ink, ForeColor = TextColor, Font = Font
        };
        var label = new Label { Text = "Remind me in (minutes)", AutoSize = true, Location = new Point(Px(12), Px(12)) };
        var minutes = new NumericUpDown { Minimum = 1, Maximum = 1440, Value = 10, Location = new Point(Px(12), Px(43)), Width = Px(110) };
        var save = Button("Set reminder", () => dialog.DialogResult = DialogResult.OK, true);
        save.Location = new Point(Px(137), Px(38));
        dialog.Controls.AddRange([label, minutes, save]);
        dialog.AcceptButton = save;
        if (dialog.ShowDialog(this) == DialogResult.OK) StartTimer(TimeSpan.FromMinutes((double)minutes.Value), "Reminder");
    }

    void RenderNotifications()
    {
        AddWindowsNotifications();
        body.Controls.Add(new Label { Text = "Jpixel alerts", AutoSize = true, ForeColor = Muted });
        var list = new ListBox { Width = Px(436), Height = Px(126), BackColor = Surface, ForeColor = TextColor };
        if (alerts.Count == 0)
            body.Controls.Add(new Label { Text = "No recent alerts", AutoSize = true, ForeColor = TextColor });
        else
        {
            foreach (var alert in alerts) list.Items.Add($"{alert.At:t}    {alert.Title}");
            body.Controls.Add(list);
            var actions = new FlowLayoutPanel { Width = Px(436), Height = Px(42) };
            actions.Controls.Add(Button("Done", () =>
            {
                if (list.SelectedIndex < 0) return;
                alerts.RemoveAt(list.SelectedIndex);
                RenderPanel();
            }));
            actions.Controls.Add(Button("Snooze 5 min", () =>
            {
                if (list.SelectedIndex < 0 || focusEnd != default) return;
                alerts.RemoveAt(list.SelectedIndex);
                StartTimer(TimeSpan.FromMinutes(5), "Reminder");
                RenderPanel();
            }));
            body.Controls.Add(actions);
            if (focusEnd != default)
                body.Controls.Add(new Label { Text = "Cancel or finish the active timer to snooze an alert.", AutoSize = true, ForeColor = Muted });
        }
    }

    string timerName = "";
    void StartTimer(TimeSpan duration, string name = "Focus")
    {
        timerName = name;
        focusEnd = DateTimeOffset.UtcNow + duration;
        focusTimer.Start();
        UpdateFocus();
    }

    void UpdateFocus()
    {
        var remaining = focusEnd - DateTimeOffset.UtcNow;
        if (focusEnd != default && remaining <= TimeSpan.Zero)
        {
            focusEnd = default;
            focusTimer.Stop();
            var title = timerName == "Focus" ? "Focus session complete" : "Your reminder is due";
            alerts.Insert(0, (title, DateTimeOffset.Now));
            if (alerts.Count > 50) alerts.RemoveAt(50);
            tray.ShowBalloonTip(4500, "Jpixel", title, ToolTipIcon.Info);
            if (expanded && page == "Notifications") RenderPanel();
        }
        if (focusLabel is { IsDisposed: false })
            focusLabel.Text = focusEnd == default ? "No active timer" : $"{timerName}   {remaining:hh\\:mm\\:ss}";
    }
}

