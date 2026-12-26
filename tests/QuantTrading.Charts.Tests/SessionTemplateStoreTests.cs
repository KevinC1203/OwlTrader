namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts.Settings;
using QuantTrading.Domain;

public class SessionTemplateStoreTests
{
    [Fact]
    public void REQ_QuoteManager_AC11_session_templates_crud()
    {
        var root = Path.Combine(Path.GetTempPath(), "owl-sess-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "session-templates.json");
        var store = new SessionTemplateStore(root, path);
        Assert.Contains(store.List(), e => e.Id == "taifex-day");

        store.Save(new SessionTemplateEntry
        {
            Id = "custom-test",
            Label = "Test",
            Sessions = SessionTemplateDefaults.Build()[0].Sessions,
        });
        Assert.NotNull(store.TryGet("custom-test"));
        store.Delete("custom-test");
        Assert.Null(store.TryGet("custom-test"));
    }
}