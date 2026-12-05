using Batbar.Core.Diagnostics;
using Batbar.Taskbar;

namespace Batbar.App;

internal static class Program
{
    private const string MutexName = @"Local\batbar-single-instance";

    /// <summary>Signaled by "batbar.exe --exit" (used by the installer) to close the running batbar cleanly.</summary>
    internal const string ExitEventName = @"Local\batbar-exit";

    /// <summary>Passed by the updater (and the setup after a silent update) to the new version.</summary>
    internal const string AfterUpdateArg = "--after-update";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Any(a => a.Equals("--exit", StringComparison.OrdinalIgnoreCase)))
            return RequestExitOfRunningInstance();

        // Only one batbar at a time. Right after an update the old version may still be closing: wait for it.
        var afterUpdate = args.Any(a => a.Equals(AfterUpdateArg, StringComparison.OrdinalIgnoreCase));
        using var mutex = new Mutex(false, MutexName);
        bool owned;
        try
        {
            owned = mutex.WaitOne(afterUpdate ? TimeSpan.FromSeconds(20) : TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            owned = true; // the previous batbar ended without releasing it: it is ours now
        }
        if (!owned) return 0;

        Application.ThreadException += (_, e) => Log.Error("Unhandled UI exception", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        ApplicationConfiguration.Initialize();
        Log.Info($"batbar {typeof(Program).Assembly.GetName().Version} starting (Windows {Environment.OSVersion.Version})");

        if (TaskbarHostFactory.IsWindows11)
        {
            MessageBox.Show(Loc.T("Windows11NotYet"), "batbar");
            return 0;
        }

        Application.Run(new BatbarContext(afterUpdate));
        Log.Info("batbar stopped");
        return 0;
    }

    /// <summary>
    /// Asks the running batbar to exit (it gives the taskbar space back) and waits up to 10 s.
    /// Exit code 0 = no batbar running anymore.
    /// </summary>
    private static int RequestExitOfRunningInstance()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(ExitEventName, out var exitEvent)) return 0; // not running
            using (exitEvent) exitEvent.Set();

            for (var i = 0; i < 100; i++)
            {
                if (!Mutex.TryOpenExisting(MutexName, out var m)) return 0;
                m.Dispose();
                Thread.Sleep(100);
            }
            return 1;
        }
        catch
        {
            return 1;
        }
    }
}
