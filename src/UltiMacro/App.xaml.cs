using System.Windows;
using UltiMacro.Branding;
using UltiMacro.Engine;
using UltiMacro.Input;

namespace UltiMacro;

public partial class App : Application
{
    // App-wide singletons.
    public static Store Store { get; } = new();
    public static SoftwareBackend Software { get; } = new();
    public static HidBackend Hid { get; } = new();
    public static MacroRunner Runner { get; } = new();
    public static Recorder Recorder { get; } = new();
    public static HotkeyService Hotkeys { get; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "UltiMacro", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        // One copy at a time: a second one would fight over the global hotkeys and the same data\ files.
        _instance = new Mutex(true, @"Local\UltiMacro.SingleInstance", out _primary);
        if (!_primary)
        {
            MessageBox.Show("UltiMacro is already running. Look for it in the notification area.", "UltiMacro",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        // Explicit until the main window exists; the splash must not count as the main window.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Store.Load();
        base.OnStartup(e);
        SplashWindow.Run(new UltiMacroLogo(), () =>
        {
            var main = new MainWindow();
            MainWindow = main;
            // The running indicator is a second window; closing the main one must still end the app.
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            main.Show();
            main.Activate();
        }, skip: e.Args.Contains("--nosplash", StringComparer.OrdinalIgnoreCase));
    }

    private static Mutex? _instance;
    private static bool _primary;

    protected override void OnExit(ExitEventArgs e)
    {
        if (!_primary) { base.OnExit(e); return; }
        Runner.Stop();
        Recorder.Stop();
        Hotkeys.Clear();
        Hid.Dispose();
        Store.Save();
        base.OnExit(e);
    }
}
