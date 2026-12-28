using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using Rf1Launcher.UI.Services;
using Rf1Launcher.UI.ViewModels;

namespace Rf1Launcher.UI;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\Rf1LauncherSingleInstance";
    private const int SwRestore = 9;

    private LauncherContext? _context;
    private Mutex? _singleInstanceMutex;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var isSmokeTest = e.Args.Any(a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));
        var isAdminArg = e.Args.Any(a => string.Equals(a, "--admin", StringComparison.OrdinalIgnoreCase));

        if (!isSmokeTest)
        {
            _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
            if (!createdNew)
            {
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;

                if (!TryActivateExistingInstanceWindow())
                {
                    var loc = LocalizationService.Instance;
                    MessageBox.Show(
                        loc["SingleInstance_AlreadyRunning"],
                        loc["Window_Title"],
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }

                Shutdown(0);
                return;
            }
        }

        try
        {
            _context = new LauncherContext();
            var mainViewModel = new MainViewModel(_context)
            {
                IsAdminMode = isAdminArg || _context.Settings.IsAdminMode
            };
            var mainWindow = new MainWindow { DataContext = mainViewModel };

            if (isSmokeTest)
            {
                var bindingErrors = new List<string>();
                var listener = new BindingErrorTraceListener(bindingErrors);
                PresentationTraceSources.Refresh();
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
                PresentationTraceSources.DataBindingSource.Listeners.Add(listener);

                try
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    mainWindow.ShowInTaskbar = false;
                    mainWindow.WindowStyle = WindowStyle.None;
                    mainWindow.Show();
                    mainWindow.UpdateLayout();
                    await mainViewModel.InitializeAsync();

                    // Verify all 6 views render cleanly in both Turkish and English
                    var originalLang = LocalizationService.Instance.CurrentLanguage;
                    for (var tab = 0; tab < 6; tab++)
                    {
                        mainViewModel.SelectedTabIndex = tab;
                        mainWindow.UpdateLayout();
                    }

                    LocalizationService.Instance.SetLanguage("en");
                    mainWindow.UpdateLayout();
                    LocalizationService.Instance.SetLanguage("tr");
                    mainWindow.UpdateLayout();
                    LocalizationService.Instance.SetLanguage(originalLang);
                    mainWindow.UpdateLayout();

                    mainWindow.Close();
                    _context.Dispose();
                }
                finally
                {
                    PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
                }

                if (bindingErrors.Count > 0)
                {
                    foreach (var err in bindingErrors)
                    {
                        Console.Error.WriteLine($"WPF Binding Error: {err}");
                    }
                    Shutdown(2);
                    return;
                }

                Shutdown(0);
                return;
            }

            MainWindow = mainWindow;
            mainWindow.Show();
            await mainViewModel.InitializeAsync();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Startup failed: {ex}");
            if (isSmokeTest)
            {
                Shutdown(1);
                return;
            }
            MessageBox.Show($"Launcher startup failed:\n{ex.Message}", "Rf1Launcher Error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _context?.Dispose();
        if (_singleInstanceMutex is not null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch
            {
                // Ignore if mutex was not owned on this thread.
            }
            finally
            {
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
            }
        }

        base.OnExit(e);
    }

    private static bool TryActivateExistingInstanceWindow()
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            foreach (var proc in Process.GetProcessesByName(current.ProcessName))
            {
                using (proc)
                {
                    if (proc.Id == current.Id)
                    {
                        continue;
                    }

                    var hwnd = proc.MainWindowHandle;
                    if (hwnd != IntPtr.Zero)
                    {
                        ShowWindow(hwnd, SwRestore);
                        SetForegroundWindow(hwnd);
                        return true;
                    }
                }
            }
        }
        catch
        {
            // Best-effort focus activation.
        }

        return false;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private sealed class BindingErrorTraceListener(List<string> errors) : TraceListener
    {
        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                errors.Add(message);
            }
        }
    }
}
