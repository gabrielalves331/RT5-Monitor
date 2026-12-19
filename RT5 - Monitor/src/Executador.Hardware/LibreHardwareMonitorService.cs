using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Executador.Core.Monitoring;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

namespace Executador.Hardware;

/// <summary>Coleta apenas leituras efetivamente publicadas pelo LibreHardwareMonitor e pelo driver.</summary>
public sealed class LibreHardwareMonitorService : IHardwareMonitor
{
    private readonly object _gate = new();
    private readonly Computer _computer;
    private readonly IReadOnlyList<IHardwareAdapter> _adapters =
    [
        new AmdHardwareAdapter(),
        new NvidiaHardwareAdapter(),
        new IntelHardwareAdapter()
    ];
    private string? _initializationError;
    private bool _disposed;

    public LibreHardwareMonitorService()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true
        };

        if (!OperatingSystem.IsWindows())
        {
            _initializationError = "A coleta de sensores requer Windows; este ambiente não fornece telemetria de hardware para o aplicativo.";
            return;
        }

        try
        {
            _computer.Open();
        }
        catch (Exception ex)
        {
            _initializationError = $"Não foi possível inicializar o provedor de sensores: {ex.Message}";
        }
    }

    public Task<HardwareSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => ReadSnapshot(cancellationToken), cancellationToken);

    private HardwareSnapshot ReadSnapshot(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var capturedAt = DateTimeOffset.Now;
            if (_initializationError is not null)
                return EmptySnapshot(capturedAt, _initializationError);

            try
            {
                var cpu = FindAndRead(HardwareType.Cpu);
                var gpu = FindAndRead(HardwareType.GpuAmd, HardwareType.GpuNvidia, HardwareType.GpuIntel);
                var status = cpu.Device?.Vendor == "AMD" && !PawnIo.IsInstalled
                    ? "PawnIO não está instalado; as leituras térmicas da CPU AMD podem aparecer como indisponíveis. Instale o driver pelo instalador oficial do LibreHardwareMonitor."
                    : cpu.Device is null || gpu.Device is null
                        ? "Um ou mais dispositivos não foram identificados pelo provedor de sensores."
                        : null;
                return new HardwareSnapshot(capturedAt, cpu, gpu, status);
            }
            catch (Exception ex)
            {
                return EmptySnapshot(capturedAt, $"Falha ao consultar sensores: {ex.Message}");
            }
        }
    }

    public Task<string> CaptureDiagnosticsAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => CaptureDiagnostics(cancellationToken), cancellationToken);

    private string CaptureDiagnostics(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var report = new System.Text.StringBuilder();
            var version = typeof(Computer).Assembly.GetName().Version?.ToString() ?? "desconhecida";
            var pawnIoInstalled = OperatingSystem.IsWindows() && PawnIo.IsInstalled;

            report.AppendLine("RT5 MONITOR — DIAGNÓSTICO DE SENSORES");
            report.AppendLine($"Gerado: {DateTimeOffset.Now:O}");
            report.AppendLine($"SO: {RuntimeInformation.OSDescription}");
            report.AppendLine($"Arquitetura do processo: {RuntimeInformation.ProcessArchitecture}");
            report.AppendLine($"Provider: LibreHardwareMonitorLib {version}");
            report.AppendLine($"Executando como administrador: {GetAdministratorState()}");
            report.AppendLine($"PawnIO instalado: {(pawnIoInstalled ? $"sim ({PawnIo.Version})" : "não detectado")}");
            report.AppendLine($"Inicialização do provider: {_initializationError ?? "sem erro registrado"}");
            report.AppendLine();

            if (_initializationError is not null)
                return report.ToString();

            report.AppendLine("HARDWARE E SENSORES (valores lidos diretamente do provider)");
            foreach (var hardware in _computer.Hardware)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AppendHardwareDiagnostics(report, hardware, 0, cancellationToken);
            }

            report.AppendLine();
            report.AppendLine("RELATÓRIO NATIVO DO PROVIDER");
            foreach (var hardware in _computer.Hardware)
            {
                cancellationToken.ThrowIfCancellationRequested();
                report.AppendLine(hardware.GetReport());
            }

            report.AppendLine("Fim do diagnóstico.");
            return report.ToString();
        }
    }

    private static void AppendHardwareDiagnostics(
        System.Text.StringBuilder report,
        IHardware hardware,
        int depth,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var indent = new string(' ', depth * 2);
        try
        {
            hardware.Update();
            report.AppendLine($"{indent}Hardware: {hardware.Name} | Tipo: {hardware.HardwareType} | ID: {hardware.Identifier}");
            foreach (var sensor in hardware.Sensors.OrderBy(sensor => sensor.Index))
            {
                var value = sensor.Value?.ToString("R", CultureInfo.InvariantCulture) ?? "null";
                var minimum = sensor.Min?.ToString("R", CultureInfo.InvariantCulture) ?? "null";
                var maximum = sensor.Max?.ToString("R", CultureInfo.InvariantCulture) ?? "null";
                report.AppendLine($"{indent}  Sensor ID={hardware.Identifier}/{sensor.Index} | Hardware={hardware.Name} [{hardware.HardwareType}] | Nome={sensor.Name} | Tipo={sensor.SensorType} | Valor={value} | Min={minimum} | Max={maximum}");
            }
        }
        catch (Exception ex)
        {
            report.AppendLine($"{indent}Erro ao atualizar hardware {hardware.Name} [{hardware.Identifier}]: {ex.GetType().Name}: {ex.Message}");
        }

        foreach (var child in hardware.SubHardware)
            AppendHardwareDiagnostics(report, child, depth + 1, cancellationToken);
    }

    private static string GetAdministratorState()
    {
        if (!OperatingSystem.IsWindows())
            return "não aplicável (não-Windows)";

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator) ? "sim" : "não";
        }
        catch (Exception ex)
        {
            return $"não foi possível verificar ({ex.GetType().Name})";
        }
    }

    private ComponentTelemetry FindAndRead(params HardwareType[] candidates)
    {
        foreach (var hardware in _computer.Hardware)
        {
            if (!candidates.Contains(hardware.HardwareType))
                continue;

            var adapter = _adapters.FirstOrDefault(item => item.Supports(hardware));
            if (adapter is not null)
                return adapter.Read(hardware);
        }

        return new ComponentTelemetry(null, null, null);
    }

    private static HardwareSnapshot EmptySnapshot(DateTimeOffset capturedAt, string status) =>
        new(capturedAt,
            new ComponentTelemetry(null, null, null),
            new ComponentTelemetry(null, null, null),
            status);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _computer.Close();
        }
    }
}
