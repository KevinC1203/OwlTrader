namespace QuantTrading.Abstractions;

using QuantTrading.Domain;

/// <summary>Authoritative trading-day and session logic (ADR-009).</summary>
public interface ITradingCalendar
{
    TradingCalendarId CalendarId { get; }

    /// <summary>Resolve trading date and session for an instant (UTC nanoseconds).</summary>
    bool TryResolveSession(
        long utcNanoseconds,
        out DateOnly tradingDate,
        out TradingMarketType marketType);

    /// <summary>Whether <paramref name="tradingDate"/> is an exchange trading day.</summary>
    bool IsTradingDay(DateOnly tradingDate);

    /// <summary>Next trading day strictly after <paramref name="tradingDate"/>.</summary>
    DateOnly GetNextTradingDay(DateOnly tradingDate);

    /// <summary>Trading days remaining until <paramref name="expiryLastTradingDay"/> (exclusive of anchor day semantics per REQ-006).</summary>
    int CountTradingDaysBetween(DateOnly fromTradingDate, DateOnly toTradingDate);
}