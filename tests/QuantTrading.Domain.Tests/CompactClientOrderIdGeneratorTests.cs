using QuantTrading.Domain;

namespace QuantTrading.Domain.Tests;

public sealed class CompactClientOrderIdGeneratorTests
{
    [Fact]
    public void REQ002_H4_UserDef_LengthAndCharset()
    {
        var id = CompactClientOrderIdGenerator.Next('C');
        Assert.True(id.Value.Length <= 10);
        Assert.True(id.Value.All(char.IsAsciiLetterOrDigit));
        Assert.StartsWith('C', id.Value);
    }
}