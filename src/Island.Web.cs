using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Jpixel;

internal sealed partial class Island
{
    readonly List<Form> drawers = [];

    void RenderWebTools()
    {
        body.Controls.Add(new Label { Text = "Open a page or live chat in a movable drawer", AutoSize = true, ForeColor = Muted });
        var address = new TextBox
        {
            Width = Px(430), PlaceholderText = "https://…", BackColor = Surface, ForeColor = TextColor,
            AccessibleName = "Website address or stream identifier"
        };
        body.Controls.Add(address);
        var actions = new FlowLayoutPanel { Width = Px(530), Height = Px(44) };
        actions.Controls.Add(Button("Open website", () => OpenAddress(address.Text, "Web drawer")));
        actions.Controls.Add(Button("YouTube chat", () =>
        {
            string value = address.Text.Trim();
            if (IsIdentifier(value, 11, 11))
                OpenAddress("https://www.youtube.com/live_chat?is_popout=1&v=" + value, "YouTube live chat");
            else if (Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme == "https" &&
                (url.IdnHost is "youtube.com" or "www.youtube.com") && url.AbsolutePath == "/live_chat")
                OpenAddress(value, "YouTube live chat");
            else
                MessageBox.Show(this, "Enter a YouTube video ID or paste the live chat pop-out URL.");
        }));
        actions.Controls.Add(Button("Kick chat", () =>
        {
            string channel = address.Text.Trim();
            if (!IsIdentifier(channel, 1, 64))
            {
                MessageBox.Show(this, "Enter a Kick channel name.");
                return;
            }
            OpenAddress("https://kick.com/popout/" + channel + "/chat", "Kick live chat");
        }));
        body.Controls.Add(actions);
    }

    static bool IsIdentifier(string value, int minimum, int maximum) =>
        value.Length >= minimum && value.Length <= maximum &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    async void OpenAddress(string address, string title)
    {
        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var url) || url.Scheme != "https")
        {
            MessageBox.Show(this, "Enter an HTTPS address.");
            return;
        }
        var drawer = new Form
        {
            Text = title, FormBorderStyle = FormBorderStyle.SizableToolWindow,
            StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, TopMost = true,
            BackColor = Ink, ForeColor = TextColor, ClientSize = new Size(Px(450), Px(380))
        };
        var area = Screen.FromHandle(Handle).WorkingArea;
        drawer.Location = new Point(Math.Max(area.Left, Math.Min(Left, area.Right - drawer.Width)),
            Math.Max(area.Top, Math.Min(Bottom, area.Bottom - drawer.Height)));
        var status = new Label { Text = "Opening " + url.IdnHost, Dock = DockStyle.Top, AutoSize = false, Height = Px(30) };
        var view = new WebView2 { Dock = DockStyle.Fill };
        drawer.Controls.Add(view);
        drawer.Controls.Add(status);
        drawers.Add(drawer);
        drawer.FormClosed += (_, _) => drawers.Remove(drawer);
        drawer.Show();
        try
        {
            var profile = Path.Combine(Path.GetDirectoryName(ConfigPath)!, "WebView");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
            if (drawer.IsDisposed) return;
            await view.EnsureCoreWebView2Async(environment);
            if (drawer.IsDisposed) return;
            view.CoreWebView2.Settings.AreHostObjectsAllowed = false;
            view.CoreWebView2.Settings.IsWebMessageEnabled = false;
            view.CoreWebView2.NewWindowRequested += (_, args) => args.Handled = true;
            view.CoreWebView2.NavigationStarting += (_, args) =>
            {
                args.Cancel = !Uri.TryCreate(args.Uri, UriKind.Absolute, out var destination) || destination.Scheme != "https";
                if (!args.Cancel) status.Text = destination!.IdnHost;
            };
            view.NavigationCompleted += (_, args) =>
            {
                if (!args.IsSuccess) status.Text = "Page could not load. " + args.WebErrorStatus;
            };
            view.Source = url;
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            if (!drawer.IsDisposed) status.Text = "Microsoft Edge WebView2 could not start.";
        }
    }
}
