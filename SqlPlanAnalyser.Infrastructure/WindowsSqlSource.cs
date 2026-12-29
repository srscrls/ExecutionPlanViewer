using System.IO;
using Microsoft.Win32;
using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Infrastructure;

public sealed class WindowsSqlSource : ISqlSource
{
    public async Task<string?> ChooseSqlAsync(CancellationToken token)
    {
        var dialog = new OpenFileDialog { Title = "Open procedure source", Filter = "SQL scripts (*.sql)|*.sql|Text files (*.txt)|*.txt" };
        if (dialog.ShowDialog() != true) return null;
        return await File.ReadAllTextAsync(dialog.FileName, token).ConfigureAwait(false);
    }

    public string ReadClipboard() => System.Windows.Clipboard.GetText();
}
