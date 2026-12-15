using System.Text.Json;

namespace Monitoring.Blazor.Services;

public sealed class AlertSettingsRepository
{
    private readonly string _path;
    private readonly JsonSerializerOptions _options = new() { WriteIndented = true };
    private readonly object _lock = new();
    private long _revision;

    public long Revision => Interlocked.Read(ref _revision);

    public AlertSettingsRepository(IHostEnvironment env, IConfiguration? configuration = null)
    {
        var configured = configuration?.GetValue<string>("Monitoring:DataDirectory");
        var directory = string.IsNullOrWhiteSpace(configured) ? env.ContentRootPath : configured;
        _path = Path.Combine(directory, "alert-settings.json");
    }

    public AlertSettings Load(AlertSettings fallback)
    {
        lock (_lock)
        {
            if (!File.Exists(_path))
            {
                return AlertSettingsPolicy.Normalize(fallback);
            }

            var json = File.ReadAllText(_path);
            var loaded = JsonSerializer.Deserialize<AlertSettings>(json, _options);
            return AlertSettingsPolicy.Normalize(loaded ?? fallback);
        }
    }

    public void Save(AlertSettings settings)
    {
        lock (_lock)
        {
            var normalized = AlertSettingsPolicy.Normalize(settings);
            var json = JsonSerializer.Serialize(normalized, _options);
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            AtomicFileWriter.WriteAllText(_path, json);
            Interlocked.Increment(ref _revision);
        }
    }
}
