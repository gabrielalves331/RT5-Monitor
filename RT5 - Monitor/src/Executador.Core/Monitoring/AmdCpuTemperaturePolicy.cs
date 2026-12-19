namespace Executador.Core.Monitoring;

public sealed record CpuTemperatureSensorReading(string Name, string SensorType, double? Value);

/// <summary>
/// Normaliza sensores de temperatura AMD CPU conhecidos. A implementação de SMN/PawnIO
/// do LibreHardwareMonitor pode criar Tctl/Tdie com Value=0 quando a leitura falha.
/// </summary>
public static class AmdCpuTemperaturePolicy
{
    private static readonly string[][] NamePriority =
    [
        ["tctl", "tdie"],
        ["cpu package"],
        ["cpu die"],
        ["package"],
        ["tdie"],
        ["tctl"]
    ];

    public static double? SelectTemperature(IEnumerable<CpuTemperatureSensorReading> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);

        var candidates = readings
            .Where(reading => string.Equals(reading.SensorType, "Temperature", StringComparison.OrdinalIgnoreCase))
            .Where(reading => reading.Value is double value && double.IsFinite(value) && value > 0)
            .Where(reading => NamePriority.Any(priority => Matches(reading.Name, priority)))
            .Select(reading => new
            {
                reading.Value,
                Rank = Array.FindIndex(NamePriority, priority => Matches(reading.Name, priority))
            })
            .Where(reading => reading.Rank >= 0)
            .OrderBy(reading => reading.Rank)
            .ToArray();

        return candidates.Length == 0 ? null : candidates[0].Value;
    }

    private static bool Matches(string sensorName, IEnumerable<string> terms) =>
        terms.All(term => sensorName.Contains(term, StringComparison.OrdinalIgnoreCase));
}
