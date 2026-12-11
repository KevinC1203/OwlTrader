using System.Security.Cryptography;
using System.Text.Json;

namespace QuantTrading.Domain.Tests;

public sealed class GoldenFixtureIntegrityTests
{
    private static string GoldenRoot =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "fixtures", "golden"));

    [Fact]
    public void REQ010_AC02_manifest_file_hashes_match_disk()
    {
        var manifestPath = Path.Combine(GoldenRoot, "manifest.json");
        Assert.True(File.Exists(manifestPath), $"Missing manifest: {manifestPath}");

        using var stream = File.OpenRead(manifestPath);
        using var doc = JsonDocument.Parse(stream);
        var files = doc.RootElement.GetProperty("files");

        foreach (var entry in files.EnumerateArray())
        {
            var relativePath = entry.GetProperty("path").GetString();
            var expectedHash = entry.GetProperty("sha256").GetString();
            Assert.False(string.IsNullOrWhiteSpace(relativePath));
            Assert.False(string.IsNullOrWhiteSpace(expectedHash));

            var fullPath = Path.Combine(GoldenRoot, relativePath!);
            Assert.True(File.Exists(fullPath), $"Missing fixture file: {relativePath}");

            var actualHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fullPath))).ToLowerInvariant();
            Assert.Equal(expectedHash, actualHash);
        }
    }
}