namespace Jpixel;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.FirstOrDefault() == "--restore-taskbar-on-exit")
        {
            TaskbarDock.RestoreWhenOwnerExits(args);
            return;
        }
        using var mutex = new Mutex(true, "Local\\Jpixel", out bool first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        using var island = new Island();
        using var smokeTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        if (args.Contains("--smoke-test", StringComparer.Ordinal))
        {
            island.Shown += (_, _) => smokeTimer.Start();
            smokeTimer.Tick += (_, _) =>
            {
                smokeTimer.Stop();
                island.Close();
            };
        }
        if (args.Contains("--open", StringComparer.Ordinal))
            island.Shown += (_, _) => island.BeginInvoke(island.OpenPanel);
        Application.Run(island);
    }
}


