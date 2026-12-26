using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using Windows.Media.Control;

namespace Jpixel;

internal sealed class Preferences
{
    public string Monitor { get; set; } = "";
    public string Mic { get; set; } = "";
    public Keys IslandKey { get; set; } = Keys.F9;
    public Keys MicKey { get; set; } = Keys.F10;
    public List<string> Shelf { get; set; } = [];
    public List<string> Pins { get; set; } = [];
    public Dictionary<string, string> Games { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VALORANT-Win64-Shipping"] = "Hide"
    };
    public bool PersistClipboard { get; set; }
    public string NewsFeed { get; set; } = "";
    public string Theme { get; set; } = "Graphite";
    public string HudPosition { get; set; } = "Top right";
    public bool Extra { get; set; }
    public bool HoverToOpen { get; set; } = true;
    public bool ReduceMotion { get; set; }
}

internal sealed partial class Island : Form, IMMNotificationClient
{
    Color Ink => settings.Theme switch
    {
        "Black" => Color.FromArgb(23, 23, 25),
        "Slate" => Color.FromArgb(36, 45, 55),
        _ => Color.FromArgb(37, 39, 42)
    };
    static readonly Color Accent = Color.FromArgb(255, 173, 139);
    static readonly string ConfigPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jpixel", "settings.json");

    readonly Preferences settings;
    readonly MMDeviceEnumerator audio = new();
    readonly Label headline = new() { TextAlign = ContentAlignment.MiddleCenter };
    readonly Label track = new() { AutoSize = false, Width = 376, Height = 34 };
    readonly FlowLayoutPanel body = new() { Dock = DockStyle.Fill, Padding = new(10), AutoScroll = true };
    readonly System.Windows.Forms.Timer hudTimer = new() { Interval = 1000 };
    readonly System.Windows.Forms.Timer mixerTimer = new() { Interval = 1500 };
    readonly ToolStripMenuItem openItem = new("Open island");
    readonly NotifyIcon tray;
    readonly Hud hud = new();
    readonly FrameCapture capture = new();
    readonly GpuUsage gpu = new();
    readonly List<AudioSessionControl> sessions = [];
    List<uint> sessionIds = [];
    MMDevice? microphone;
    MMDevice? output;
    GlobalSystemMediaTransportControlsSessionManager? media;
    bool loadingMedia;
    GlobalSystemMediaTransportControlsSession? current;
    GlobalSystemMediaTransportControlsSessionPlaybackStatus playback;
    Native.WinEvent? gameEvents;
    IntPtr foregroundHook, locationHook;
    bool expanded;
    bool shuttingDown;
    string page = "Media";
    string micStatus = "Mic unavailable";
    uint activeGame;

    public Island()
    {
        settings = LoadPreferences();
        LoadClipboardHistory();
        Text = "Jpixel";
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Ink;
        ForeColor = Accent;
        Font = new Font("Segoe UI", 10);
        Controls.Add(headline);
        headline.Text = "JPIXEL";
        headline.Click += (_, _) => TogglePanel();
        headline.Cursor = Cursors.Hand;
        var menu = new ContextMenuStrip();
        menu.Items.Add(openItem);
        openItem.Click += (_, _) => TogglePanel();
        menu.Items.Add("Settings", null, (_, _) => OpenSettings());
        menu.Items.Add("Toggle taskbar replacement", null, (_, _) => ToggleTaskbar());
        menu.Items.Add("Exit", null, (_, _) => Close());
        tray = new NotifyIcon { Icon = SystemIcons.Application, Text = "Jpixel", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (_, _) => TogglePanel();
        headline.ContextMenuStrip = menu;
        headline.AllowDrop = true;
        headline.DragEnter += AcceptFiles;
        headline.DragDrop += ReceiveFiles;
        hudTimer.Tick += (_, _) => UpdateHud();
        mixerTimer.Tick += (_, _) => RefreshMixer();
        AllowDrop = true;
        DragEnter += AcceptFiles;
        DragDrop += ReceiveFiles;
        InitializeAppearance();
        Place();
    }

    static Preferences LoadPreferences()
    {
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(ConfigPath)) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
            File.WriteAllText(ConfigPath + ".tmp", JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(ConfigPath + ".tmp", ConfigPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Jpixel could not save settings");
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        RegisterKeys();
        NativeTools.AddClipboardFormatListener(Handle);
        audio.RegisterEndpointNotificationCallback(this);
        BindMic();
        gameEvents = (_, evt, window, id, _, _, _) =>
        {
            if (evt == 3 || (id == 0 && window == Native.GetForegroundWindow()))
                Dispatch(CheckGame);
        };
        foregroundHook = Native.SetWinEventHook(3, 3, IntPtr.Zero, gameEvents, 0, 0, 2);
        locationHook = Native.SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, gameEvents, 0, 0, 2);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
        CheckGame();
        pointer.Start();
        StartMedia();
    }

    async void StartMedia()
    {
        if (loadingMedia || media is not null) return;
        loadingMedia = true;
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (shuttingDown) return;
            media = manager;
            media.CurrentSessionChanged += MediaSessionChanged;
            BindMedia();
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            track.Text = "Windows media controls unavailable";
        }
        finally { loadingMedia = false; }
    }

