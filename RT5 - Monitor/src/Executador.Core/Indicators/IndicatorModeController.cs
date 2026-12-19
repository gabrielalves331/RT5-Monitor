namespace Executador.Core.Configuration;

public enum MetricKind
{
    Temperature,
    Performance
}

public sealed record SmartSwitchOptions(
    double LowThresholdPercent = 30,
    double HighThresholdPercent = 70,
    TimeSpan? StableDuration = null)
{
    public TimeSpan EffectiveStableDuration => StableDuration ?? TimeSpan.FromSeconds(5);

    public void Validate()
    {
        if (!double.IsFinite(LowThresholdPercent) || LowThresholdPercent < 0 || LowThresholdPercent > 100)
            throw new ArgumentOutOfRangeException(nameof(LowThresholdPercent));
        if (!double.IsFinite(HighThresholdPercent) || HighThresholdPercent < 0 || HighThresholdPercent > 100)
            throw new ArgumentOutOfRangeException(nameof(HighThresholdPercent));
        if (LowThresholdPercent >= HighThresholdPercent)
            throw new ArgumentException("O limite inferior deve ser menor que o limite superior.");
        if (EffectiveStableDuration < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(StableDuration));
    }
}

/// <summary>Uma instância por componente (CPU ou GPU); não compartilha estado de decisão.</summary>
public sealed class IndicatorModeController
{
    private readonly SmartSwitchOptions _options;
    private MetricKind? _pendingMode;
    private DateTimeOffset? _pendingSince;

    public IndicatorModeController(
        SmartSwitchOptions? options = null,
        MetricKind initialMode = MetricKind.Temperature)
    {
        _options = options ?? new SmartSwitchOptions();
        _options.Validate();
        CurrentMode = initialMode;
    }

    public MetricKind CurrentMode { get; private set; }

    public MetricKind Evaluate(
        bool automaticSwitching,
        MetricKind fixedMode,
        double? utilizationPercent,
        DateTimeOffset now)
    {
        if (!automaticSwitching)
        {
            ResetPending();
            CurrentMode = fixedMode;
            return CurrentMode;
        }

        if (utilizationPercent is not double usage || !double.IsFinite(usage) || usage < 0 || usage > 100)
        {
            ResetPending();
            return CurrentMode;
        }

        MetricKind? target = usage < _options.LowThresholdPercent
            ? MetricKind.Temperature
            : usage > _options.HighThresholdPercent
                ? MetricKind.Performance
                : null;

        if (target is null || target == CurrentMode)
        {
            ResetPending();
            return CurrentMode;
        }

        if (_pendingMode != target)
        {
            _pendingMode = target;
            _pendingSince = now;
        }

        if (now - _pendingSince!.Value >= _options.EffectiveStableDuration)
        {
            CurrentMode = target.Value;
            ResetPending();
        }

        return CurrentMode;
    }

    private void ResetPending()
    {
        _pendingMode = null;
        _pendingSince = null;
    }
}
