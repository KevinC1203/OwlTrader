namespace QuantTrading.Charts.Settings;

public interface INativeFileDialog
{
    string? OpenFile(string? title, string? filter);

    string? OpenFolder(string? title);
}

public sealed class NullNativeFileDialog : INativeFileDialog
{
    public string? OpenFile(string? title, string? filter)
    {
        _ = title;
        _ = filter;
        return null;
    }

    public string? OpenFolder(string? title)
    {
        _ = title;
        return null;
    }
}
