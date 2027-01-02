namespace QuantTrading.Strategy.Roslyn;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

public sealed record RoslynCompileDiagnostic(
    string FileName,
    int Line,
    int Column,
    string Message,
    string Severity);

public sealed record RoslynStrategyLoadResult(
    bool Success,
    IReadOnlyList<RoslynCompileDiagnostic> Diagnostics,
    IReadOnlyList<LoadedStrategyType> Types);

public sealed record LoadedStrategyType(
    string StrategyId,
    string DisplayName,
    string Description,
    Type ClrType,
    string SourceFile,
    StrategyKind Kind = StrategyKind.ChartBar);

public sealed class RoslynStrategyLoader
{
    private readonly string _strategiesDirectory;

    public RoslynStrategyLoader(string strategiesDirectory) =>
        _strategiesDirectory = strategiesDirectory;

    public string StrategiesDirectory => _strategiesDirectory;

    public void EnsureDirectory() => Directory.CreateDirectory(_strategiesDirectory);

    public IReadOnlyList<LoadedStrategyType> LoadAllFromDirectory()
    {
        EnsureDirectory();
        var types = new List<LoadedStrategyType>();
        foreach (var file in Directory.EnumerateFiles(_strategiesDirectory, "*.cs", SearchOption.TopDirectoryOnly))
        {
            var result = CompileFile(file);
            if (result.Success)
            {
                types.AddRange(result.Types);
            }
        }

        return types;
    }

    public RoslynStrategyLoadResult CompileSource(string fileName, string source)
    {
        var path = Path.Combine(_strategiesDirectory, fileName);
        EnsureDirectory();
        return CompileInternal(path, source);
    }

    public string ReadSource(string fileName)
    {
        var path = Path.Combine(_strategiesDirectory, SanitizeFileName(fileName));
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Strategy script '{fileName}' was not found.", path);
        }

