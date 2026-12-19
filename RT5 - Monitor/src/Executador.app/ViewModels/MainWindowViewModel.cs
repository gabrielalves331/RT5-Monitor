using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using Executador.Core.Configuration;
using Executador.Core.Monitoring;
using Executador.Display;

namespace Executador.App.ViewModels;

public sealed record MetricOption(MetricKind Value, string Label);

public sealed class MainWindowViewModel : INotifyPropertyChanged, IDisposable
{
    private static readonly IReadOnlyList<MetricOption> AvailableMetrics =
    [
        new(MetricKind.Temperature, "Temperatura"),
        new(MetricKind.Performance, "Desempenho / utilização")
    ];

    private const int DisplayHeartbeatMilliseconds = 250;

    private readonly IHardwareMonitor _hardwareMonitor;
    private readonly IMonitorSettingsStore _settingsStore;
    private readonly IDisplayTransport? _displayTransport;
    private readonly IStartupRegistrationService? _startupService;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _displayHeartbeatTimer;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private MonitorSettings _settings = new();
    private IndicatorModeController _cpuController = new();
    private IndicatorModeController _gpuController = new();
    private HardwareSnapshot? _latestSnapshot;
    private DisplayFrame? _latestDisplayFrame;
    private DisplayTransportState _displayState;
    private bool _startWithWindows;
    private bool _refreshInProgress;
    private bool _displaySendInProgress;
    private bool _initialized;
    private bool _disposed;

    public MainWindowViewModel(
        IHardwareMonitor hardwareMonitor,
        IMonitorSettingsStore settingsStore,
        IDisplayTransport? displayTransport = null,
        IStartupRegistrationService? startupService = null)
    {
        _hardwareMonitor = hardwareMonitor;
        _settingsStore = settingsStore;
        _displayTransport = displayTransport;
        _startupService = startupService;
        _dispatcher = Dispatcher.CurrentDispatcher;

        _displayState = _displayTransport?.State ?? new DisplayTransportState(
            DisplayConnectionStatus.Disconnected,
            "Transporte do visor RT5 não configurado.");

        if (_displayTransport is not null)
            _displayTransport.StateChanged += OnDisplayStateChanged;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(_settings.PollingIntervalMilliseconds)
        };
        _timer.Tick += async (_, _) => await RefreshAsync();

