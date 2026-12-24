using System.Windows;
using Microsoft.Win32;
using QuantTrading.Charts.Settings;

namespace QuantTrading.Desktop;

public sealed class WpfNativeFileDialog : INativeFileDialog
{
    public string? OpenFile(string? title, string? filter)
    {
        return Invoke(() =>
        {
            var dialog = new OpenFileDialog
            {
                Title = string.IsNullOrWhiteSpace(title) ? "Open file" : title,
                Filter = string.IsNullOrWhiteSpace(filter) ? "All files (*.*)|*.*" : filter,
                CheckFileExists = true,
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        });
    }

    public string? OpenFolder(string? title)
    {
        return Invoke(() =>
        {
            var dialog = new OpenFolderDialog
            {
                Title = string.IsNullOrWhiteSpace(title) ? "Open folder" : title,
            };
            return dialog.ShowDialog() == true ? dialog.FolderName : null;
        });
    }

    private static string? Invoke(Func<string?> action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            return action();
        }

        return dispatcher.Invoke(action);
    }
}
