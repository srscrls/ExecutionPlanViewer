using System.IO;
using System.Xml;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Wpf;

public partial class MainViewModel(IPlanPicker picker, IPlanSource source) : ObservableObject
{
    [ObservableProperty] private string status = "Open a .sqlplan file to inspect its statements.";
    [ObservableProperty] private IReadOnlyList<PlanStatement> statements = [];
    [ObservableProperty] private PlanStatement? statement;
    [ObservableProperty] private IReadOnlyList<OperatorTiming> rows = [];
    [ObservableProperty] private OperatorTiming? selectedRow;
    [ObservableProperty] private string details = "";
    [ObservableProperty] private string operatorXml = "";

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task OpenAsync(CancellationToken token)
    {
        var path = picker.ChooseFile();
        if (path == null) return;
        Status = "Reading " + path;
        try
        {
            var plan = await source.LoadAsync(path, token);
            token.ThrowIfCancellationRequested();
            Statements = plan.Statements;
            Statement = Statements[0];
            Status = $"{Path.GetFileName(path)}   ·   {Statements.Count} statements   ·   Build {plan.Build ?? "unknown"}";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = "Open cancelled. Previous plan retained.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or XmlException or UnauthorizedAccessException)
        {
            Status = $"Cannot open {path} — {ex.Message}";
        }
    }

    partial void OnStatementChanged(PlanStatement? value)
    {
        SelectedRow = null;
        Rows = [];
        AnalyseCommand.Execute(value);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task AnalyseAsync(PlanStatement? current, CancellationToken token)
    {
        if (current == null) return;
        try
        {
            var timings = await Task.Run(() => TimingAnalyser.AnalyseStatement(current, token), token);
            if (token.IsCancellationRequested || !ReferenceEquals(Statement, current)) return;
            Rows = timings;
            SelectedRow = Rows.FirstOrDefault();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer statement selection superseded this result.
        }
    }

    partial void OnSelectedRowChanged(OperatorTiming? value)
    {
        OperatorXml = "";
        Details = value == null ? "" : Describe(value);
        LoadXmlCommand.Execute(value?.Operator);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadXmlAsync(PlanOperator? op, CancellationToken token)
    {
        if (op == null) return;
        var xml = await Task.Run(op.ReadXml);
        if (!token.IsCancellationRequested && SelectedRow?.Operator == op) OperatorXml = xml;
    }

    private static string Describe(OperatorTiming row)
    {
        var op = row.Operator;
        var lines = new List<string>();
        void Add(string name, object? value) => lines.Add($"{name}    {value ?? "—"}");
        void AddMetric(string name, Metric<long> metric)
        {
            var label = metric.Reliability == MetricReliability.DirectlyReported ? "Reported" : metric.Reliability.ToString();
            var value = metric.Value is long ms ? $"{ms:N0} ms" : "—";
            Add(name, $"{value} · {label}");
            lines.Add(metric.UnavailableReason ?? metric.Provenance);
        }
        Add("Node", op.NodeId);
        Add("Parent", op.ParentId);
        Add("Physical", op.Physical);
        Add("Logical", op.Logical);
        lines.Add("");
        AddMetric("Self elapsed", row.Elapsed.SelfMs);
        AddMetric("Subtree elapsed", row.Elapsed.SubtreeMs);
        AddMetric("Reported elapsed", row.Elapsed.ReportedMs);
        if (row.LongestWorkerMs != null)
            AddMetric("Longest worker interval", row.LongestWorkerMs);
        AddMetric("Self CPU", row.Cpu.SelfMs);
        AddMetric("Subtree CPU", row.Cpu.SubtreeMs);
        AddMetric("Reported CPU", row.Cpu.ReportedMs);
        lines.Add("");
        Add("Database", op.Database);
        Add("Schema", op.Schema);
        Add("Table", op.Table);
        Add("Index", op.Index);
        Add("Parallel", op.Parallel);
        Add("Query DOP", op.Query?.DegreeOfParallelism);
        Add("Query CPU (ms)", op.Query?.CpuMs);
        Add("Query elapsed (ms)", op.Query?.ElapsedMs);
        Add("ExclusiveProfileTimeActive", op.Query?.ExclusiveProfileTimeActive);
        Add("Estimated mode", op.EstimatedMode);
        Add("Estimated rows", op.EstimatedRows);
        Add("Estimated rows read", op.EstimatedRowsRead);
        Add("Estimated rebinds", op.EstimatedRebinds);
        Add("Estimated rewinds", op.EstimatedRewinds);
        Add("Estimated CPU cost", op.EstimatedCpu);
        Add("Estimated I/O cost", op.EstimatedIo);
        Add("Estimated subtree cost", op.EstimatedSubtreeCost);
        Add("Output", string.Join(", ", op.OutputColumns));
        Add("Runtime records", op.Counters.Count);
        foreach (var counter in op.Counters)
        {
            lines.Add("");
            foreach (var pair in counter.Attributes) Add(pair.Key, pair.Value);
        }
        lines.AddRange(op.Warnings);
        lines.AddRange(op.Predicates);
        return string.Join(Environment.NewLine, lines);
    }
}
