using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Wpf;

public partial class OperatorXmlViewModel : ObservableObject
{
    [ObservableProperty] private bool includeChildren;
    [ObservableProperty] private PlanOperator? selection;
    [ObservableProperty] private string xml = "";
    [ObservableProperty] private string status = "";

    partial void OnSelectionChanged(PlanOperator? value) => RefreshCommand.Execute(null);
    partial void OnIncludeChildrenChanged(bool value) => RefreshCommand.Execute(null);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RefreshAsync(CancellationToken token)
    {
        var op = Selection;
        var include = IncludeChildren;
        Xml = "";
        if (op == null)
        {
            Status = "Select an operator.";
            return;
        }
        Status = "Formatting operator XML…";
        try
        {
            var text = await Task.Run(() => include
                ? op.ReadSubtreeXml?.Invoke(token) ?? op.ReadXml()
                : op.ReadLocalXml?.Invoke(token), token);
            if (token.IsCancellationRequested || op != Selection || include != IncludeChildren) return;
            Xml = text ?? "";
            Status = text == null ? "Operator-only XML unavailable." :
                $"Node {op.NodeId?.ToString() ?? "—"} · {op.Physical} · {(include ? "Subtree" : "Operator only")}";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer selection superseded this request.
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidOperationException or ArgumentException)
        {
            if (!token.IsCancellationRequested) Status = ex.Message;
        }
    }
}
