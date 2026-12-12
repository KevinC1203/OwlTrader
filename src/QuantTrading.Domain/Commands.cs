namespace QuantTrading.Domain;

public sealed record SubmitOrderCommand
{
    public required OrderRequest Request { get; init; }

    public required Guid CorrelationId { get; init; }

    public required long CommandTimestampNs { get; init; }
}

public sealed record CancelOrderCommand
{
    public required OrderId OrderId { get; init; }

    public required Guid CorrelationId { get; init; }

    public required long CommandTimestampNs { get; init; }
}

public sealed record ModifyOrderCommand
{
    public required OrderId OrderId { get; init; }

    public required OrderModification Modification { get; init; }

    public required Guid CorrelationId { get; init; }

    public required long CommandTimestampNs { get; init; }
}