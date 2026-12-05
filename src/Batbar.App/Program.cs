using Batbar.Core.Diagnostics;
using Batbar.Taskbar;

namespace Batbar.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Only one batbar at a time.
        using var mutex = new Mutex(true, @"Local\batbar-single-instance", out var isFirst);
        if (!isFirst) return;

        Application.ThreadException += (_, e) => Log.Error("Unhandled UI exception", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        ApplicationConfiguration.Initialize();
        Log.Info($"batbar starting (Windows {Environment.OSVersion.Version})");

        if (TaskbarHostFactory.IsWindows11)
        {
            MessageBox.Show(Loc.T("Windows11NotYet"), "batbar");
            return;
        }

        Application.Run(new BatbarContext());
        Log.Info("batbar stopped");
    }
}
