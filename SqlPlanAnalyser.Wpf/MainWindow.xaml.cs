using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SqlPlanAnalyser.Analysis;

namespace SqlPlanAnalyser.Wpf;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel model)
    {
        InitializeComponent();
        ConfigureColumns();
        Graph.NodeClicked += model.SelectNode;
        Graph.FoldRequested += op =>
        {
            model.SelectNode(op);
            if (model.SelectedRow?.Operator == op) model.ToggleSubtreeCommand.Execute(null);
        };
        Graph.ViewportChanged += Minimap.ShowViewport;
        Minimap.Navigate += Graph.NavigateTo;
        WeightRows.Click += (_, _) =>
        {
            Graph.WeightRows = WeightRows.IsChecked == true;
            Graph.InvalidateVisual();
        };
        Graph.ZoomChanged += scale => ZoomLabel.Text = scale < .01 ? $"{scale:P2}" : $"{scale:P0}";
        RankList.SelectionChanged += (_, _) =>
        {
            if (RankList.SelectedItem is RankedOperator selected)
                model.SelectedRow = selected.Row;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.F || Keyboard.Modifiers != ModifierKeys.Control) return;
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        };

        // AvalonEdit's Text property is not a dependency property.
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.Layout))
            {
                Graph.SetLayout(model.Layout);
                Minimap.SetLayout(model.Layout);
            }
            if (args.PropertyName == nameof(model.Findings)) Graph.SetFindings(model.Findings);
            if (args.PropertyName == nameof(model.AllRows)) Graph.SetWeights(model.AllRows);
            if (args.PropertyName == nameof(model.Ranking)) Graph.SetMetrics(model.Ranking, model.RankBy.DisplayName);
            if (args.PropertyName == nameof(model.SelectedRow))
            {
                Graph.Select(model.SelectedRow?.Operator);
                Minimap.Select(model.SelectedRow?.Operator);
            }
            if (args.PropertyName == nameof(model.OperatorXml)) XmlEditor.Text = model.OperatorXml;
            if (args.PropertyName == nameof(model.SelectedRank))
                Dispatcher.InvokeAsync(() =>
                {
                    if (model.SelectedRow is { } row) OperatorGrid.ScrollIntoView(row);
                    if (model.SelectedRank is { } rank) RankList.ScrollIntoView(rank);
                }, DispatcherPriority.Loaded);
        };
        DataContext = model;
    }

    private GridLength rankingWidth;

    private void ToggleRanking(object sender, RoutedEventArgs e)
    {
        var show = RankingToggle.IsChecked == true;
        if (!show) rankingWidth = RankingColumn.Width;
        RankingPanel.Visibility = RankingSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        RankingColumn.MinWidth = show ? 224 : 0;
        RankingColumn.Width = show ? rankingWidth : new GridLength(0);
    }

    private void ZoomIn(object sender, RoutedEventArgs e) => Graph.Zoom(1.25);
    private void ZoomOut(object sender, RoutedEventArgs e) => Graph.Zoom(.8);
    private void FitPlan(object sender, RoutedEventArgs e) => Graph.Fit();
    private void LocateNode(object sender, RoutedEventArgs e) => Graph.FocusSelection();

    private void ShowTimings(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || model.Statements.Count == 0) return;
        var dialog = new TimingsWindow(model.Statements) { Owner = this };
        if (dialog.ShowDialog() == true && model.Statements.Contains(dialog.SelectedStatement!))
        {
            model.Statement = dialog.SelectedStatement;
            StatementTab.IsSelected = true;
        }
    }

    private void EditThresholds(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model) return;
        var dialog = new ThresholdWindow(model.Thresholds) { Owner = this };
        if (dialog.ShowDialog() == true) model.ApplyThresholds(dialog.Result);
    }

    private void LocateFinding(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: DiagnosticFinding { Context.Row: { } row } } &&
            DataContext is MainViewModel model)
        {
            model.SelectNode(row.Operator);
            Graph.FocusSelection();
        }
    }

    private void ConfigureColumns()
    {
        var groups = new Dictionary<string, MenuItem>();
        var choices = new List<(MenuItem Toggle, string Group)>();
        foreach (var column in OperatorGrid.Columns)
        {
            if (column == IdColumn || column == PhysicalColumn) continue;
            var group = column.SortMemberPath.Split('.')[0] switch
            {
                "Timing" => "Timing",
                "Resources" => "Resources",
                _ => "Operator details"
            };
            if (!groups.TryGetValue(group, out var menu))
                groups[group] = menu = new MenuItem { Header = group };
            var toggle = new MenuItem
            {
                Header = column.Header, IsCheckable = true, IsChecked = true, StaysOpenOnClick = true
            };
            toggle.Checked += (_, _) => column.Visibility = Visibility.Visible;
            toggle.Unchecked += (_, _) => column.Visibility = Visibility.Collapsed;
            choices.Add((toggle, group));
            menu.Items.Add(toggle);
        }

        void AddPreset(string label, string? group)
        {
            var preset = new MenuItem { Header = label };
            preset.Click += (_, _) =>
            {
                foreach (var choice in choices)
                    choice.Toggle.IsChecked = group == null || choice.Group == group;
            };
            ColumnMenu.Items.Add(preset);
        }

        AddPreset("Show all columns", null);
        AddPreset("Timing only", "Timing");
        AddPreset("Resources only", "Resources");
        ColumnMenu.Items.Add(new Separator());
        foreach (var menu in groups.Values) ColumnMenu.Items.Add(menu);
    }
}
