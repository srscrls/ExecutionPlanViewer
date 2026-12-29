using System.ComponentModel;
using System.Windows;

namespace SqlPlanAnalyser.Wpf;

public partial class OperatorXmlWindow : Window
{
    private readonly OperatorXmlViewModel viewModel = new();

    public OperatorXmlWindow(MainViewModel main)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(viewModel.Xml)) return;
            OperatorEditor.Text = viewModel.Xml;
            OperatorEditor.ScrollToHome();
        };
        void FollowSelection(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(main.SelectedRow)) viewModel.Selection = main.SelectedRow?.Operator;
        }
        main.PropertyChanged += FollowSelection;
        viewModel.Selection = main.SelectedRow?.Operator;
        Closed += (_, _) =>
        {
            main.PropertyChanged -= FollowSelection;
            viewModel.RefreshCommand.Cancel();
        };
    }
}
