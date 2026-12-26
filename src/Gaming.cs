using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Jpixel;

internal sealed class Hud : Form
{
    readonly Label label = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };

    public Hud()
    {
        Text = "Jpixel Gaming HUD";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(37, 39, 42);
        ForeColor = Color.FromArgb(169, 221, 200);
        Font = new Font("Segoe UI", 10);
        Size = new Size(630, 32);
        Controls.Add(label);
        using var outline = Island.ShellOutline(Width, Height, 1);
        Region = new Region(outline);
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x08000000 | 0x00000020 | 0x00080000 | 0x00000080;
            return parameters;
        }
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x84) { message.Result = -1; return; }
        base.WndProc(ref message);
    }

    public void ShowText(string text)
    {
        if (label.Text != text) label.Text = text;
    }
}

internal sealed class FrameCapture : IDisposable
{
    readonly object gate = new();
    readonly Dictionary<string, (double Total, int Count)> chains = [];
    readonly string helper = Path.Combine(Path.GetTempPath(), "Jpixel", "PresentMon-2.6.1-x64.exe");
    string trace = "";
    Task shutdown = Task.CompletedTask;
    Process? process;

    public FrameCapture() { }

    public void Start(uint pid)
    {
        Stop();
        try
        {
            if (!File.Exists(helper) || !MatchesEmbeddedHelper())
            {
                Directory.CreateDirectory(Path.GetDirectoryName(helper)!);
                using var data = OpenEmbeddedHelper();
                string temporary = helper + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var target = File.Create(temporary)) data.CopyTo(target);
                    File.Move(temporary, helper, true);
                }
                finally { File.Delete(temporary); }
            }
            trace = "Jpixel-" + Guid.NewGuid().ToString("N");
            var info = new ProcessStartInfo(helper,
                $"--process_id {pid} --session_name {trace} --terminate_on_proc_exit --output_stdout --no_console_stats --v1_metrics --no_track_input --no_track_gpu --exclude_dropped")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            };
            lock (gate)
            {
                process = Process.Start(info);
                if (process is null) return;
                int chainColumn = -1, intervalColumn = -1;
                process.OutputDataReceived += (sender, eventArgs) =>
                {
                    if (eventArgs.Data is not string line) return;
                    var fields = line.Split(',');
                    if (intervalColumn < 0)
                    {
                        chainColumn = Array.FindIndex(fields, f => f.Equals("SwapChainAddress", StringComparison.OrdinalIgnoreCase));
                        intervalColumn = Array.FindIndex(fields, f => f.Equals("MsBetweenPresents", StringComparison.OrdinalIgnoreCase));
                        return;
                    }
                    if (chainColumn < 0 || fields.Length <= Math.Max(chainColumn, intervalColumn) ||
                        !double.TryParse(fields[intervalColumn], NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) ||
                        !double.IsFinite(ms) || ms <= 0) return;
                    lock (gate)
                    {
                        if (sender != process) return;
                        var old = chains.GetValueOrDefault(fields[chainColumn]);
                        chains[fields[chainColumn]] = (old.Total + ms, old.Count + 1);
                    }
                };
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Stop(); }
    }

    static Stream OpenEmbeddedHelper() => typeof(FrameCapture).Assembly.GetManifestResourceStream("Jpixel.PresentMon")
        ?? throw new FileNotFoundException("The PresentMon package resource is missing.");

    bool MatchesEmbeddedHelper()
    {
        using var installed = File.OpenRead(helper);
        using var expected = OpenEmbeddedHelper();
        return System.Security.Cryptography.SHA256.HashData(installed)
            .AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(expected));
    }

    public string Read(bool extra)
    {
        lock (gate)
        {
            if (chains.Count == 0) return process is { HasExited: true } ? "FPS unavailable" : "FPS —";
            var frames = chains.Values.MaxBy(c => c.Count);
            chains.Clear();
            if (frames.Count == 0) return "FPS —";
            double average = frames.Total / frames.Count;
            return extra ? $"{1000 / average:F0} FPS    {average:F1} ms" : $"{1000 / average:F0} FPS";
        }
    }

    public void Stop()
    {
        Process? old;
        string oldTrace;
        lock (gate)
        {
            old = process;
            process = null;
            oldTrace = trace;
            trace = "";
            chains.Clear();
        }
        if (old is null) return;
        var previous = shutdown;
        shutdown = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            using (old)
            {
                try
                {
                    if (old.HasExited) return;
                    using var termination = Process.Start(new ProcessStartInfo(helper,
                        $"--session_name {oldTrace} --terminate_existing_session") { UseShellExecute = false, CreateNoWindow = true });
                    termination?.WaitForExit(2500);
                    if (!old.WaitForExit(2500)) old.Kill();
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        });
    }

    public void Dispose()
    {
        Stop();
        shutdown.Wait(TimeSpan.FromSeconds(5));
    }
}

internal static class Native
{
    internal delegate void WinEvent(IntPtr hook, uint evt, IntPtr window, int id, int child, uint thread, uint ms);
    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
    }

    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] internal static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    static long previousTotal, previousIdle;
    internal static void ResetCpu() => previousTotal = previousIdle = 0;
    internal static string CpuUsage()
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user)) return "—";
        long total = kernel + user;
        long delta = total - previousTotal;
        bool initial = previousTotal == 0;
        long idleDelta = idle - previousIdle;
        previousTotal = total;
        previousIdle = idle;
        return initial || delta <= 0 ? "—" : $"{Math.Clamp(100d * (delta - idleDelta) / delta, 0, 100):F0}%";
    }

    internal static string MemoryUsage()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? $"{status.Load}%" : "—";
    }
}


internal sealed class GpuUsage : IDisposable
{
    IntPtr query, counter;
    const uint MoreData = 0x800007D2;
    const uint FormatDouble = 0x00000200;

    [StructLayout(LayoutKind.Sequential)]
    struct Item { public IntPtr Name; public uint Status; public double Value; }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);

    public void Start()
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) return;
        if (PdhAddEnglishCounter(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out counter) != 0)
        {
            Dispose();
            return;
        }
        PdhCollectQueryData(query);
    }

    public string Read()
    {
        if (query == IntPtr.Zero || PdhCollectQueryData(query) != 0) return "—";
        uint size = 0;
        if (PdhGetFormattedCounterArray(counter, FormatDouble, ref size, out _, IntPtr.Zero) != MoreData) return "—";
        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, FormatDouble, ref size, out uint count, buffer) != 0) return "—";
            Dictionary<string, double> engines = [];
            int stride = Marshal.SizeOf<Item>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<Item>(IntPtr.Add(buffer, i * stride));
                string name = Marshal.PtrToStringUni(item.Name) ?? "";
                int engine = name.IndexOf("_luid_", StringComparison.Ordinal);
                if (engine < 0 || item.Status > 1) continue;
                string key = name[engine..];
                engines[key] = engines.GetValueOrDefault(key) + item.Value;
            }
            return engines.Count == 0 ? "—" : $"{Math.Clamp(engines.Values.Max(), 0, 100):F0}%";
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public void Dispose()
    {
        if (query == IntPtr.Zero) return;
        PdhCloseQuery(query);
        query = IntPtr.Zero;
        counter = IntPtr.Zero;
    }
}