        return File.ReadAllText(path);
    }

    public RoslynStrategyLoadResult SaveAndCompile(string fileName, string source)
    {
        EnsureDirectory();
        var path = Path.Combine(_strategiesDirectory, SanitizeFileName(fileName));
        File.WriteAllText(path, source);
        return CompileInternal(path, source);
    }

    public RoslynStrategyLoadResult CompileFile(string absolutePath) =>
        CompileInternal(absolutePath, File.ReadAllText(absolutePath));

    public bool DeleteScript(string fileName)
    {
        var path = Path.Combine(_strategiesDirectory, SanitizeFileName(fileName));
        if (!File.Exists(path))
        {
            return false;
        }

        File.Delete(path);
        return true;
    }

    public IReadOnlyList<string> ListScripts()
    {
        EnsureDirectory();
        return Directory.EnumerateFiles(_strategiesDirectory, "*.cs", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Where(static n => n is not null)
            .Cast<string>()
            .OrderBy(static n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public StrategyBase? CreateInstance(LoadedStrategyType type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type.Kind != StrategyKind.ChartBar)
        {
            return null;
        }

        var created = Activator.CreateInstance(type.ClrType);
        return created as StrategyBase;
    }

    public ScannerStrategyBase? CreateScannerInstance(LoadedStrategyType type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type.Kind != StrategyKind.MultiSymbolScanner)
        {
            return null;
        }

        var created = Activator.CreateInstance(type.ClrType);
        return created as ScannerStrategyBase;
    }

    private RoslynStrategyLoadResult CompileInternal(string absolutePath, string source)
    {
        var diagnostics = new List<RoslynCompileDiagnostic>();
        var refs = ReferencePaths()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(static p => MetadataReference.CreateFromFile(p))
            .Cast<MetadataReference>()
            .ToList();

        var trees = BuildSyntaxTrees(absolutePath, source);
        var compilation = CSharpCompilation.Create(
            $"OwlStrategy_{Guid.NewGuid():N}",
            trees,
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var ms = new MemoryStream();
        var emit = compilation.Emit(ms);
        var minSeverity = emit.Success ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error;
        foreach (var diag in compilation.GetDiagnostics().Where(d => d.Severity >= minSeverity))
        {
            if (IsImplicitGlobalUsingsDiagnostic(diag))
            {
                continue;
            }

            var line = diag.Location.GetLineSpan();
            diagnostics.Add(new RoslynCompileDiagnostic(
                Path.GetFileName(absolutePath),
                line.StartLinePosition.Line + 1,
                line.StartLinePosition.Character + 1,
                diag.GetMessage(),
                diag.Severity.ToString()));
        }

        diagnostics = DeduplicateDiagnostics(diagnostics);

        if (!emit.Success)
        {
            return new RoslynStrategyLoadResult(false, diagnostics, []);
        }

        ms.Position = 0;
        var assembly = Assembly.Load(ms.ToArray());
        var types = DiscoverTypes(assembly, Path.GetFileName(absolutePath));
        return new RoslynStrategyLoadResult(true, diagnostics, types);
    }

    private static IReadOnlyList<LoadedStrategyType> DiscoverTypes(Assembly assembly, string fileName)
    {
        var list = new List<LoadedStrategyType>();
        foreach (var type in assembly.GetTypes().Where(static t => t.IsClass && !t.IsAbstract))
        {
            if (!TryResolveStrategyKind(type, out var kind))
            {
                continue;
            }

            var (id, displayName, description) = ReadStrategyMetadata(type);
            list.Add(new LoadedStrategyType(
                id,
                displayName,
                description,
                type,
                fileName,
                kind));
        }

        return list;
    }

    private static IEnumerable<string> ReferencePaths()
    {
        static string PathOf(Assembly assembly) => assembly.Location;

        string PathOfType(Type type) => PathOf(type.Assembly);

        static Assembly LoadCore(string name) => Assembly.Load(new AssemblyName(name));

        foreach (var core in new[]
                 {
                     "System.Runtime",
                     "System.Collections",
                     "System.Linq",
                     "System.Private.CoreLib",
                 })
        {
            string? loc = null;
            try
            {
                loc = PathOf(LoadCore(core));
            }
            catch (FileNotFoundException)
            {
            }

            if (!string.IsNullOrEmpty(loc))
            {
                yield return loc;
            }
        }

        yield return PathOfType(typeof(object));
        yield return PathOfType(typeof(StrategyBase));
        yield return PathOfType(typeof(QuantTrading.Domain.InstrumentId));
        yield return PathOfType(typeof(QuantTrading.Abstractions.IClock));
        yield return PathOfType(typeof(System.Linq.Enumerable));
    }

    private static string SanitizeFileName(string fileName)
    {
        var name = Path.GetFileName(fileName);
        if (!name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            name += ".cs";
        }

        return name;
    }

    private static (string Id, string DisplayName, string Description) ReadStrategyMetadata(Type type)
    {
        foreach (var data in type.GetCustomAttributesData())
        {
            if (!string.Equals(data.AttributeType.Name, nameof(StrategyAttribute), StringComparison.Ordinal))
            {
                continue;
            }

            var args = data.ConstructorArguments;
            var id = args.Count > 0 ? args[0].Value?.ToString() ?? type.Name : type.Name;
            var display = args.Count > 1 ? args[1].Value?.ToString() ?? id : id;
            var desc = args.Count > 2 ? args[2].Value?.ToString() ?? string.Empty : string.Empty;
            return (id, display, desc);
        }

        return (StrategyBase.ResolveStrategyId(type), StrategyBase.ResolveStrategyDisplayName(type), string.Empty);
    }

    private static SyntaxTree[] BuildSyntaxTrees(string absolutePath, string source)
    {
        var globalPath = absolutePath + ".__globals__.cs";
        var globals = """
            global using System;
            global using System.Collections.Generic;
            global using QuantTrading.Strategy;
            global using QuantTrading.Domain;
            global using QuantTrading.Abstractions;
            """;
        return
        [
            CSharpSyntaxTree.ParseText(globals, path: globalPath),
            CSharpSyntaxTree.ParseText(SourceText.From(source), path: absolutePath),
        ];
    }

    private static List<RoslynCompileDiagnostic> DeduplicateDiagnostics(List<RoslynCompileDiagnostic> diagnostics)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var unique = new List<RoslynCompileDiagnostic>(diagnostics.Count);
        foreach (var diag in diagnostics)
        {
            var key = $"{diag.Line}:{diag.Column}:{diag.Severity}:{diag.Message}";
            if (seen.Add(key))
            {
                unique.Add(diag);
            }
        }

        return unique;
    }

    private static bool IsImplicitGlobalUsingsDiagnostic(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree?.FilePath.EndsWith(".__globals__.cs", StringComparison.Ordinal) == true;

    private static bool TryResolveStrategyKind(Type type, out StrategyKind kind)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (string.Equals(current.Name, nameof(StrategyBase), StringComparison.Ordinal))
            {
                kind = StrategyKind.ChartBar;
                return true;
            }

            if (string.Equals(current.Name, nameof(ScannerStrategyBase), StringComparison.Ordinal))
            {
                kind = StrategyKind.MultiSymbolScanner;
                return true;
            }
        }

        kind = default;
        return false;
    }
}