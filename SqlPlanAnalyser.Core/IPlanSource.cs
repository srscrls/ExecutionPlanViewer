namespace SqlPlanAnalyser.Core;

public interface IPlanSource
{
    Task<ExecutionPlan> LoadAsync(string path, CancellationToken cancellationToken);
}
