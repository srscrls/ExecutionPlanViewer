namespace SqlPlanAnalyser.Core;

public interface ISqlSource
{
    Task<string?> ChooseSqlAsync(CancellationToken token);
    string ReadClipboard();
}
