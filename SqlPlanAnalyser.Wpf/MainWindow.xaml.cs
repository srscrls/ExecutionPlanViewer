using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.Visualisation;
using ICSharpCode.AvalonEdit;

namespace SqlPlanAnalyser.Wpf;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel model)
    {
        InitializeComponent();
        ConfigureColumns(model);
        var colouring = new SqlColourizer();
        SqlEditor.TextArea.TextView.LineTransformers.Add(colouring);
        void FollowCard(PlanOperator op)
        {
            model.SelectNode(op);
            if (FollowSql.IsChecked == true && SqlNavigation.Supports(op))
                ShowSource(true);
            RevealSource();
        }
        Graph.NodeClicked += FollowCard;
        RankList.PreviewMouseLeftButtonUp += (_, args) =>
        {
            if (args.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(RankList, source) is ListBoxItem { DataContext: RankedOperator entry })
                FollowCard(entry.Row.Operator);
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
            if (args.PropertyName == nameof(model.Ranking)) Graph.SetMetrics(model.Ranking, model.ActiveMetric.DisplayName);
            if (args.PropertyName == nameof(model.SelectedRow))
            {
                Graph.Select(model.SelectedRow?.Operator);
                Minimap.Select(model.SelectedRow?.Operator);
            }
            if (args.PropertyName == nameof(model.SqlText)) SqlEditor.Text = model.SqlText;
            if (args.PropertyName == nameof(model.Navigation))
            {
                colouring.Tokens = model.Navigation?.Tokens ?? [];
                SqlEditor.TextArea.TextView.Redraw();
            }
            if (args.PropertyName == nameof(model.SqlTarget))
            {
                colouring.Predicates = model.SqlTarget.Predicates;
                SqlEditor.TextArea.TextView.Redraw();
            }
            if (args.PropertyName is nameof(model.SqlTarget) or nameof(model.SelectedRow) or nameof(model.Statement))
                RevealSource();
            if (args.PropertyName == nameof(model.SelectedRank))
                Dispatcher.InvokeAsync(() =>
                {
                    if (model.SelectedRow is { } row) OperatorGrid.ScrollIntoView(row);
                    if (model.SelectedRank is { } rank) RankList.ScrollIntoView(rank);
                }, DispatcherPriority.Loaded);
        };
        DataContext = model;
    }

    private void RevealSource()
    {
        if (DataContext is not MainViewModel model) return;
        if (SqlPanel.Visibility == Visibility.Visible)
        {
            var link = model.SqlTarget;
            SelectText(SqlEditor, link.Start, link.Length);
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

    private static void SelectText(TextEditor editor, int start, int length)
    {
        if (start < 0 || length < 0 || start + length > editor.Document.TextLength) return;
        editor.Select(start, length);
        if (length == 0) return;
        var location = editor.Document.GetLocation(start);
        editor.ScrollTo(location.Line, location.Column);
    }

    private void ShowSqlTarget(object sender, RoutedEventArgs e) => RevealSource();

    private void ShowColumn(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel { SqlTarget: { HasColumn: true } link })
            SelectText(SqlEditor, link.ColumnStart, link.ColumnLength);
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
        bool sql = sender == SqlToggle;
        ShowSource((sql ? SqlToggle : StatisticsToggle).IsChecked == true ? sql : null);
    }

    private void ShowSource(bool? sql)
    {
        if (SourceRow.Height.Value > 0) sourceHeight = SourceRow.Height;
        SqlToggle.IsChecked = sql == true;
        StatisticsToggle.IsChecked = sql == false;
        SqlPanel.Visibility = sql == true ? Visibility.Visible : Visibility.Collapsed;
        StatisticsPanel.Visibility = sql == false ? Visibility.Visible : Visibility.Collapsed;
        SourceSplitter.Visibility = sql.HasValue ? Visibility.Visible : Visibility.Collapsed;
        SourceGap.Height = new GridLength(sql.HasValue ? 9 : 0);
        SourceRow.MinHeight = sql.HasValue ? 125 : 0;
        SourceRow.Height = sql.HasValue ? sourceHeight : new GridLength(0);
        if (sql == true) Dispatcher.InvokeAsync(RevealSource, DispatcherPriority.Loaded);
    }

    private void ShowTimings(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || model.Statements.Count == 0) return;
        var dialog = new TimingsWindow(model.Statements) { Owner = this };
        if (dialog.ShowDialog() == true && model.Statements.Contains(dialog.SelectedStatement!))
        {
            model.Statement = dialog.SelectedStatement;
            ShowSource(true);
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
