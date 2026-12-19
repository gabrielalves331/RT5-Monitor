namespace Executador.Core.Monitoring;

public sealed record HardwareDeviceInfo(string Name, string Vendor, string Identifier);

/// <summary>Null em uma métrica significa que o sensor/driver não disponibilizou essa leitura.</summary>
public sealed record ComponentTelemetry(
    HardwareDeviceInfo? Device,
    double? TemperatureCelsius,
    double? UtilizationPercent);

public sealed record HardwareSnapshot(
    DateTimeOffset CapturedAt,
    ComponentTelemetry Cpu,
    ComponentTelemetry Gpu,
    string? StatusMessage = null);

public interface IHardwareMonitor : IDisposable
{
    Task<HardwareSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default);
    Task<string> CaptureDiagnosticsAsync(CancellationToken cancellationToken = default);
}