        _displayHeartbeatTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(DisplayHeartbeatMilliseconds)
        };
        _displayHeartbeatTimer.Tick += async (_, _) => await SendLatestDisplayFrameAsync();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public IReadOnlyList<MetricOption> MetricOptions => AvailableMetrics;

    public string CpuName => _latestSnapshot?.Cpu.Device?.Name ?? "Não identificado";
    public string CpuVendor => _latestSnapshot?.Cpu.Device?.Vendor ?? "Aguardando detecção";
    public string GpuName => _latestSnapshot?.Gpu.Device?.Name ?? "Não identificada";
    public string GpuVendor => _latestSnapshot?.Gpu.Device?.Vendor ?? "Aguardando detecção";
    public string CpuTemperature => FormatTemperature(_latestSnapshot?.Cpu.TemperatureCelsius);
    public string CpuUtilization => FormatPercent(_latestSnapshot?.Cpu.UtilizationPercent);
    public string GpuTemperature => FormatTemperature(_latestSnapshot?.Gpu.TemperatureCelsius);
    public string GpuUtilization => FormatPercent(_latestSnapshot?.Gpu.UtilizationPercent);

    public bool IsDisplayConnected => _displayState.Status == DisplayConnectionStatus.Connected;
    public DisplayConnectionStatus DisplayConnectionStatus => _displayState.Status;
    public string DisplayStatusDetail => _displayState.Message;
    public string DisplayStatusBadge => _displayState.Status switch
    {
        DisplayConnectionStatus.Connected => "VISOR RT5 · CONECTADO",
        DisplayConnectionStatus.Error => "VISOR RT5 · ERRO",
        _ => "VISOR RT5 · NÃO CONECTADO"
    };

    public bool IsStartupRegistrationSupported => _startupService?.IsSupported ?? false;

    public bool MinimizeToTray
    {
        get => _settings.MinimizeToTray;
        set
        {
            if (value == _settings.MinimizeToTray) return;
            _settings = _settings with { MinimizeToTray = value };
            OnPropertyChanged();
            SaveSettingsInBackground();
        }
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (value == _startWithWindows || _startupService is null || !_startupService.IsSupported)
                return;

            try
            {
                _startupService.SetEnabled(value);
                _startWithWindows = value;
                OnPropertyChanged();
                MonitorStatus = value
                    ? "Inicialização automática ativada no Agendador de Tarefas (inicia minimizado na bandeja)."
                    : "Inicialização automática removida do Agendador de Tarefas.";
            }
            catch (Exception ex)
            {
                MonitorStatus = $"Não foi possível alterar a inicialização com o Windows: {ex.Message}";
                OnPropertyChanged();
            }
        }
    }

    private string _cpuIndicator = "Temperatura indisponível";
    public string CpuIndicator { get => _cpuIndicator; private set => SetField(ref _cpuIndicator, value); }
    private string _gpuIndicator = "Temperatura indisponível";
    public string GpuIndicator { get => _gpuIndicator; private set => SetField(ref _gpuIndicator, value); }
    private string _monitorStatus = "Aguardando primeira leitura de sensores.";
    public string MonitorStatus { get => _monitorStatus; private set => SetField(ref _monitorStatus, value); }
    private string _lastUpdated = "Sem leitura";
    public string LastUpdated { get => _lastUpdated; private set => SetField(ref _lastUpdated, value); }

    public bool CpuAutomaticSwitching
    {
        get => _settings.Cpu.AutomaticSwitching;
        set
        {
            if (value == _settings.Cpu.AutomaticSwitching) return;
            _settings = _settings with { Cpu = _settings.Cpu with { AutomaticSwitching = value } };
            OnPropertyChanged();
            SaveSettingsInBackground();
            RefreshIndicators();
        }
    }

    public bool GpuAutomaticSwitching
    {
        get => _settings.Gpu.AutomaticSwitching;
        set
        {
            if (value == _settings.Gpu.AutomaticSwitching) return;
            _settings = _settings with { Gpu = _settings.Gpu with { AutomaticSwitching = value } };
            OnPropertyChanged();
            SaveSettingsInBackground();
            RefreshIndicators();
        }
    }

    public MetricOption CpuFixedMetricOption
    {
        get => AvailableMetrics.First(option => option.Value == _settings.Cpu.FixedMetric);
        set
        {
            if (value is null || value.Value == _settings.Cpu.FixedMetric) return;
            _settings = _settings with { Cpu = _settings.Cpu with { FixedMetric = value.Value } };
            OnPropertyChanged();
            SaveSettingsInBackground();
            RefreshIndicators();
        }
    }

    public MetricOption GpuFixedMetricOption
    {
        get => AvailableMetrics.First(option => option.Value == _settings.Gpu.FixedMetric);
        set
        {
            if (value is null || value.Value == _settings.Gpu.FixedMetric) return;
            _settings = _settings with { Gpu = _settings.Gpu with { FixedMetric = value.Value } };
            OnPropertyChanged();
            SaveSettingsInBackground();
            RefreshIndicators();
        }
    }

    public string CpuRuleDescription => FormatRule(_settings.Cpu);
    public string GpuRuleDescription => FormatRule(_settings.Gpu);

    public async Task InitializeAsync()
    {
        try
        {
            _settings = await _settingsStore.LoadAsync(_shutdown.Token);
            _settings.Cpu.ToSwitchOptions().Validate();
            _settings.Gpu.ToSwitchOptions().Validate();
            if (_settings.PollingIntervalMilliseconds < 100)
                throw new InvalidDataException("Intervalo de coleta inválido nas preferências salvas.");
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _settings = new MonitorSettings();
            MonitorStatus = $"Preferências inválidas; usando padrões seguros. {ex.Message}";
        }

        _startWithWindows = _startupService?.IsEnabled() ?? false;
        _cpuController = new IndicatorModeController(_settings.Cpu.ToSwitchOptions(), _settings.Cpu.FixedMetric);
        _gpuController = new IndicatorModeController(_settings.Gpu.ToSwitchOptions(), _settings.Gpu.FixedMetric);
        _timer.Interval = TimeSpan.FromMilliseconds(_settings.PollingIntervalMilliseconds);
        _initialized = true;
        NotifySettingsChanged();
        await RefreshAsync();
        _timer.Start();
        if (_displayTransport is not null)
            _displayHeartbeatTimer.Start();
    }

    public async Task ExportDiagnosticsAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var report = await _hardwareMonitor.CaptureDiagnosticsAsync(_shutdown.Token);
        if (_displayTransport is not null)
        {
            report = $"{report}{Environment.NewLine}{Environment.NewLine}{_displayTransport.CaptureDiagnostics()}";
        }

        await File.WriteAllTextAsync(path, report, _shutdown.Token);
    }

    private async Task RefreshAsync()
    {
        if (!_initialized || _refreshInProgress || _disposed) return;
        _refreshInProgress = true;
        try
        {
            _latestSnapshot = await _hardwareMonitor.ReadSnapshotAsync(_shutdown.Token);
            NotifyTelemetryChanged();
            LastUpdated = _latestSnapshot.CapturedAt.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);
            MonitorStatus = _latestSnapshot.StatusMessage ?? BuildAvailabilityStatus(_latestSnapshot);
            RefreshIndicators();
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            // Fechamento normal do aplicativo.
        }
        catch (Exception ex)
        {
            _latestSnapshot = null;
            NotifyTelemetryChanged();
            MonitorStatus = $"Falha ao ler sensores; valores indisponíveis. {ex.Message}";
            RefreshIndicators();
        }
        finally
        {
            _refreshInProgress = false;
        }
    }

    private void RefreshIndicators()
    {
        var now = DateTimeOffset.Now;
        var cpuMode = _cpuController.Evaluate(
            _settings.Cpu.AutomaticSwitching,
            _settings.Cpu.FixedMetric,
            _latestSnapshot?.Cpu.UtilizationPercent,
            now);
        var gpuMode = _gpuController.Evaluate(
            _settings.Gpu.AutomaticSwitching,
            _settings.Gpu.FixedMetric,
            _latestSnapshot?.Gpu.UtilizationPercent,
            now);

        CpuIndicator = FormatIndicator(cpuMode, _latestSnapshot?.Cpu);
        GpuIndicator = FormatIndicator(gpuMode, _latestSnapshot?.Gpu);
        OnPropertyChanged(nameof(CpuRuleDescription));
        OnPropertyChanged(nameof(GpuRuleDescription));

        _latestDisplayFrame = new DisplayFrame(
            now,
            new DisplayIndicator(cpuMode, SelectMetricValue(cpuMode, _latestSnapshot?.Cpu)),
            new DisplayIndicator(gpuMode, SelectMetricValue(gpuMode, _latestSnapshot?.Gpu)));

        _ = SendLatestDisplayFrameAsync();
    }

    private async Task SendLatestDisplayFrameAsync()
    {
        if (_displayTransport is null || _latestDisplayFrame is null || _displaySendInProgress || _disposed)
            return;

        _displaySendInProgress = true;
        try
        {
            await _displayTransport.SendAsync(_latestDisplayFrame, _shutdown.Token);
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            // Fechamento normal do aplicativo.
        }
        catch (Exception ex)
        {
            ApplyDisplayState(new DisplayTransportState(
                DisplayConnectionStatus.Error,
                $"Falha ao enviar para o visor RT5: {ex.Message}"));
        }
        finally
        {
            _displaySendInProgress = false;
        }
    }

    private void OnDisplayStateChanged(object? sender, DisplayTransportState nextState)
    {
        if (_disposed)
            return;

        if (_dispatcher.CheckAccess())
            ApplyDisplayState(nextState);
        else
            _dispatcher.BeginInvoke(() => ApplyDisplayState(nextState));
    }

    private void ApplyDisplayState(DisplayTransportState nextState)
    {
        if (_displayState == nextState)
            return;

        _displayState = nextState;
        OnPropertyChanged(nameof(IsDisplayConnected));
        OnPropertyChanged(nameof(DisplayConnectionStatus));
        OnPropertyChanged(nameof(DisplayStatusBadge));
        OnPropertyChanged(nameof(DisplayStatusDetail));
    }

    private static double? SelectMetricValue(MetricKind metric, ComponentTelemetry? telemetry) =>
        metric == MetricKind.Temperature
            ? telemetry?.TemperatureCelsius
            : telemetry?.UtilizationPercent;

    private void SaveSettingsInBackground() => _ = SaveSettingsAsync();

    private async Task SaveSettingsAsync()
    {
        try
        {
            await _saveGate.WaitAsync(_shutdown.Token);
            try
            {
                await _settingsStore.SaveAsync(_settings, _shutdown.Token);
            }
            finally
            {
                _saveGate.Release();
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            MonitorStatus = $"Não foi possível salvar as preferências: {ex.Message}";
        }
    }

    private void NotifySettingsChanged()
    {
        OnPropertyChanged(nameof(CpuAutomaticSwitching));
        OnPropertyChanged(nameof(GpuAutomaticSwitching));
        OnPropertyChanged(nameof(CpuFixedMetricOption));
        OnPropertyChanged(nameof(GpuFixedMetricOption));
        OnPropertyChanged(nameof(CpuRuleDescription));
        OnPropertyChanged(nameof(GpuRuleDescription));
        OnPropertyChanged(nameof(MinimizeToTray));
        OnPropertyChanged(nameof(StartWithWindows));
    }

    private void NotifyTelemetryChanged()
    {
        OnPropertyChanged(nameof(CpuName));
        OnPropertyChanged(nameof(CpuVendor));
        OnPropertyChanged(nameof(GpuName));
        OnPropertyChanged(nameof(GpuVendor));
        OnPropertyChanged(nameof(CpuTemperature));
        OnPropertyChanged(nameof(CpuUtilization));
        OnPropertyChanged(nameof(GpuTemperature));
        OnPropertyChanged(nameof(GpuUtilization));
    }

    private static string BuildAvailabilityStatus(HardwareSnapshot snapshot)
    {
        var unavailable = new List<string>();
        if (snapshot.Cpu.Device is null) unavailable.Add("CPU não identificada");
        else if (snapshot.Cpu.TemperatureCelsius is null || snapshot.Cpu.UtilizationPercent is null) unavailable.Add("sensores de CPU indisponíveis");
        if (snapshot.Gpu.Device is null) unavailable.Add("GPU não identificada");
        else if (snapshot.Gpu.TemperatureCelsius is null || snapshot.Gpu.UtilizationPercent is null) unavailable.Add("sensores de GPU indisponíveis");
        return unavailable.Count == 0
            ? "Hardware identificado; telemetria recebida do provedor de sensores."
            : string.Join(" · ", unavailable) + ". Verifique suporte do hardware, driver e permissões.";
    }

    private static string FormatIndicator(MetricKind metric, ComponentTelemetry? telemetry)
    {
        if (metric == MetricKind.Temperature)
            return telemetry?.TemperatureCelsius is double temperature
                ? $"Temperatura  ·  {temperature.ToString("0.0", CultureInfo.CurrentCulture)} °C"
                : "Temperatura indisponível";

        return telemetry?.UtilizationPercent is double utilization
            ? $"Desempenho  ·  {utilization.ToString("0", CultureInfo.CurrentCulture)}%"
            : "Desempenho indisponível";
    }

    private static string FormatTemperature(double? value) => value is double number
        ? $"{number.ToString("0.0", CultureInfo.CurrentCulture)} °C"
        : "Indisponível";

    private static string FormatPercent(double? value) => value is double number
        ? $"{number.ToString("0", CultureInfo.CurrentCulture)}%"
        : "Indisponível";

    private static string FormatRule(IndicatorPreferences settings) => settings.AutomaticSwitching
        ? $"Abaixo de {settings.LowThresholdPercent:0}%: temperatura · acima de {settings.HighThresholdPercent:0}%: desempenho · estável por {settings.StableDurationSeconds:0.#} s"
        : "Modo fixo; a alternância automática está desativada.";

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _displayHeartbeatTimer.Stop();
        if (_displayTransport is not null)
            _displayTransport.StateChanged -= OnDisplayStateChanged;
        _shutdown.Cancel();
    }
}
