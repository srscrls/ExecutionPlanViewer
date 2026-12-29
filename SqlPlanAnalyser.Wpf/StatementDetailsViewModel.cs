using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Wpf;

public partial class StatementDetailsViewModel(bool estimateInclusiveRows) : ObservableObject
{
    [ObservableProperty] private PlanStatement? statement;
    [ObservableProperty] private string summary = "Select a statement or wait.";

    partial void OnStatementChanged(PlanStatement? value) => RefreshCommand.Execute(null);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RefreshAsync(CancellationToken token)
    {
        var current = Statement;
        if (current == null)
        {
            Summary = "Select a statement or wait.";
            return;
        }
        Summary = "Reading statement details…";
        try
        {
            var text = await Task.Run(() => StatementDetails.Describe(current,
                ResourceAnalyser.AnalyseStatement(current, token, estimateInclusiveRows)), token);
            if (!token.IsCancellationRequested && ReferenceEquals(current, Statement)) Summary = text;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The selected statement changed or the window closed.
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or OverflowException)
        {
            if (!token.IsCancellationRequested) Summary = $"Cannot display statement details. {ex.Message}";
        }
    }
}
