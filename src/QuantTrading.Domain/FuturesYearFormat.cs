namespace QuantTrading.Domain;

/// <summary>How contract year tokens are interpreted when parsing or formatting symbols.</summary>
public enum FuturesYearFormat
{
    /// <summary>Accept 4-, 2-, and 1-digit year tokens.</summary>
    Auto = 0,

    FourDigit = 1,

    TwoDigit = 2,

    OneDigit = 3,
}