using Microsoft.Win32;
using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Infrastructure;

public sealed class WindowsPlanPicker : IPlanPicker
{
    public string? ChooseFile()
    {
        var dialog = new OpenFileDialog { Filter = "SQL Server execution plans (*.sqlplan, *.xml)|*.sqlplan;*.xml" };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
