using System.Windows;
using SqlPlanAnalyser.Infrastructure;

namespace SqlPlanAnalyser.Wpf;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var model = new MainViewModel(new WindowsPlanPicker(), new FilePlanSource(), new WindowsSqlSource());
        MainWindow = new MainWindow(model);
        MainWindow.Show();
    }
}
