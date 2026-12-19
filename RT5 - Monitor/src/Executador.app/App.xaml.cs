using System.Windows;
using Executador.App.ViewModels;
using Executador.App.Views;
using Executador.Hardware;
using Executador.Infrastructure;
using System.Threading;

namespace Executador.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\RT5Monitor.Executador.App";
    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;
    private LibreHardwareMonitorService? _hardwareMonitor;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        _ownsSingleInstanceMutex = createdNew;
        if (!createdNew)
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown();
            return;
        }

        _hardwareMonitor = new LibreHardwareMonitorService();
        var viewModel = new MainWindowViewModel(_hardwareMonitor, new JsonMonitorSettingsStore());
        var window = new MainWindow { DataContext = viewModel };
        MainWindow = window;
        window.Closed += (_, _) => viewModel.Dispose();
        window.Show();

        await viewModel.InitializeAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hardwareMonitor?.Dispose();
        if (_ownsSingleInstanceMutex)
            _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
