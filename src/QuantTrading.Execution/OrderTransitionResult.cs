namespace QuantTrading.Execution;

using QuantTrading.Domain;

public sealed record OrderTransitionResult(
    Order Order,
  bool StateChanged,
    bool InvalidTransition,
    string? DiagnosticMessage,
    OrderEventKind? EmittedEventKind);