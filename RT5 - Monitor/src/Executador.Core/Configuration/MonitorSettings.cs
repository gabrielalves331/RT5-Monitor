namespace Executador.Core.Configuration;

public sealed record IndicatorPreferences
{
    public bool AutomaticSwitching { get; init; }
    public MetricKind FixedMetric { get; init; } = MetricKind.Temperature;
    public double LowThresholdPercent { get; init; } = 30;
    public double HighThresholdPercent { get; init; } = 70;
    public double StableDurationSeconds { get; init; } = 5;

    public SmartSwitchOptions ToSwitchOptions() => new(
        LowThresholdPercent,
        HighThresholdPercent,
        TimeSpan.FromSeconds(StableDurationSeconds));
}

public sealed record MonitorSettings
{
    public IndicatorPreferences Cpu { get; init; } = new();
    public IndicatorPreferences Gpu { get; init; } = new();
    public int PollingIntervalMilliseconds { get; init; } = 1000;
    public bool MinimizeToTray { get; init; } = true;
}

public interface IMonitorSettingsStore
{
    Task<MonitorSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(MonitorSettings settings, CancellationToken cancellationToken = default);
}

public interface IStartupRegistrationService
{
    bool IsSupported { get; }
    bool IsEnabled();
    void SetEnabled(bool enabled);
}
