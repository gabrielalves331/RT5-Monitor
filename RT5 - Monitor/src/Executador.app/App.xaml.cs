using System.Threading;
using System.Windows;
using Executador.App.ViewModels;
using Executador.App.Views;
using Executador.Display;
using Executador.Hardware;
using Executador.Infrastructure;

namespace Executador.App;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Local\RT5Monitor.Executador.App";
    private const string ShowWindowEventName = @"Local\RT5Monitor.Executador.App.ShowWindow";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _showWindowEvent;
    private RegisteredWaitHandle? _showWindowWaitRegistration;
    private bool _ownsSingleInstanceMutex;
    private LibreHardwareMonitorService? _hardwareMonitor;
    private Rt5HidDisplayTransport? _displayTransport;
    private MainWindowViewModel? _viewModel;
    private MainWindow? _mainWindow;
    private TrayIconController? _trayIcon;
    private bool _isShuttingDown;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        _ownsSingleInstanceMutex = createdNew;
        if (!createdNew)
        {
            SignalExistingInstanceToShow();
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown();
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
        _showWindowWaitRegistration = ThreadPool.RegisterWaitForSingleObject(
            _showWindowEvent,
            (_, _) => Dispatcher.BeginInvoke(RestoreMainWindow),
            state: null,
            millisecondsTimeOutInterval: Timeout.Infinite,
            executeOnlyOnce: false);

        var startMinimized = e.Args.Any(arg =>
            arg.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("/minimized", StringComparison.OrdinalIgnoreCase));

        _hardwareMonitor = new LibreHardwareMonitorService();
        _displayTransport = new Rt5HidDisplayTransport();
        _viewModel = new MainWindowViewModel(
            _hardwareMonitor,
            new JsonMonitorSettingsStore(),
            _displayTransport,
            new WindowsTaskSchedulerStartupService());

        _trayIcon = new TrayIconController(
            onOpenRequested: () => Dispatcher.BeginInvoke(RestoreMainWindow),
            onExitRequested: () => Dispatcher.BeginInvoke(RequestExit));

        _trayIcon.UpdateDisplayStatus(_viewModel.IsDisplayConnected, _viewModel.DisplayStatusBadge);
        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(MainWindowViewModel.IsDisplayConnected) or nameof(MainWindowViewModel.DisplayStatusBadge))
            {
                _trayIcon?.UpdateDisplayStatus(_viewModel.IsDisplayConnected, _viewModel.DisplayStatusBadge);
            }
        };

        _mainWindow = new MainWindow
        {
            DataContext = _viewModel
        };
        _mainWindow.StateChanged += OnMainWindowStateChanged;
        _mainWindow.Closed += (_, _) => RequestExit();
        MainWindow = _mainWindow;

        if (startMinimized)
        {
            _mainWindow.ShowInTaskbar = false;
            _mainWindow.WindowState = WindowState.Minimized;
        }
        else
        {
            _mainWindow.Show();
        }

        await _viewModel.InitializeAsync();
    }

    private void OnMainWindowStateChanged(object? sender, EventArgs e)
    {
        if (_mainWindow is null || _viewModel is null || _isShuttingDown)
            return;

        if (_mainWindow.WindowState == WindowState.Minimized && _viewModel.MinimizeToTray)
        {
            _mainWindow.ShowInTaskbar = false;
            _mainWindow.Hide();
            _trayIcon?.ShowMinimizedHintOnce();
        }
    }

    private void RestoreMainWindow()
    {
        if (_mainWindow is null || _isShuttingDown)
            return;

        _mainWindow.ShowInTaskbar = true;
        if (!_mainWindow.IsVisible)
            _mainWindow.Show();

        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;

        _mainWindow.Activate();
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false;
        _mainWindow.Focus();
    }

    private void RequestExit()
    {
        if (_isShuttingDown)
            return;

        _isShuttingDown = true;
        _viewModel?.Dispose();
        if (_mainWindow is not null && _mainWindow.IsLoaded)
            _mainWindow.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _isShuttingDown = true;
        _viewModel?.Dispose();
        _trayIcon?.Dispose();
        _trayIcon = null;

        if (_displayTransport is not null)
        {
            try
            {
                _displayTransport.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(1.5));
            }
            catch
            {
                // Encerramento resiliente caso o dispositivo USB já tenha sido desconectado.
            }

            _displayTransport = null;
        }

        _hardwareMonitor?.Dispose();

        _showWindowWaitRegistration?.Unregister(null);
        _showWindowEvent?.Dispose();

        if (_ownsSingleInstanceMutex)
            _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static void SignalExistingInstanceToShow()
    {
        try
        {
            using var existingEvent = EventWaitHandle.OpenExisting(ShowWindowEventName);
            existingEvent.Set();
        }
        catch
        {
            // Se a instância anterior ainda estiver inicializando ou encerrando, ignora silenciosamente.
        }
    }
}
