using Executador.Core.Monitoring;
using LibreHardwareMonitor.Hardware;

namespace Executador.Hardware;

public interface IHardwareAdapter
{
    bool Supports(IHardware hardware);
    ComponentTelemetry Read(IHardware hardware);
}

public sealed class AmdHardwareAdapter : HardwareSensorAdapter
{
    public override bool Supports(IHardware hardware) =>
        hardware.HardwareType == HardwareType.GpuAmd ||
        (hardware.HardwareType == HardwareType.Cpu && ContainsVendorName(hardware.Name, "AMD", "Ryzen", "Threadripper", "EPYC"));
    protected override string Vendor => "AMD";
}

public sealed class NvidiaHardwareAdapter : HardwareSensorAdapter
{
    public override bool Supports(IHardware hardware) => hardware.HardwareType == HardwareType.GpuNvidia;
    protected override string Vendor => "NVIDIA";
}

public sealed class IntelHardwareAdapter : HardwareSensorAdapter
{
    public override bool Supports(IHardware hardware) =>
        hardware.HardwareType == HardwareType.GpuIntel ||
        (hardware.HardwareType == HardwareType.Cpu && ContainsVendorName(hardware.Name, "Intel", "Xeon", "Pentium", "Celeron", "Atom"));
    protected override string Vendor => "Intel";
}

public abstract class HardwareSensorAdapter : IHardwareAdapter
{
    protected abstract string Vendor { get; }
    public abstract bool Supports(IHardware hardware);

    public ComponentTelemetry Read(IHardware hardware)
    {
        UpdateTree(hardware);
        var sensors = EnumerateSensors(hardware).ToArray();
        var isCpu = hardware.HardwareType == HardwareType.Cpu;
        var temperature = ReadTemperature(sensors, isCpu);
        var utilization = ReadUtilization(sensors, isCpu);
        var identifier = hardware.Identifier?.ToString() ?? string.Empty;
        var device = new HardwareDeviceInfo(hardware.Name, Vendor, identifier);
        return new ComponentTelemetry(device, temperature, utilization);
    }

    private static void UpdateTree(IHardware hardware)
    {
        hardware.Update();
        foreach (var child in hardware.SubHardware)
            UpdateTree(child);
    }

    private static IEnumerable<ISensor> EnumerateSensors(IHardware hardware)
    {
        foreach (var sensor in hardware.Sensors)
            yield return sensor;
        foreach (var child in hardware.SubHardware)
            foreach (var sensor in EnumerateSensors(child))
                yield return sensor;
    }

    private double? ReadTemperature(IEnumerable<ISensor> sensors, bool isCpu)
    {
        var materialized = sensors.ToArray();

        if (isCpu && Vendor == "AMD")
        {
            return AmdCpuTemperaturePolicy.SelectTemperature(materialized.Select(sensor =>
                new CpuTemperatureSensorReading(sensor.Name, sensor.SensorType.ToString(), sensor.Value)));
        }

        var candidates = materialized
            .Where(sensor => sensor.SensorType == SensorType.Temperature && IsFinite(sensor.Value))
            .ToArray();
        if (candidates.Length == 0)
            return null;

        var preferred = isCpu
            ? candidates.FirstOrDefault(sensor => ContainsAny(sensor.Name, "package", "tctl", "tdie"))
            : candidates.FirstOrDefault(sensor => ContainsAny(sensor.Name, "gpu core", "core", "edge"));
        return (double?)(preferred ?? candidates[0]).Value;
    }

    private static double? ReadUtilization(IEnumerable<ISensor> sensors, bool isCpu)
    {
        var candidates = sensors
            .Where(sensor => sensor.SensorType == SensorType.Load && IsPercent(sensor.Value))
            .ToArray();
        if (candidates.Length == 0)
            return null;

        if (isCpu)
        {
            var total = candidates.FirstOrDefault(sensor => ContainsAny(sensor.Name, "cpu total", "total cpu", "total"));
            if (total is not null)
                return total.Value;

            var cores = candidates.Where(sensor => ContainsAny(sensor.Name, "core")).ToArray();
            return cores.Length > 0 ? cores.Average(sensor => (double)sensor.Value!.Value) : null;
        }

        var gpuLoad = candidates.FirstOrDefault(sensor => ContainsAny(sensor.Name, "gpu core", "gpu", "3d"));
        return gpuLoad?.Value;
    }

    private static bool ContainsAny(string value, params string[] terms) =>
        terms.Any(term => value.Contains(term, StringComparison.OrdinalIgnoreCase));

    protected static bool ContainsVendorName(string value, params string[] vendorTerms) =>
        ContainsAny(value, vendorTerms);

    private static bool IsFinite(float? value) => value is float number && float.IsFinite(number);

    private static bool IsPercent(float? value) =>
        value is float number && float.IsFinite(number) && number is >= 0 and <= 100;
}
