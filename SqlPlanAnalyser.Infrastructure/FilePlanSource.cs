using System.IO;
using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.ShowPlan;

namespace SqlPlanAnalyser.Infrastructure;

public sealed class FilePlanSource : IPlanSource
{
    public Task<ExecutionPlan> LoadAsync(string path, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await ShowPlanParser.ParseAsync(input, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
}
