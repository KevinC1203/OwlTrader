namespace QuantTrading.Desktop.ChartsHost;

using System.IO;
using System.Net;
using System.Text;

/// <summary>
/// Builds readable HTML for chart host / WebView startup failures.
/// </summary>
public static class ChartHostStartupErrorPage
{
    public const string DefaultRecoveryCommand =
        "npm ci && npm run build";

    public static string RecoveryCommandForRepoRoot(string repoRoot) =>
        $"cd {Path.Combine(repoRoot, "src", "QuantTrading.Desktop", "charts-host")} && {DefaultRecoveryCommand}";

    public static string BuildHtml(
        string title,
        string reason,
        IEnumerable<string> checkedPaths,
        string recoveryCommand)
    {
        ArgumentException.ThrowIfNullOrEmpty(title);
        ArgumentException.ThrowIfNullOrEmpty(reason);
        ArgumentException.ThrowIfNullOrEmpty(recoveryCommand);

        var pathsHtml = new StringBuilder();
        foreach (var path in checkedPaths)
        {
            pathsHtml.Append("<li><code>")
                .Append(WebUtility.HtmlEncode(path))
                .Append("</code></li>");
        }

        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1" />
              <title>{{WebUtility.HtmlEncode(title)}}</title>
              <style>
                body { font-family: system-ui, Segoe UI, sans-serif; margin: 0; background: #1a1d23; color: #e8eaed; }
                main { max-width: 52rem; margin: 2rem auto; padding: 0 1.5rem; }
                h1 { font-size: 1.5rem; margin-bottom: 0.5rem; color: #f87171; }
                p { line-height: 1.5; }
                code, pre { font-family: ui-monospace, Consolas, monospace; font-size: 0.9rem; }
                pre { background: #0f1115; border: 1px solid #333; padding: 1rem; overflow-x: auto; border-radius: 6px; }
                ul { padding-left: 1.25rem; }
                li { margin: 0.35rem 0; }
              </style>
            </head>
            <body>
              <main>
                <h1>{{WebUtility.HtmlEncode(title)}}</h1>
                <p>{{WebUtility.HtmlEncode(reason)}}</p>
                <p><strong>Checked paths</strong></p>
                <ul>{{pathsHtml.ToString()}}</ul>
                <p><strong>Recovery</strong></p>
                <pre>{{WebUtility.HtmlEncode(recoveryCommand)}}</pre>
              </main>
            </body>
            </html>
            """;
    }
}