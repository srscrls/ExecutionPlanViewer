using Microsoft.Win32;
using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Infrastructure;

public sealed class WindowsPlanPicker : IPlanPicker
{
    public string? ChooseFile()
    {
        var dialog = new OpenFileDialog { Filter = "SQL Server execution plans (*.sqlplan)|*.sqlplan" };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
