using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Jpixel;

internal sealed partial class Island
{
    static readonly Color TextColor = Color.FromArgb(244, 240, 233);
    static readonly Color Muted = Color.FromArgb(186, 181, 175);
    static readonly Color Surface = Color.FromArgb(51, 54, 58);
    readonly System.Windows.Forms.Timer motion = new() { Interval = 15 };
    readonly System.Windows.Forms.Timer pointer = new() { Interval = 50 };
    readonly System.Windows.Forms.Timer playerTimer = new() { Interval = 500 };
    IslandSlider? seek, volume;
    Label? elapsed;
    readonly Stopwatch animation = new();
    readonly Panel deck = new() { Visible = false };
    readonly PictureBox artwork = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Surface };
    readonly ToolTip tips = new();
    double shape, origin;
    bool preview, waitForExit;
    double TargetShape => expanded ? 1 : preview ? .23 : 0;
    long hoverSince;
    readonly Button previous = new(), transport = new(), next = new(), compactMic = new();
    int mediaRevision;
    Button? playButton, micButton;
    string trackTitle = "", trackArtist = "";

    int Px(double value) => (int)Math.Round(value * DeviceDpi / 96d);

    void InitializeAppearance()
    {
        DoubleBuffered = true;
        ForeColor = TextColor;
        Font = new Font("Segoe UI Variable Text", 10);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape && expanded) SetExpanded(false); };
        headline.BackColor = Color.Transparent;
        headline.Text = "";
        headline.AccessibleName = "Open Jpixel";
        headline.Paint += PaintPill;
        foreach (var button in new[] { previous, transport, next, compactMic })
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = Ink;
            button.ForeColor = TextColor;
            Controls.Add(button);
            button.BringToFront();
        }
        previous.Text = "⏮";
        previous.AccessibleName = "Previous track";
        previous.Click += (_, _) => MediaAction(session => session.TrySkipPreviousAsync());
        transport.AccessibleName = "Play or pause";
        transport.Click += (_, _) => MediaAction(session => session.TryTogglePlayPauseAsync());
        next.Text = "⏭";
        next.AccessibleName = "Next track";
        next.Click += (_, _) => MediaAction(session => session.TrySkipNextAsync());
        compactMic.Click += (_, _) => ToggleMic();
        ApplyTheme();
        body.Dock = DockStyle.None;
        body.BackColor = Ink;
        body.FlowDirection = FlowDirection.TopDown;
        body.WrapContents = false;
        body.Padding = new Padding(1, 4, 8, 0);
        deck.Controls.Add(body);
        Controls.Add(deck);
        motion.Tick += (_, _) => Animate();
        pointer.Tick += (_, _) => WatchPointer();
        playerTimer.Tick += (_, _) => RefreshPlayerControls();
        focusTimer.Tick += (_, _) => UpdateFocus();
        DpiChanged += (_, _) => BeginInvoke(new Action(() => { Place(); if (expanded) RenderPanel(); }));
    }

    void ApplyTheme()
    {
        BackColor = deck.BackColor = body.BackColor = Ink;
        previous.BackColor = transport.BackColor = next.BackColor = compactMic.BackColor = Ink;
        hud.BackColor = Ink;
        Invalidate();
    }

    void WatchPointer()
    {
        if (!Visible || activeGame != 0 || expanded) return;
        bool inside = Bounds.Contains(Cursor.Position);
        if (!inside)
        {
            waitForExit = false;
            hoverSince = 0;
            if (preview) { preview = false; StartMotion(); }
            return;
        }
        if (!settings.HoverToOpen || preview || waitForExit) return;
        if (hoverSince == 0) hoverSince = Environment.TickCount64;
        if (Environment.TickCount64 - hoverSince < 160) return;
        preview = true;
        StartMotion();
    }

    void SetExpanded(bool open)
    {
        if (activeGame != 0 || expanded == open) return;
        expanded = open;
        preview = false;
        waitForExit = !open;
        hoverSince = 0;
        if (open)
        {
            RenderPanel();
            Activate();
        }
        else
        {
            mixerTimer.Stop();
            ReleaseMixer();
        }
        StartMotion();
    }

    void StartMotion()
    {
        playerTimer.Stop();
        origin = shape;
        deck.Visible = false;
        if (settings.ReduceMotion || !SystemInformation.IsMenuAnimationEnabled) Place();
        else
        {
            animation.Restart();
            motion.Start();
        }
    }

    void Place()
    {
        motion.Stop();
        shape = TargetShape;
        LayoutShell();
        deck.Visible = expanded;
        playerTimer.Enabled = expanded && page == "Media";
    }

    void Animate()
    {
        double duration = expanded ? 300 : preview ? 190 : 220;
        double t = animation.Elapsed.TotalMilliseconds / duration;
        if (t >= 1) { Place(); return; }
        shape = origin + (TargetShape - origin) * (1 - Math.Pow(1 - t, 3));
        LayoutShell();
    }

    void LayoutShell()
    {
        var screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == settings.Monitor) ?? Screen.PrimaryScreen!;
        int w = Math.Min(screen.WorkingArea.Width, Px(shape <= .23
            ? 258 + shape / .23 * 102 : 360 + (shape - .23) / .77 * 306));
        int openHeight = page == "Media" ? 238 : 322;
        int h = Math.Min(screen.WorkingArea.Height, Px(42 + Math.Max(0, shape - .23) / .77 * (openHeight - 42)));
        SetBounds(screen.WorkingArea.Left + (screen.WorkingArea.Width - w) / 2, screen.WorkingArea.Top, w, h);
        using var outline = ShellOutline(w, h, Px(1));
        var old = Region;
        Region = new Region(outline);
        old?.Dispose();

        bool compact = shape < .5;
        bool wide = shape >= .20;
        int buttonWidth = Px(32);
        int right = w - Px(22);
        foreach (var button in new[] { compactMic, next, transport, previous })
        {
            button.Visible = compact && (wide || button == transport || button == compactMic);
            if (!button.Visible) continue;
            right -= buttonWidth;
            button.SetBounds(right, Px(5), buttonWidth, Px(30));
        }
        headline.Visible = compact;
        headline.SetBounds(Px(20), 0, Math.Max(1, right - Px(22)), Px(42));

        int fullWidth = Math.Min(screen.WorkingArea.Width, Px(666));
        deck.SetBounds((w - fullWidth) / 2 + Px(29), Px(6), fullWidth - Px(58),
            Math.Min(screen.WorkingArea.Height, Px(openHeight)) - Px(16));
        body.SetBounds(0, Px(54), deck.Width, Math.Max(1, deck.Height - Px(54)));
        Invalidate();
    }

    internal static GraphicsPath ShellOutline(int width, int height, int unit)
    {
        int inset = Math.Min(unit * 18, width / 6);
        int corner = Math.Min(unit * 16, height / 2);
        int shoulder = Math.Min(unit * 16, height / 3);
        var path = new GraphicsPath();
        path.StartFigure();
        path.AddLine(0, 0, width, 0);
        path.AddBezier(width, 0, width - inset / 2, shoulder, width - inset, shoulder, width - inset, shoulder * 2);
        path.AddLine(width - inset, shoulder * 2, width - inset, height - corner);
        path.AddBezier(width - inset, height - corner, width - inset, height, width - inset, height, width - inset - corner, height);
        path.AddLine(width - inset - corner, height, inset + corner, height);
        path.AddBezier(inset + corner, height, inset, height, inset, height, inset, height - corner);
        path.AddLine(inset, height - corner, inset, shoulder * 2);
        path.AddBezier(inset, shoulder * 2, inset, shoulder, inset / 2, shoulder, 0, 0);
        path.CloseFigure();
        return path;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var edge = new Pen(Surface);
        using var outline = ShellOutline(Width - 1, Height - 1, Px(1));
        e.Graphics.DrawPath(edge, outline);
    }

    void PaintPill(object? sender, PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var cover = new Rectangle(Px(4), Px(7), Px(28), Px(28));
        if (artwork.Image is { } image) e.Graphics.DrawImage(image, cover);
        else
        {
            using var fill = new SolidBrush(Surface);
            e.Graphics.FillRectangle(fill, cover);
            TextRenderer.DrawText(e.Graphics, "♪", Font, cover, Accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        string title = trackTitle.Length != 0 ? trackTitle : "Jpixel";
        TextRenderer.DrawText(e.Graphics, title, Font,
            new Rectangle(Px(39), 0, Math.Max(1, headline.Width - Px(39)), headline.Height),
            TextColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    void BuildDeck()
    {
        foreach (Control control in deck.Controls.Cast<Control>().Where(c => c != body).ToArray())
            control.Dispose();

        var name = new Label
        {
            Text = "Jpixel", Font = new Font("Segoe UI Semibold", 17), ForeColor = TextColor,
            AutoSize = true, Location = new Point(Px(4), Px(3))
        };
        deck.Controls.Add(name);
        var close = Button("×", () => SetExpanded(false));
        close.AutoSize = false;
        close.Bounds = new Rectangle(deck.Width - Px(34), Px(6), Px(30), Px(30));
        close.BackColor = Ink;
        RoundControl(close, Px(9));
        close.AccessibleName = "Collapse island";
        deck.Controls.Add(close);

        (string Name, string Page)[] tabs =
            [("Now", "Media"), ("Tools", "Tools"), ("Files", "Shelf"), ("Apps", "Apps"), ("Settings", "Settings")];
        int width = Math.Max(Px(46), Math.Min(Px(91), (deck.Width - Px(136)) / tabs.Length));
        for (int i = 0; i < tabs.Length; i++)
        {
            var tab = tabs[i];
            bool selected = tab.Page == page ||
                (tab.Page == "Tools" && page is "Controls" or "Widgets" or "Notifications" or "Web" or "Codex" or "News") ||
                (tab.Page == "Media" && page == "Mixer");
            var button = Button(tab.Name, () => { page = tab.Page; RenderPanel(); }, selected);
            button.AutoSize = false;
            button.Bounds = new Rectangle(Px(94) + i * width, Px(6), width - Px(4), Px(30));
            button.BackColor = selected ? Accent : Ink;
            RoundControl(button, Px(9));
            deck.Controls.Add(button);
        }
        deck.Controls.Add(new Panel { BackColor = Surface, Bounds = new Rectangle(0, Px(45), deck.Width, 1) });
    }

    void RenderPlayer()
    {
        int width = Math.Max(Px(390), deck.Width - Px(10));
        int split = width * 61 / 100;
        var card = new Panel { Width = width, Height = Px(166), BackColor = Ink };
        artwork.Bounds = new Rectangle(Px(2), Px(10), Px(76), Px(76));
        RoundControl(artwork, Px(10));
        artwork.Paint -= PaintArtworkPlaceholder;
        artwork.Paint += PaintArtworkPlaceholder;
        card.Controls.Add(artwork);
        track.SetBounds(Px(90), Px(12), split - Px(99), Px(46));
        track.Font = new Font("Segoe UI Semibold", 11);
        track.AutoEllipsis = true;
        card.Controls.Add(track);

        elapsed = new Label { Bounds = new Rectangle(Px(90), Px(82), split - Px(100), Px(22)), ForeColor = Muted };
        seek = Slider("Playback position", new Rectangle(Px(85), Px(57), split - Px(95), Px(26)));
        seek.Scroll += (_, _) =>
        {
            var position = current?.GetTimelineProperties();
            if (position is null) return;
            var ticks = position.MinSeekTime.Ticks + (long)((position.MaxSeekTime - position.MinSeekTime).Ticks * seek.Value / 1000d);
            MediaAction(session => session.TryChangePlaybackPositionAsync(ticks));
        };
        card.Controls.Add(elapsed);
        AddTransport("⏮", "Previous track", 90, () => MediaAction(session => session.TrySkipPreviousAsync()));
        playButton = AddTransport("▶", "Play or pause", 147, () => MediaAction(session => session.TryTogglePlayPauseAsync()), true);
        AddTransport("⏭", "Next track", 204, () => MediaAction(session => session.TrySkipNextAsync()));

        card.Controls.Add(new Panel { BackColor = Surface, Bounds = new Rectangle(split, Px(8), 1, Px(149)) });
        int x = split + Px(14);
        int right = width - x - Px(6);
        card.Controls.Add(new Label { Text = "Volume", Bounds = new Rectangle(x, Px(10), right, Px(24)) });
        volume = Slider("System volume", new Rectangle(x - Px(4), Px(35), right, Px(26)));
        volume.Scroll += (_, _) =>
        {
            try { if (output is not null) output.AudioEndpointVolume.MasterVolumeLevelScalar = volume.Value / 1000f; }
            catch (System.Runtime.InteropServices.COMException) { }
        };
        micButton = Button(micStatus, ToggleMic);
        micButton.AccessibleName = "Toggle microphone mute";
        micButton.Location = new Point(x, Px(76));
        card.Controls.Add(micButton);
        var mixer = Button("App mixer", () => { page = "Mixer"; RenderPanel(); });
        mixer.Location = new Point(x, Px(122));
        card.Controls.Add(mixer);
        body.Controls.Add(card);
        UpdatePlayer();
        RefreshPlayerControls();
        playerTimer.Enabled = Visible && !motion.Enabled;
        StartMedia();

        IslandSlider Slider(string name, Rectangle bounds)
        {
            var slider = new IslandSlider { AccessibleName = name, Bounds = bounds, BackColor = Ink };

            card.Controls.Add(slider);
            return slider;
        }

        Button AddTransport(string icon, string label, int x, Action action, bool selected = false)
        {
            var button = Button(icon, action, selected);
            button.Font = new Font("Segoe UI Symbol", 12);
            button.AutoSize = false;
            button.Bounds = new Rectangle(Px(x), Px(109), Px(44), Px(38));
            RoundControl(button, Px(12));
            button.AccessibleName = label;
            tips.SetToolTip(button, label);
            card.Controls.Add(button);
            return button;
        }
    }

    static void RoundControl(Control control, int radius)
    {
        int size = Math.Min(radius * 2, Math.Min(control.Width, control.Height));
        if (size < 2) return;
        using var outline = new GraphicsPath();
        outline.AddArc(0, 0, size, size, 180, 90);
        outline.AddArc(control.Width - size, 0, size, size, 270, 90);
        outline.AddArc(control.Width - size, control.Height - size, size, size, 0, 90);
        outline.AddArc(0, control.Height - size, size, size, 90, 90);
        outline.CloseFigure();
        var previousRegion = control.Region;
        control.Region = new Region(outline);
        previousRegion?.Dispose();
    }

    sealed class IslandSlider : TrackBar
    {
        internal IslandSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            TickStyle = TickStyle.None;
            AutoSize = false;
            Maximum = 1000;
            SmallChange = 10;
            LargeChange = 100;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var nativeThumb = GetThumb();
            int margin = Math.Max(8, nativeThumb.Width / 2);
            int center = Height / 2;
            int right = Width - margin;
            int x = margin + (int)((right - margin) * Value / (double)Maximum);
            using var line = new Pen(Surface, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            e.Graphics.DrawLine(line, margin, center, right, center);
            line.Color = Enabled ? Accent : Muted;
            e.Graphics.DrawLine(line, margin, center, x, center);
            using var thumb = new SolidBrush(line.Color);
            e.Graphics.FillEllipse(thumb, x - 4, center - 4, 8, 8);
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle, TextColor, BackColor);
        }

        protected override void OnValueChanged(EventArgs e) { base.OnValueChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        Rectangle GetThumb()
        {
            var rectangle = new SliderRect();
            SendMessage(Handle, 0x0419, IntPtr.Zero, ref rectangle);
            return Rectangle.FromLTRB(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom);
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct SliderRect { internal int Left, Top, Right, Bottom; }

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
        static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, ref SliderRect rectangle);
    }

    void PaintArtworkPlaceholder(object? sender, PaintEventArgs e)
    {
        if (artwork.Image is not null) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(Surface);
        e.Graphics.FillRectangle(fill, artwork.ClientRectangle);
        TextRenderer.DrawText(e.Graphics, "♪", Font, artwork.ClientRectangle, Accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    void RefreshPlayerControls()
    {
        if (volume is not { IsDisposed: false } || seek is not { IsDisposed: false } || elapsed is not { IsDisposed: false }) return;
        try
        {
            output ??= audio.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
            if (Control.MouseButtons == MouseButtons.None)
                volume.Value = Math.Clamp((int)(output.AudioEndpointVolume.MasterVolumeLevelScalar * 1000), 0, 1000);
            volume.Enabled = true;
        }
        catch (System.Runtime.InteropServices.COMException) { volume.Enabled = false; }

        try
        {
            var timeline = current?.GetTimelineProperties();
            var controls = current?.GetPlaybackInfo()?.Controls;
            seek.Enabled = controls?.IsPlaybackPositionEnabled == true && timeline is not null && timeline.MaxSeekTime > timeline.MinSeekTime;
            if (timeline is null || timeline.EndTime <= timeline.StartTime) { elapsed.Text = ""; seek.Value = 0; return; }
            var position = timeline.Position;
            if (playback == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                position += DateTimeOffset.UtcNow - timeline.LastUpdatedTime;
            position = TimeSpan.FromTicks(Math.Clamp(position.Ticks, timeline.StartTime.Ticks, timeline.EndTime.Ticks));
            elapsed.Text = $"{Format(position - timeline.StartTime)} / {Format(timeline.EndTime - timeline.StartTime)}";
            if (Control.MouseButtons == MouseButtons.None)
            {
                var range = timeline.MaxSeekTime - timeline.MinSeekTime;
                seek.Value = range > TimeSpan.Zero
                    ? Math.Clamp((int)((position - timeline.MinSeekTime).Ticks * 1000d / range.Ticks), 0, 1000)
                    : 0;
            }
        }
        catch (System.Runtime.InteropServices.COMException) { seek.Enabled = false; elapsed.Text = ""; }

        static string Format(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }

    void UpdatePlayer()
    {
        track.Text = trackTitle.Length == 0 ? "Nothing playing\r\nPlay something in a media app." :
            trackTitle + (trackArtist.Length == 0 ? "" : "\r\n" + trackArtist);
        if (playButton is { IsDisposed: false })
            playButton.Text = playback == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ? "Ⅱ" : "▶";
        transport.Text = playback == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ? "Ⅱ" : "▶";
        transport.Enabled = current is not null;
        previous.Enabled = next.Enabled = transport.Enabled;
        compactMic.Text = micStatus == "Mic muted" ? "⊘" : "♩";
        compactMic.AccessibleName = micStatus + ". Toggle microphone mute";
        compactMic.ForeColor = micStatus == "Mic muted" ? Accent : TextColor;
        compactMic.Enabled = micStatus != "Mic unavailable";
        if (micButton is { IsDisposed: false })
        {
            micButton.Text = micStatus;
            micButton.BackColor = micStatus == "Mic muted" ? Accent : Surface;
            micButton.ForeColor = micStatus == "Mic muted" ? Ink : TextColor;
            micButton.Enabled = compactMic.Enabled;
        }
        headline.Invalidate();
    }
}



