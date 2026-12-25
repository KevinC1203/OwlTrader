namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts.Settings;

public sealed class SymbolSettingsApiValidationTests
{
    [Fact]
    public void REQ_SymbolSettings_AC09_MalformedJson_ThrowsInvalidDataException()
    {
        var ex = Assert.Throws<InvalidDataException>(() => SymbolSettingsApi.DeserializeSymbolDto("{"));
        Assert.Contains("Invalid JSON", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void REQ_SymbolSettings_AC10_EmptyBody_ThrowsInvalidDataException()
    {
        Assert.Throws<InvalidDataException>(() => SymbolSettingsApi.DeserializeSymbolDto(""));
        Assert.Throws<InvalidDataException>(() => SymbolSettingsApi.DeserializeSymbolDto("   "));
    }

    [Fact]
    public void REQ_SymbolSettings_AC11_InvalidEnumInSession_ThrowsInvalidDataException()
    {
        const string json =
            """
            {
              "symbol": "X",
              "exchange": "TAIFEX",
              "bigPointValue": 1,
              "sessions": [{ "openDay": "NotADay", "openTime": "08:45", "closeDay": "Monday", "closeTime": "13:45" }]
            }
            """;
        var dto = SymbolSettingsApi.DeserializeSymbolDto(json);
        Assert.Throws<InvalidDataException>(() => SymbolSettingsApi.ParseAndValidate(dto));
    }
}