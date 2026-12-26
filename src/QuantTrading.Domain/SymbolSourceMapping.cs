namespace QuantTrading.Domain;

public enum SymbolDataMergeMode
{
    MergeByPriority = 0,
    PrimaryWithFallback = 1,
}

public enum SymbolDataSourceType
{
    LocalTaifexRpt = 0,
    BrokerFubon = 1,
    LocalSymbol = 2,
}

public sealed record SymbolExternalCode
{
    public required string SourceId { get; init; }

    public required string Code { get; init; }

    public string? Note { get; init; }
}

public sealed record SymbolDataSourceEntry
{
    public int Priority { get; init; }

    public SymbolDataSourceType SourceType { get; init; }

    public required string SymbolCode { get; init; }

    public bool Enabled { get; init; } = true;
}

public sealed record SymbolExecutionMapping
{
    public required string AdapterId { get; init; }

    public required string SymbolCode { get; init; }

    public string? Exchange { get; init; }
}

public sealed record SymbolSourceMapping
{
    public IReadOnlyList<SymbolExternalCode> ExternalCodes { get; init; } = [];

    public IReadOnlyList<SymbolDataSourceEntry> DataSources { get; init; } = [];

    public IReadOnlyList<SymbolExecutionMapping> ExecutionMappings { get; init; } = [];

    public SymbolDataMergeMode MergeMode { get; init; } = SymbolDataMergeMode.MergeByPriority;
}