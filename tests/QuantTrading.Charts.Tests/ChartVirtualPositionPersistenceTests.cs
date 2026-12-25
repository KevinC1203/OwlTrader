namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts.Settings;

public sealed class ChartVirtualPositionPersistenceTests
{
    [Fact]
    public void REQ_Wave2_AC02_AtomicWriter_RoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"owl-atomic-{Guid.NewGuid():N}.json");
        try
        {
            AtomicFileWriter.WriteAllText(path, """{"ok":true}""");
            Assert.Equal("""{"ok":true}""", File.ReadAllText(path));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}