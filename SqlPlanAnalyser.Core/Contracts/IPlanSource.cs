namespace SqlPlanAnalyser.Core;

public interface IPlanSource
{
    Task<ExecutionPlan> LoadClipboardAsync(CancellationToken cancellationToken);
    Task<ExecutionPlan> LoadAsync(string path, CancellationToken cancellationToken);
}
