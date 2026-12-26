namespace QuantTrading.Domain;

/// <summary>
/// How single-letter contract month codes are interpreted on futures symbols.
/// </summary>
public enum FuturesMonthCodeScheme
{
    /// <summary>Infer from exchange, data source, and symbol root.</summary>
    Auto = 0,

    /// <summary>CME / international month letters F–Z.</summary>
    CmeFToZ = 1,

    /// <summary>TAIFEX / Fubon month letters A–L.</summary>
    TaifexAToL = 2,

    /// <summary>Legacy JSON value only; not offered in UI. Parsed as <see cref="Auto"/>.</summary>
    Numeric = 3,
}