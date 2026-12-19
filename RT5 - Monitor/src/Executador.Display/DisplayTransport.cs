using Executador.Core.Configuration;

namespace Executador.Display;

public sealed record DisplayIndicator(MetricKind Metric, double? Value);

public sealed record DisplayFrame(
    DateTimeOffset CapturedAt,
    DisplayIndicator Cpu,
    DisplayIndicator Gpu);

/// <summary>
/// Contrato para futura integração com o visor. Nenhum protocolo, porta ou transporte
/// é implementado nesta etapa, pois o protocolo do gabinete ainda será investigado.
/// </summary>
public interface IDisplayTransport : IAsyncDisposable
{
    Task SendAsync(DisplayFrame frame, CancellationToken cancellationToken = default);
}
