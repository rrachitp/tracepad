using System.Text;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Tracepad.App.Kit;

public static class FileSaver
{
    public static async Task<bool> SaveTextAsync(Control owner, string suggestedName, string content)
    {
        var storage = TopLevel.GetTopLevel(owner)?.StorageProvider;
        if (storage is null || !storage.CanSave)
        {
            return false;
        }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggestedName,
            DefaultExtension = "csv",
            FileTypeChoices = [new FilePickerFileType("CSV file") { Patterns = ["*.csv"] }],
        });
        if (file is null)
        {
            return false;
        }

        await using var stream = await file.OpenWriteAsync();
        stream.SetLength(0);
        var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(content)).ToArray();
        await stream.WriteAsync(bytes);
        return true;
    }
}
