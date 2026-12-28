using System.IO;
using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.ShowPlan;

namespace SqlPlanAnalyser.Infrastructure;

public sealed class FilePlanSource : IPlanSource
{
    public Task<ExecutionPlan> LoadClipboardAsync(CancellationToken cancellationToken)
    {
        var text = System.Windows.Clipboard.GetText();
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidDataException("Copy a ShowPlanXML document to the clipboard first.");
        return Task.Run(() => ShowPlanParser.ParseTextAsync(text, cancellationToken), cancellationToken);
    }

    public Task<ExecutionPlan> LoadAsync(string path, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await ShowPlanParser.ParseAsync(input, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
}
