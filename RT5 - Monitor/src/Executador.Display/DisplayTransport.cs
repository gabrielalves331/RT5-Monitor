using Executador.Core.Configuration;

namespace Executador.Display;

public sealed record DisplayIndicator(MetricKind Metric, double? Value);

public sealed record DisplayFrame(
    DateTimeOffset CapturedAt,
    DisplayIndicator Cpu,
    DisplayIndicator Gpu);

public enum DisplayConnectionStatus
{
    Disconnected,
    Connected,
    Error
}

public sealed record DisplayTransportState(
    DisplayConnectionStatus Status,
    string Message,
    string? DevicePath = null);

/// <summary>
/// Contrato de comunicação com o visor externo 1st Player RT5.
/// </summary>
public interface IDisplayTransport : IAsyncDisposable
{
    DisplayTransportState State { get; }
    event EventHandler<DisplayTransportState>? StateChanged;

    Task SendAsync(DisplayFrame frame, CancellationToken cancellationToken = default);
    Task TurnOffAsync(CancellationToken cancellationToken = default);
    string CaptureDiagnostics();
}
