using Microsoft.Win32;

namespace Accounting.Wpf.Helpers;

public static class ExportDialogHelper
{
    public static string? PromptSavePath(string defaultFileName, string extension, string filter)
    {
        var dialog = new SaveFileDialog
        {
            FileName = defaultFileName,
            DefaultExt = extension,
            Filter = filter,
            AddExtension = true
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
