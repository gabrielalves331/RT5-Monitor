using System.Text.Json;
using Executador.Core.Configuration;

namespace Executador.Infrastructure;

public sealed class JsonMonitorSettingsStore : IMonitorSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _settingsPath;

    public JsonMonitorSettingsStore(string? settingsPath = null)
    {
        _settingsPath = settingsPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RT5-Monitor",
            "settings.json");
    }

    public async Task<MonitorSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_settingsPath))
            return new MonitorSettings();

        await using var stream = new FileStream(_settingsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return await JsonSerializer.DeserializeAsync<MonitorSettings>(stream, JsonOptions, cancellationToken)
            ?? new MonitorSettings();
    }

    public async Task SaveAsync(MonitorSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Cpu.ToSwitchOptions().Validate();
        settings.Gpu.ToSwitchOptions().Validate();
        if (settings.PollingIntervalMilliseconds < 100)
            throw new ArgumentOutOfRangeException(nameof(settings), "O intervalo mínimo de amostragem é 100 ms.");

        var directory = Path.GetDirectoryName(_settingsPath)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = _settingsPath + ".tmp";
        await using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(stream, settings, JsonOptions, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }
        File.Move(temporaryPath, _settingsPath, overwrite: true);
    }
}
