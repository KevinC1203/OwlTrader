namespace QuantTrading.Charts;

using System.Text.Json;
using QuantTrading.Strategy;
using QuantTrading.Strategy.Roslyn;

public sealed class ChartStrategyScriptService
{
    private readonly RoslynStrategyLoader _loader;
    private readonly StrategyCatalog _catalog;

    public ChartStrategyScriptService(string strategiesDirectory, StrategyCatalog catalog)
    {
        _loader = new RoslynStrategyLoader(strategiesDirectory);
        _catalog = catalog;
    }

    public object ListScripts() => new { scripts = _loader.ListScripts() };

    public object ReadScript(string fileName) =>
        new { fileName = Path.GetFileName(fileName), source = _loader.ReadSource(fileName) };

    public object SaveScript(string fileName, string source)
    {
        var result = _loader.SaveAndCompile(fileName, source);
        _catalog.Refresh();
        return ToResponse(result);
    }

    public object CompilePaste(string fileName, string source)
    {
        var result = _loader.CompileSource(fileName, source);
        _catalog.Refresh();
        return ToResponse(result);
    }

    public async Task<object> UploadAsync(string fileName, Stream body, CancellationToken cancellationToken)
    {
        _loader.EnsureDirectory();
        var path = Path.Combine(_loader.StrategiesDirectory, Path.GetFileName(fileName));
        await using (var fs = File.Create(path))
        {
            await body.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
        }

        var result = _loader.CompileFile(path);
        _catalog.Refresh();
        return ToResponse(result);
    }

    public object Delete(string fileName)
    {
        var deleted = _loader.DeleteScript(fileName);
        _catalog.Refresh();
        return new { deleted };
    }

    private static object ToResponse(RoslynStrategyLoadResult result) =>
        new
        {
            success = result.Success,
            diagnostics = result.Diagnostics.Select(d => new
            {
                fileName = d.FileName,
                line = d.Line,
                column = d.Column,
                message = d.Message,
                severity = d.Severity,
            }),
            strategies = result.Types.Select(t => new { id = t.StrategyId, displayName = t.DisplayName, file = t.SourceFile }),
        };
}