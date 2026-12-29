using System.ComponentModel;
using System.Windows;

namespace SqlPlanAnalyser.Wpf;

public partial class OperatorXmlWindow : Window
{
    private readonly OperatorXmlViewModel viewModel = new();

    public bool StatementMode { get; }

    public OperatorXmlWindow(MainViewModel main, bool statementMode = false)
    {
        InitializeComponent();
        StatementMode = statementMode;
        if (statementMode)
        {
            Title = "Statement XML";
            IncludeChildrenBox.Visibility = Visibility.Collapsed;
        }
        DataContext = viewModel;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(viewModel.Xml)) return;
            OperatorEditor.Text = viewModel.Xml;
            OperatorEditor.ScrollToHome();
        };
        void FollowSelection(object? sender, PropertyChangedEventArgs args)
        {
            if (statementMode && args.PropertyName == nameof(main.Statement)) viewModel.Statement = main.Statement;
            if (!statementMode && args.PropertyName == nameof(main.SelectedRow)) viewModel.Selection = main.SelectedRow?.Operator;
        }
        main.PropertyChanged += FollowSelection;
        if (statementMode) viewModel.Statement = main.Statement;
        else viewModel.Selection = main.SelectedRow?.Operator;
        Closed += (_, _) =>
        {
            main.PropertyChanged -= FollowSelection;
            viewModel.RefreshCommand.Cancel();
        };
    }
}
