using System.Diagnostics;
using System.Text.Json;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Jpixel;

internal sealed partial class Island
{
    void RenderCodex()
    {
        var list = IntegrationList();
        body.Controls.Add(Button("Refresh Codex threads", () => RefreshCodex(list)));
        body.Controls.Add(list);
        RefreshCodex(list);
    }

    async void RefreshCodex(ListBox list)
    {
        list.Items.Clear();
        list.Items.Add("Reading recent local threads…");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var server = new Process
        {
            StartInfo = new ProcessStartInfo("codex.exe", "app-server")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            }
        };
        bool started = false;
        try
        {
            started = server.Start();
            if (!started) throw new InvalidOperationException();
            _ = server.StandardError.ReadToEndAsync(deadline.Token);
            await server.StandardInput.WriteLineAsync("""{"id":1,"method":"initialize","params":{"clientInfo":{"name":"jpixel","version":"1.0.0"}}}""");
            using var handshake = await ReadResponse(1);
            await server.StandardInput.WriteLineAsync("""{"method":"initialized"}""");
            await server.StandardInput.WriteLineAsync("""{"id":2,"method":"thread/list","params":{"limit":15,"sortKey":"updated_at","useStateDbOnly":true}}""");
            using var response = await ReadResponse(2);
            var threads = response.RootElement.GetProperty("result").GetProperty("data").EnumerateArray()
                .Select(thread =>
                {
                    var name = thread.TryGetProperty("name", out var title) ? title.GetString() : null;
                    var folder = thread.TryGetProperty("cwd", out var cwd) ? Path.GetFileName(cwd.GetString()) : null;
                    return name ?? folder ?? "Untitled thread";
                }).ToArray();
            if (list.IsDisposed) return;
            list.Items.Clear();
            list.Items.AddRange(threads.Length == 0 ? ["No local threads found."] : threads);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or
            IOException or OperationCanceledException or JsonException or KeyNotFoundException)
        {
            if (!list.IsDisposed) { list.Items.Clear(); list.Items.Add("Could not read Codex threads. Check that the Codex CLI is installed."); }
        }
        finally
        {
            if (started && !server.HasExited)
            {
                try { server.Kill(); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }

        async Task<JsonDocument> ReadResponse(int id)
        {
            while (await server.StandardOutput.ReadLineAsync(deadline.Token) is { } line)
            {
                var response = JsonDocument.Parse(line);
                if (response.RootElement.TryGetProperty("id", out var number) &&
                    number.ValueKind == JsonValueKind.Number && number.GetInt32() == id)
                    return response;
                response.Dispose();
            }
            throw new IOException("Codex closed the connection.");
        }
    }

    ListBox IntegrationList() => new()
    {
        Width = Px(530), Height = Px(125), BackColor = Surface, ForeColor = TextColor, HorizontalScrollbar = true
    };

    void AddWindowsNotifications()
    {
        var list = IntegrationList();
        body.Controls.Add(Button("Allow or refresh Windows notifications", () => ReadWindowsNotifications(list)));
        body.Controls.Add(list);
        list.Items.Add("Grant Windows access to read notifications from other apps.");
    }

    async void ReadWindowsNotifications(ListBox list)
    {
        string[] rows;
        try
        {
            var listener = UserNotificationListener.Current;
            var access = listener.GetAccessStatus();
            if (access == UserNotificationListenerAccessStatus.Unspecified)
                access = await listener.RequestAccessAsync();
            if (access != UserNotificationListenerAccessStatus.Allowed)
                rows = ["Windows hasn’t granted Jpixel notification access."];
            else
            {
                var items = await listener.GetNotificationsAsync(NotificationKinds.Toast);
                rows = items.OrderByDescending(item => item.CreationTime).Take(30).Select(item =>
                {
                    var binding = item.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
                    var title = binding?.GetTextElements().FirstOrDefault()?.Text;
                    return $"{item.CreationTime.LocalDateTime:t}    {item.AppInfo.DisplayInfo.DisplayName}    {title}";
                }).ToArray();
                if (rows.Length == 0) rows = ["No Windows notifications."];
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            rows = ["Windows notifications require package identity and permission."];
        }
        if (list.IsDisposed) return;
        list.Items.Clear();
        list.Items.AddRange(rows);
    }
}
