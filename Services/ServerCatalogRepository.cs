using System.Collections.Frozen;
using System.Text.Json;

namespace Monitoring.Blazor.Services;

public sealed class ServerCatalogRepository
{
    private readonly string _path;
    private readonly JsonSerializerOptions _options = new() { WriteIndented = true };
    private readonly object _lock = new();
    private Dictionary<string, ServerMetadata> _cachedCatalog = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, ServerCatalogEntry> _cachedSnapshot =
        new Dictionary<string, ServerCatalogEntry>(StringComparer.OrdinalIgnoreCase)
            .ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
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
            RefreshCacheIfNeeded();
            return CopyCachedCatalog();
        }
    }

    public IReadOnlyDictionary<string, ServerCatalogEntry> LoadSnapshot()
    {
        lock (_lock)
        {
            RefreshCacheIfNeeded();
            return _cachedSnapshot;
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
        ValidateMetadataLength(metadata);
        lock (_lock)
        {
            RefreshCacheIfNeeded();
            var updatedCatalog = CopyCachedCatalog();
            updatedCatalog[hostname] = metadata is null
                ? null!
                : new ServerMetadata { Group = metadata.Group, Tags = metadata.Tags };
            PersistCatalog(updatedCatalog);
        }
    }

    public void Remove(string hostname)
    {
        lock (_lock)
        {
            RefreshCacheIfNeeded();
            var updatedCatalog = CopyCachedCatalog();
            if (!updatedCatalog.Remove(hostname))
            {
                return;
            }

            PersistCatalog(updatedCatalog);
        }
    }

    public void ReplaceAll(Dictionary<string, ServerMetadata> metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        foreach (var item in metadata.Values)
        {
            ValidateMetadataLength(item);
        }

        lock (_lock)
        {
            PersistCatalog(CloneCatalog(metadata));
        }
    }

    private static void ValidateMetadataLength(ServerMetadata? metadata)
    {
        if (metadata?.Group?.Length > ServerMetadataLimits.GroupLength)
        {
            throw new ArgumentException($"Server group names cannot exceed {ServerMetadataLimits.GroupLength} characters.", nameof(metadata));
        }

        if (metadata?.Tags?.Length > ServerMetadataLimits.TagsLength)
        {
            throw new ArgumentException($"Server tags cannot exceed {ServerMetadataLimits.TagsLength} characters.", nameof(metadata));
        }
    }

    private void PersistCatalog(Dictionary<string, ServerMetadata> metadata)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(metadata, _options);
        AtomicFileWriter.WriteAllText(_path, json);
        var fileInfo = new FileInfo(_path);
        fileInfo.Refresh();
        _cachedCatalog = metadata;
        SetCachedSnapshot();
        _cachedLastWriteUtc = fileInfo.LastWriteTimeUtc;
        _cachedFileLength = fileInfo.Length;
        _cacheInitialized = true;
    }

    private void RefreshCacheIfNeeded()
    {
        if (!File.Exists(_path))
        {
            if (!_cacheInitialized || _cachedFileLength != -1)
            {
                SetCachedCatalog([]);
            }

            _cachedLastWriteUtc = DateTime.MinValue;
            _cachedFileLength = -1;
            _cacheInitialized = true;
            return;
        }

        var fileInfo = new FileInfo(_path);
        fileInfo.Refresh();
        if (_cacheInitialized &&
            fileInfo.LastWriteTimeUtc == _cachedLastWriteUtc &&
            fileInfo.Length == _cachedFileLength)
        {
            return;
        }

        var json = File.ReadAllText(_path);
        var loaded = JsonSerializer.Deserialize<Dictionary<string, ServerMetadata>>(json, _options);
        SetCachedCatalog(loaded ?? []);
        fileInfo.Refresh();
        _cachedLastWriteUtc = fileInfo.LastWriteTimeUtc;
        _cachedFileLength = fileInfo.Length;
        _cacheInitialized = true;
    }

    private void SetCachedCatalog(IEnumerable<KeyValuePair<string, ServerMetadata>> catalog)
    {
        _cachedCatalog = CloneCatalog(catalog);
        SetCachedSnapshot();
    }

    private void SetCachedSnapshot()
    {
        _cachedSnapshot = _cachedCatalog.ToFrozenDictionary(
            pair => pair.Key,
            pair => new ServerCatalogEntry(pair.Value?.Group ?? string.Empty, pair.Value?.Tags ?? string.Empty),
            StringComparer.OrdinalIgnoreCase);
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

