using System.Text.Json;

namespace Monitoring.Blazor.Services;

public sealed class ServerCatalogRepository
{
    private readonly string _path;
    private readonly JsonSerializerOptions _options = new() { WriteIndented = true };
    private readonly object _lock = new();
    private Dictionary<string, ServerMetadata> _cachedCatalog = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _cachedLastWriteUtc;
    private long _cachedFileLength = -1;
    private bool _cacheInitialized;

    public ServerCatalogRepository(IConfiguration configuration)
    {
        _path = Path.Combine(ResolveDataDirectory(configuration), "server-catalog.json");
    }

    public Dictionary<string, ServerMetadata> LoadAll()
    {
        lock (_lock)
        {
            if (!File.Exists(_path))
            {
                _cachedCatalog = new Dictionary<string, ServerMetadata>(StringComparer.OrdinalIgnoreCase);
                _cachedLastWriteUtc = DateTime.MinValue;
                _cachedFileLength = -1;
                _cacheInitialized = true;
                return CopyCachedCatalog();
            }

            var fileInfo = new FileInfo(_path);
            fileInfo.Refresh();
            if (_cacheInitialized &&
                fileInfo.LastWriteTimeUtc == _cachedLastWriteUtc &&
                fileInfo.Length == _cachedFileLength)
            {
                return CopyCachedCatalog();
            }

            var json = File.ReadAllText(_path);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, ServerMetadata>>(json, _options);
            _cachedCatalog = loaded is not null
                ? CloneCatalog(loaded)
                : new Dictionary<string, ServerMetadata>(StringComparer.OrdinalIgnoreCase);
            fileInfo.Refresh();
            _cachedLastWriteUtc = fileInfo.LastWriteTimeUtc;
            _cachedFileLength = fileInfo.Length;
            _cacheInitialized = true;
            return CopyCachedCatalog();
        }
    }

    public ServerMetadata Get(string hostname)
    {
        var all = LoadAll();
        return all.TryGetValue(hostname, out var metadata) && metadata is not null
            ? metadata
            : new ServerMetadata();
    }

    public void Save(string hostname, ServerMetadata metadata)
    {
        lock (_lock)
        {
            var all = LoadAll();
            all[hostname] = metadata;
            WriteAll(all);
        }
    }

    public void Remove(string hostname)
    {
        lock (_lock)
        {
            var all = LoadAll();
            if (!all.Remove(hostname))
            {
                return;
            }

            WriteAll(all);
        }
    }

    private void WriteAll(Dictionary<string, ServerMetadata> metadata)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(metadata, _options);
        File.WriteAllText(_path, json);
        var fileInfo = new FileInfo(_path);
        fileInfo.Refresh();
        _cachedCatalog = CloneCatalog(metadata);
        _cachedLastWriteUtc = fileInfo.LastWriteTimeUtc;
        _cachedFileLength = fileInfo.Length;
        _cacheInitialized = true;
    }

    private Dictionary<string, ServerMetadata> CopyCachedCatalog() => CloneCatalog(_cachedCatalog);

    private static Dictionary<string, ServerMetadata> CloneCatalog(
        IEnumerable<KeyValuePair<string, ServerMetadata>> source)
    {
        var copy = new Dictionary<string, ServerMetadata>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hostname, metadata) in source)
        {
            copy[hostname] = metadata is null
                ? null!
                : new ServerMetadata { Group = metadata.Group, Tags = metadata.Tags };
        }

        return copy;
    }

    private static string ResolveDataDirectory(IConfiguration configuration)
    {
        var configured = configuration.GetValue<string>("Monitoring:DataDirectory");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        return AppContext.BaseDirectory;
    }
}

