namespace QuantTrading.Charts.Settings;

using System.Text.Json;

public sealed class SymbolMappingStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _path;
    private readonly object _gate = new();
    private SymbolMappingDocument _document;

    public SymbolMappingStore(DesktopConfigLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _path = layout.SymbolMappingsPath;
        _document = LoadOrCreate();
    }

    public SymbolMappingDocument Snapshot()
    {
        lock (_gate)
        {
            return Clone(_document);
        }
    }

    public IReadOnlyList<SymbolMappingRow> GetMappingsForClient(string clientId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        lock (_gate)
        {
            return _document.Brokers.TryGetValue(clientId, out var set)
                ? set.Mappings.Select(CloneRow).ToList()
                : [];
        }
    }

    public void ReplaceMappingsForClient(string clientId, IReadOnlyList<SymbolMappingRow> rows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(rows);
        ValidateRows(rows);
        lock (_gate)
        {
            if (!_document.Brokers.TryGetValue(clientId, out var set))
            {
                set = new BrokerSymbolMappingSet();
                _document.Brokers[clientId] = set;
            }

            set.Mappings = rows.Select(CloneRow).ToList();
            PersistLocked();
        }
    }

    public void ClearMappingsForClient(string clientId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        lock (_gate)
        {
            _document.Brokers.Remove(clientId);
            PersistLocked();
        }
    }

    public string? TryGetManualOrderSymbol(string clientId, string chartSymbol)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(chartSymbol))
        {
            return null;
        }

        lock (_gate)
        {
            if (!_document.Brokers.TryGetValue(clientId, out var set))
            {
                return null;
            }

            var row = set.Mappings.FirstOrDefault(
                m => string.Equals(m.ChartSymbol, chartSymbol.Trim(), StringComparison.OrdinalIgnoreCase));
            if (row is null)
            {
                return null;
            }

            if (!string.Equals(row.Mode, "manual", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return string.IsNullOrWhiteSpace(row.OrderSymbol) ? null : row.OrderSymbol.Trim();
        }
    }

    public static void ValidateRows(IReadOnlyList<SymbolMappingRow> rows)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.ChartSymbol))
            {
                throw new InvalidOperationException("Chart symbol is required for each mapping row.");
            }

            if (!seen.Add(row.ChartSymbol.Trim()))
            {
                throw new InvalidOperationException($"Duplicate chart symbol '{row.ChartSymbol}'.");
            }

            var mode = row.Mode?.Trim() ?? string.Empty;
            if (!string.Equals(mode, "manual", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(mode, "auto", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Mapping mode must be 'manual' or 'auto' ('{row.Mode}').");
            }

            if (string.Equals(mode, "manual", StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(row.OrderSymbol))
            {
                throw new InvalidOperationException(
                    $"Manual mapping for '{row.ChartSymbol}' requires a non-empty order symbol.");
            }
        }
    }

    public static SymbolMappingExportDto ExportForClient(SymbolMappingDocument doc, string clientId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        doc.Brokers.TryGetValue(clientId, out var set);
        return new SymbolMappingExportDto
        {
            Version = doc.Version,
            ClientId = clientId,
            Mappings = set?.Mappings.Select(CloneRow).ToList() ?? [],
        };
    }

    public void ImportForClient(string clientId, SymbolMappingExportDto payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(payload);
        ValidateRows(payload.Mappings);
        lock (_gate)
        {
            _document.Brokers[clientId] = new BrokerSymbolMappingSet
            {
                Mappings = payload.Mappings.Select(CloneRow).ToList(),
            };
            PersistLocked();
        }
    }

    private SymbolMappingDocument LoadOrCreate()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        if (!File.Exists(_path))
        {
            var empty = new SymbolMappingDocument();
            File.WriteAllText(_path, JsonSerializer.Serialize(empty, JsonOptions));
            return empty;
        }

        var json = File.ReadAllText(_path);
        return JsonSerializer.Deserialize<SymbolMappingDocument>(json, JsonOptions) ?? new SymbolMappingDocument();
    }

    private void PersistLocked()
    {
        File.WriteAllText(_path, JsonSerializer.Serialize(_document, JsonOptions));
    }

    private static SymbolMappingDocument Clone(SymbolMappingDocument source) =>
        JsonSerializer.Deserialize<SymbolMappingDocument>(
            JsonSerializer.Serialize(source, JsonOptions),
            JsonOptions) ?? new SymbolMappingDocument();

    private static SymbolMappingRow CloneRow(SymbolMappingRow row) => new()
    {
        ChartSymbol = row.ChartSymbol,
        Mode = row.Mode,
        OrderSymbol = row.OrderSymbol,
    };
}