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
        ConfigureColumns(model);
        Graph.NodeClicked += model.SelectNode;
        Graph.SqlRequested += op =>
        {
            model.SelectNode(op);
            ShowSql();
        };
        RankList.PreviewMouseDoubleClick += (_, args) =>
        {
            if (args.ChangedButton != MouseButton.Left || args.OriginalSource is not DependencyObject source ||
                ItemsControl.ContainerFromElement(RankList, source) is not ListBoxItem { DataContext: RankedOperator entry })
                return;
            model.SelectNode(entry.Row.Operator);
            ShowSql();
            args.Handled = true;
        };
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

        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.Layout))
            {
                Graph.SetLayout(model.Layout);
                Minimap.SetLayout(model.Layout);
            }
            if (args.PropertyName == nameof(model.Findings)) Graph.SetFindings(model.Findings);
            if (args.PropertyName == nameof(model.AllRows)) Graph.SetWeights(model.AllRows);
            if (args.PropertyName == nameof(model.Ranking)) Graph.SetMetrics(model.Ranking, model.ActiveMetric.DisplayName);
            if (args.PropertyName == nameof(model.SelectedRow))
            {
                PropertyScroll.ScrollToTop();
                Graph.Select(model.SelectedRow?.Operator);
                Minimap.Select(model.SelectedRow?.Operator);
            }
            if (args.PropertyName == nameof(model.SelectedRank))
                Dispatcher.InvokeAsync(() =>
                {
                    if (model.SelectedRow is { } row) OperatorGrid.ScrollIntoView(row);
                    if (model.SelectedRank is { } rank) RankList.ScrollIntoView(rank);
                }, DispatcherPriority.Loaded);
        };
        DataContext = model;
    }

    private SqlWindow? sqlWindow;

    private void OpenSql(object sender, RoutedEventArgs e) => ShowSql();

    private void ShowSql()
    {
        if (sqlWindow == null)
        {
            sqlWindow = new SqlWindow((MainViewModel)DataContext) { Owner = this };
            sqlWindow.Closed += (_, _) => sqlWindow = null;
            sqlWindow.Show();
        }
        else
        {
            if (sqlWindow.WindowState == WindowState.Minimized) sqlWindow.WindowState = WindowState.Normal;
            sqlWindow.Activate();
            sqlWindow.RevealSource();
        }
    }

    private OperatorXmlWindow? operatorWindow;

    private void OpenOperatorXml(object sender, RoutedEventArgs e)
    {
        if (operatorWindow == null)
        {
            operatorWindow = new OperatorXmlWindow((MainViewModel)DataContext) { Owner = this };
            operatorWindow.Closed += (_, _) => operatorWindow = null;
            operatorWindow.Show();
        }
        else
        {
            if (operatorWindow.WindowState == WindowState.Minimized) operatorWindow.WindowState = WindowState.Normal;
            operatorWindow.Activate();
        }
    }

    private PlanXmlWindow? xmlWindow;

    private void OpenXml(object sender, RoutedEventArgs e)
    {
        if (xmlWindow == null)
        {
            xmlWindow = new PlanXmlWindow((MainViewModel)DataContext) { Owner = this };
            xmlWindow.Closed += (_, _) => xmlWindow = null;
            xmlWindow.Show();
        }
        else
        {
            if (xmlWindow.WindowState == WindowState.Minimized) xmlWindow.WindowState = WindowState.Normal;
            xmlWindow.Activate();
        }
    }

    private GridLength inspectorWidth = new(3, GridUnitType.Star);

    private void ToggleInspector(object sender, RoutedEventArgs e)
    {
        bool properties = sender == PropertiesToggle && PropertiesToggle.IsChecked == true;
        bool findings = sender == FindingsToggle && FindingsToggle.IsChecked == true;
        PropertiesToggle.IsChecked = properties;
        FindingsToggle.IsChecked = findings;
        PropertiesPanel.Visibility = properties ? Visibility.Visible : Visibility.Collapsed;
        FindingsPanel.Visibility = findings ? Visibility.Visible : Visibility.Collapsed;
        if (InspectorColumn.Width.Value > 0) inspectorWidth = InspectorColumn.Width;
        InspectorSplitter.Visibility = properties || findings ? Visibility.Visible : Visibility.Collapsed;
        InspectorColumn.MinWidth = properties || findings ? 240 : 0;
        InspectorColumn.Width = properties || findings ? inspectorWidth : new GridLength(0);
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

    private GridLength sourceHeight = new(2, GridUnitType.Star);

    private void ToggleSource(object sender, RoutedEventArgs e)
    {
        bool show = StatisticsToggle.IsChecked == true;
        if (SourceRow.Height.Value > 0) sourceHeight = SourceRow.Height;
        StatisticsPanel.Visibility = SourceSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        SourceGap.Height = new GridLength(show ? 9 : 0);
        SourceRow.MinHeight = show ? 125 : 0;
        SourceRow.Height = show ? sourceHeight : new GridLength(0);
    }

    private void ShowTimings(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || model.Statements.Count == 0) return;
        var dialog = new TimingsWindow(model.Statements, model.Statement, model.EstimateInclusiveRows) { Owner = this };
        if (dialog.ShowDialog() == true && model.Statements.Contains(dialog.SelectedStatement!))
        {
            model.Statement = dialog.SelectedStatement;
            ShowSql();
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

    private void ConfigureColumns(MainViewModel model)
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
            void UpdateVisibility()
            {
                var show = model.EstimatedOnly ? column == CostColumn : toggle.IsChecked;
                column.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }
            toggle.Checked += (_, _) => UpdateVisibility();
            toggle.Unchecked += (_, _) => UpdateVisibility();
            model.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(model.EstimatedOnly)) UpdateVisibility();
            };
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