    void Dispatch(Action action)
    {
        if (shuttingDown || !IsHandleCreated) return;
        try { BeginInvoke(() => { if (!shuttingDown) action(); }); }
        catch (InvalidOperationException) { }
    }

    void DisplayChanged(object? sender, EventArgs args) => Dispatch(() => { Place(); CheckGame(); });
    void MediaSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) => Dispatch(BindMedia);
    void MediaChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => Dispatch(UpdateMedia);
    void PlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => Dispatch(UpdateMedia);

    void BindMedia()
    {
        if (current is not null)
        {
            current.MediaPropertiesChanged -= MediaChanged;
            current.PlaybackInfoChanged -= PlaybackChanged;
        }
        current = media?.GetCurrentSession();
        if (current is not null)
        {
            current.MediaPropertiesChanged += MediaChanged;
            current.PlaybackInfoChanged += PlaybackChanged;
        }
        UpdateMedia();
    }

    async void UpdateMedia()
    {
        int revision = ++mediaRevision;
        var session = current;
        try
        {
            var info = session is null ? null : await session.TryGetMediaPropertiesAsync();
            if (shuttingDown || revision != mediaRevision) return;
            playback = session?.GetPlaybackInfo()?.PlaybackStatus ?? default;
            trackTitle = info?.Title ?? "";
            trackArtist = info?.Artist ?? "";
            UpdatePlayer();
            Image? image = null;
            if (info?.Thumbnail is { } thumbnail)
            {
                try
                {
                    using var stream = await thumbnail.OpenReadAsync();
                    using var data = stream.AsStreamForRead();
                    using var decoded = Image.FromStream(data);
                    image = new Bitmap(decoded);
                }
                catch (Exception ex) when (ex is COMException or IOException or ArgumentException) { }
            }
            if (shuttingDown || revision != mediaRevision) { image?.Dispose(); return; }
            var oldImage = artwork.Image;
            artwork.Image = image;
            oldImage?.Dispose();
            headline.Invalidate();
        }
        catch (COMException) { }
    }

    void BindMic()
    {
        if (microphone is not null)
        {
            microphone.AudioEndpointVolume.OnVolumeNotification -= MicChanged;
            microphone.Dispose();
            microphone = null;
        }
        try
        {
            microphone = settings.Mic.Length > 0 ? audio.GetDevice(settings.Mic)
                : audio.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            if (microphone.State == DeviceState.Active)
                microphone.AudioEndpointVolume.OnVolumeNotification += MicChanged;
        }
        catch (COMException) { }
        UpdateHeadline();
    }

    void MicChanged(AudioVolumeNotificationData _) => Dispatch(UpdateHeadline);
    public void OnDeviceStateChanged(string id, DeviceState state) => Dispatch(BindMic);
    public void OnDeviceAdded(string id) => Dispatch(BindMic);
    public void OnDeviceRemoved(string id) => Dispatch(BindMic);
    public void OnPropertyValueChanged(string id, PropertyKey key) { }
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string id)
    {
        if (flow == DataFlow.Capture && role == Role.Communications) Dispatch(BindMic);
        if (flow == DataFlow.Render && role == Role.Multimedia) Dispatch(() => { ReleaseMixer(); if (expanded && page == "Media") RefreshPlayerControls(); else RefreshMixer(); });
    }

    void ToggleMic()
    {
        try
        {
            if (microphone?.State == DeviceState.Active)
                microphone.AudioEndpointVolume.Mute = !microphone.AudioEndpointVolume.Mute;
        }
        catch (COMException) { }
        UpdateHeadline();
    }

    void UpdateHeadline()
    {
        micStatus = "Mic unavailable";
        try
        {
            if (microphone?.State == DeviceState.Active)
                micStatus = microphone.AudioEndpointVolume.Mute ? "Mic muted" : "Mic live";
        }
        catch (COMException) { }
        UpdatePlayer();
    }

    void RegisterKeys()
    {
        Native.UnregisterHotKey(Handle, 1);
        Native.UnregisterHotKey(Handle, 2);
        bool panelKey = Native.RegisterHotKey(Handle, 1, 0x4003, (uint)settings.IslandKey);
        bool micKey = Native.RegisterHotKey(Handle, 2, 0x4003, (uint)settings.MicKey);
        if (!panelKey || !micKey)
            tray.ShowBalloonTip(2500, "Jpixel shortcuts", "A shortcut is already in use. Choose a different key in Settings.", ToolTipIcon.Warning);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312)
        {
            if (m.WParam == 1) TogglePanel();
            if (m.WParam == 2) ToggleMic();
        }
        if (m.Msg == 0x031D && IsHandleCreated) ReadClipboard();
        base.WndProc(ref m);
    }

    void OpenSettings()
    {
        if (activeGame != 0) return;
        page = "Settings";
        if (expanded) RenderPanel();
        SetExpanded(true);
    }

    internal void OpenPanel() => SetExpanded(true);

    void TogglePanel() => SetExpanded(!expanded);
    void Clear(Control panel)
    {
        foreach (Control child in panel.Controls.Cast<Control>().ToArray())
        {
            panel.Controls.Remove(child);
            if (child != track) child.Dispose();
        }
    }

    Button Button(string text, Action click, bool selected = false)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, MinimumSize = new Size(Px(32), Px(31)),
            FlatStyle = FlatStyle.Flat, ForeColor = selected ? Ink : TextColor,
            BackColor = selected ? Accent : Surface, Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = selected ? Color.FromArgb(255, 194, 170) : Color.FromArgb(69, 70, 73);
        button.Click += (_, _) => click();
        return button;
    }

    void RenderPanel()
    {
        mixerTimer.Stop();
        playerTimer.Stop();
        ReleaseMixer();
        track.Parent?.Controls.Remove(track);
        artwork.Parent?.Controls.Remove(artwork);
        Clear(body);
        if (!expanded) return;
        if (!motion.Enabled && Math.Abs(shape - 1) < .001) LayoutShell();
        BuildDeck();

        switch (page)
        {
            case "Media":
                RenderPlayer();
                break;
            case "Mixer":
                RefreshMixer(force: true);
                mixerTimer.Start();
                break;
            case "Shelf":
            case "Apps":
                RenderFiles();
                break;
            case "Tools":
                RenderTools();
                break;
            case "Codex":
                RenderCodex();
                break;
            case "News":
                RenderNews();
                break;
            case "Web":
                RenderWebTools();
                break;
            case "Notifications":
                RenderNotifications();
                break;
            case "Widgets":
                RenderWidgets();
                break;
            case "Controls":
                RenderQuickControls();
                break;
            case "Settings":
                RenderSettings();
                break;
        }
    }
    async void MediaAction(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> action)
    {
        try { if (current is not null) await action(current); }
        catch (COMException) { }
    }

    void ReleaseMixer()
    {
        foreach (var session in sessions) session.Dispose();
        sessions.Clear();
        sessionIds.Clear();
        output?.Dispose();
        output = null;
    }

    void RefreshMixer(bool force = false)
    {
        if (!expanded || page != "Mixer" || activeGame != 0) return;
        var found = new List<AudioSessionControl>();
        try
        {
            output ??= audio.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var available = output.AudioSessionManager.Sessions;
            for (int i = 0; i < available.Count; i++)
            {
                var session = available[i];
                if (session.State == AudioSessionState.AudioSessionStateActive && session.GetProcessID > 0)
                    found.Add(session);
                else
                    session.Dispose();
            }
            var ids = found.Select(s => s.GetProcessID).ToList();
            if (!force && ids.SequenceEqual(sessionIds)) return;
            foreach (Control row in body.Controls.Cast<Control>().ToArray()) row.Dispose();
            foreach (var session in sessions) session.Dispose();
            sessions.Clear();
            sessions.AddRange(found);
            found.Clear();
            sessionIds = ids;
            if (sessions.Count == 0) body.Controls.Add(new Label { Text = "No active app audio", Width = Px(436) });
            foreach (var session in sessions)
            {
                var row = new FlowLayoutPanel { Width = Px(436), Height = 37 };
                string name;
                try { using var process = Process.GetProcessById((int)session.GetProcessID); name = process.ProcessName; }
                catch (ArgumentException) { name = "Audio session"; }
                row.Controls.Add(new Label { Text = name, Width = 130, AutoEllipsis = true });
                var slider = new TrackBar { Minimum = 0, Maximum = 100, Width = 145, AutoSize = false, Height = 28, TickStyle = TickStyle.None };
                slider.Value = Math.Clamp((int)(session.SimpleAudioVolume.Volume * 100), 0, 100);
                slider.Scroll += (_, _) => { try { session.SimpleAudioVolume.Volume = slider.Value / 100f; } catch (COMException) { } };
                var mute = new CheckBox { Text = "Mute", Checked = session.SimpleAudioVolume.Mute, AutoSize = true };
                mute.CheckedChanged += (_, _) => { try { session.SimpleAudioVolume.Mute = mute.Checked; } catch (COMException) { } };
                row.Controls.Add(slider);
                row.Controls.Add(mute);
                body.Controls.Add(row);
            }
        }
        catch (COMException) { }
        finally { foreach (var session in found) session.Dispose(); }
    }

    static void AcceptFiles(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
    }

    void ReceiveFiles(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths)
        {
            var items = expanded && page == "Apps" ? settings.Pins : settings.Shelf;
            foreach (string path in paths)
                if (!items.Contains(path, StringComparer.OrdinalIgnoreCase)) items.Add(path);
            Save();
            if (expanded) RenderPanel();
        }
    }

    void RenderFiles()
    {
        bool shelf = page == "Shelf";
        var items = shelf ? settings.Shelf : settings.Pins;
        var box = new ListBox { Width = Px(436), Height = Px(163), BackColor = Surface, ForeColor = TextColor, BorderStyle = BorderStyle.None, AllowDrop = true, HorizontalScrollbar = true };
        foreach (string path in items)
            box.Items.Add((Path.Exists(path) ? "" : "[Missing] ") + path);
        box.DragEnter += AcceptFiles;
        box.DragDrop += ReceiveFiles;
        Point press = default;
        int dragIndex = -1;
        box.MouseDown += (_, e) => { press = e.Location; dragIndex = box.IndexFromPoint(e.Location); };
        box.MouseMove += (_, e) =>
        {
            if (shelf && e.Button == MouseButtons.Left && dragIndex >= 0 &&
                (Math.Abs(press.X - e.X) > 5 || Math.Abs(press.Y - e.Y) > 5))
            {
                string path = items[dragIndex];
                dragIndex = -1;
                if (Path.Exists(path)) box.DoDragDrop(new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy);
            }
        };
        void Open()
        {
            if (box.SelectedIndex < 0) return;
            string path = items[box.SelectedIndex];
            if (!Path.Exists(path)) { MessageBox.Show(this, "This file or folder has moved or been deleted."); return; }
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception ex) { MessageBox.Show(this, ex.Message); }
        }
        box.DoubleClick += (_, _) => Open();
        body.Controls.Add(box);
        body.Controls.Add(new Label { Text = shelf ? "Drop files here. Drag them out to use them." : "Drop apps, shortcuts, or folders here.", Width = Px(436) });
        var actions = new FlowLayoutPanel { Width = Px(436), Height = Px(42) };
        body.Controls.Add(actions);
        actions.Controls.Add(Button("Open", Open));
        actions.Controls.Add(Button("Remove", () =>
        {
            if (box.SelectedIndex < 0) return;
            items.RemoveAt(box.SelectedIndex);
            Save();
            RenderPanel();
        }));
        actions.Controls.Add(Button(shelf ? "Add files" : "Pin app", () =>
        {
            using var dialog = new OpenFileDialog { Multiselect = true, DereferenceLinks = false };
            if (dialog.ShowDialog() != DialogResult.OK) return;
            foreach (string path in dialog.FileNames)
                if (!items.Contains(path, StringComparer.OrdinalIgnoreCase)) items.Add(path);
            Save();
            RenderPanel();
        }));
        if (shelf) actions.Controls.Add(Button("Send to phone", () =>
        {
            if (box.SelectedIndex >= 0) ShareToPhone(items[box.SelectedIndex]);
        }));
        if (!shelf) actions.Controls.Add(Button("Pin folder", () =>
        {
            using var dialog = new FolderBrowserDialog();
            if (dialog.ShowDialog() != DialogResult.OK || items.Contains(dialog.SelectedPath, StringComparer.OrdinalIgnoreCase)) return;
            items.Add(dialog.SelectedPath);
            Save();
            RenderPanel();
        }));
    }

    void Choice<T>(string label, IEnumerable<T> values, T selected, Action<T> change)
    {
        var row = new FlowLayoutPanel { Width = Px(436), Height = Px(38), BackColor = Surface, WrapContents = false };
        row.Controls.Add(new Label { Text = label, Width = Px(163), Height = Px(29), AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft });
        body.Controls.Add(row);
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = Px(250), FlatStyle = FlatStyle.Flat, BackColor = Ink, ForeColor = TextColor };
        foreach (var value in values) box.Items.Add(value!);
        box.SelectedItem = selected;
        box.SelectedIndexChanged += (_, _) => { if (box.SelectedItem is T value) { change(value); Save(); } };
        row.Controls.Add(box);
    }

    sealed record Device(string Id, string Name)
    {
        public override string ToString() => Name;
    }

    void RenderSettings()
    {
        var hover = new CheckBox { Text = "Show playback controls on hover", Checked = settings.HoverToOpen, AutoSize = true };
        hover.CheckedChanged += (_, _) => { settings.HoverToOpen = hover.Checked; Save(); };
        var reduce = new CheckBox { Text = "Reduce motion", Checked = settings.ReduceMotion, AutoSize = true };
        reduce.CheckedChanged += (_, _) => { settings.ReduceMotion = reduce.Checked; Save(); };
        body.Controls.Add(hover);
        body.Controls.Add(reduce);
        var saveClipboard = new CheckBox { Text = "Keep unpinned clipboard history after exit", Checked = settings.PersistClipboard, AutoSize = true };
        saveClipboard.CheckedChanged += (_, _) =>
        {
            settings.PersistClipboard = saveClipboard.Checked;
            SaveClipboardHistory();
            Save();
        };
        body.Controls.Add(saveClipboard);
        body.Controls.Add(Button(taskbar is null ? "Replace Windows taskbar" : "Restore Windows taskbar", () => { ToggleTaskbar(); RenderPanel(); }));
        string[] monitors = ["Primary monitor", .. Screen.AllScreens.Select(s => s.DeviceName)];
        Choice("Monitor", monitors, settings.Monitor.Length == 0 ? monitors[0] : settings.Monitor,
            value => { settings.Monitor = value == monitors[0] ? "" : value; Place(); });
        var microphones = new List<Device> { new("", "Default communications mic") };
        try
        {
            foreach (var device in audio.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                using (device) microphones.Add(new Device(device.ID, device.FriendlyName));
            }
        }
        catch (COMException) { }
        Device selected = microphones.FirstOrDefault(d => d.Id == settings.Mic) ?? new Device(settings.Mic, "Disconnected microphone");
        if (!microphones.Contains(selected)) microphones.Add(selected);
        Choice("Microphone", microphones, selected, value => { settings.Mic = value.Id; BindMic(); });
        var keys = Enumerable.Range((int)Keys.F1, 12).Select(k => (Keys)k);
        Choice("Open (Ctrl+Alt)", keys, settings.IslandKey, value => { settings.IslandKey = value; RegisterKeys(); });
        Choice("Mute (Ctrl+Alt)", keys, settings.MicKey, value => { settings.MicKey = value; RegisterKeys(); });
        foreach (string game in settings.Games.Keys.ToArray())
            Choice(game, new[] { "Hide", "HUD", "Off" }, settings.Games[game], value => settings.Games[game] = value);
        Choice("Theme", new[] { "Graphite", "Black", "Slate" }, settings.Theme, value =>
        {
            settings.Theme = value;
            ApplyTheme();
            BeginInvoke(RenderPanel);
        });
        Choice("HUD position", new[] { "Top left", "Top center", "Top right" }, settings.HudPosition,
            value => settings.HudPosition = value);
        var more = new CheckBox { Text = "HUD extras (GPU, RAM and frame time)", Checked = settings.Extra, Width = 340 };
        more.CheckedChanged += (_, _) => { settings.Extra = more.Checked; Save(); };
        body.Controls.Add(more);
        body.Controls.Add(Button("Add game executable", () =>
        {
            using var dialog = new OpenFileDialog { Filter = "Windows apps (*.exe)|*.exe" };
            if (dialog.ShowDialog() != DialogResult.OK) return;
            string name = Path.GetFileNameWithoutExtension(dialog.FileName);
            if (settings.Games.TryAdd(name, "Hide")) Save();
            RenderPanel();
        }));
    }

    void CheckGame()
    {
        var window = Native.GetForegroundWindow();
        if (window == Handle || window == hud.Handle) return;
        uint pid = 0;
        string? mode = null;
        var screen = Screen.FromHandle(window);
        var bounds = screen.Bounds;
        if (window != IntPtr.Zero && Native.GetWindowRect(window, out var rect) &&
            rect.Left <= bounds.Left + 2 && rect.Top <= bounds.Top + 2 &&
            rect.Right >= bounds.Right - 2 && rect.Bottom >= bounds.Bottom - 2)
        {
            Native.GetWindowThreadProcessId(window, out pid);
            try
            {
                using var process = Process.GetProcessById((int)pid);
                mode = settings.Games.FirstOrDefault(kv => kv.Key.Equals(process.ProcessName, StringComparison.OrdinalIgnoreCase)).Value;
            }
            catch (ArgumentException) { }
        }
        if (mode is not ("HUD" or "Hide")) pid = 0;
        if (pid == activeGame) return;
        activeGame = pid;
        hudTimer.Stop();
        hud.Hide();
        capture.Stop();
        gpu.Dispose();
        if (pid == 0)
        {
            if (!Visible) { Place(); Show(); RenderPanel(); }
            return;
        }
        mixerTimer.Stop();
        ReleaseMixer();
        playerTimer.Stop();
        Hide();
        if (mode != "HUD") return;
        int hudX = settings.HudPosition switch
        {
            "Top left" => bounds.Left + 12,
            "Top center" => bounds.Left + (bounds.Width - hud.Width) / 2,
            _ => bounds.Right - hud.Width - 12
        };
        hud.Location = new Point(hudX, bounds.Top);
        hud.Show();
        Native.ResetCpu();
        capture.Start(pid);
        if (settings.Extra) gpu.Start();
        UpdateHud();
        hudTimer.Start();
    }

    void UpdateHud()
    {
        string line = $"{capture.Read(settings.Extra)}    CPU {Native.CpuUsage()}    {micStatus}";
        if (settings.Extra) line += $"    GPU {gpu.Read()}    RAM {Native.MemoryUsage()}";
        hud.ShowText(line);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        shuttingDown = true;
        taskbar?.Close();
        foreach (var drawer in drawers.ToArray()) drawer.Close();
        if (sharing is not null) sharing.DataRequested -= SupplySharedFile;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        if (foregroundHook != IntPtr.Zero) Native.UnhookWinEvent(foregroundHook);
        if (locationHook != IntPtr.Zero) Native.UnhookWinEvent(locationHook);
        if (media is not null) media.CurrentSessionChanged -= MediaSessionChanged;
        if (current is not null)
        {
            current.MediaPropertiesChanged -= MediaChanged;
            current.PlaybackInfoChanged -= PlaybackChanged;
        }
        audio.UnregisterEndpointNotificationCallback(this);
        if (microphone is not null)
        {
            microphone.AudioEndpointVolume.OnVolumeNotification -= MicChanged;
            microphone.Dispose();
        }
        ReleaseMixer();
        audio.Dispose();
        capture.Dispose();
        gpu.Dispose();
        focusTimer.Dispose();
        foreach (var widget in pinnedWidgets.Values.ToArray()) widget.Close();
        motion.Dispose();
        playerTimer.Dispose();
        pointer.Dispose();
        tips.Dispose();
        artwork.Image?.Dispose();
        artwork.Dispose();
        track.Dispose();
        mixerTimer.Dispose();
        hudTimer.Dispose();
        tray.Dispose();
        hud.Dispose();
        base.OnFormClosed(e);
    }
}





