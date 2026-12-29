using System.ComponentModel;
using System.Windows;
using ICSharpCode.AvalonEdit;

namespace SqlPlanAnalyser.Wpf;

public partial class SqlWindow : Window
{
    private readonly MainViewModel model;
    private readonly SqlColourizer colouring = new();
    private int match;

    public SqlWindow(MainViewModel model)
    {
        InitializeComponent();
        this.model = model;
        DataContext = model;
        SqlEditor.TextArea.TextView.LineTransformers.Add(colouring);
        SqlEditor.Text = model.SqlText;
        colouring.Tokens = model.Navigation?.Tokens ?? [];
        model.PropertyChanged += OnModelChanged;
        Closed += (_, _) => model.PropertyChanged -= OnModelChanged;
        Loaded += (_, _) => RevealSource();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(model.SqlText)) SqlEditor.Text = model.SqlText;
        if (args.PropertyName == nameof(model.Navigation))
        {
            colouring.Tokens = model.Navigation?.Tokens ?? [];
            SqlEditor.TextArea.TextView.Redraw();
        }
        if (args.PropertyName == nameof(model.SqlTarget)) RevealSource();
    }

    public void RevealSource()
    {
        var link = model.SqlTarget;
        colouring.Target = link;
        SqlEditor.TextArea.TextView.Redraw();
        match = -1;
        MatchCount.Text = "";
        if (link.HasCandidates && link.Length == 0) Move(1);
        else SelectText(SqlEditor, link.Start, link.Length);
    }

    private void Move(int direction)
    {
        var ranges = model.SqlTarget.Candidates;
        if (ranges.Count == 0) return;
        if (match < 0 && direction < 0) match = 0;
        match = (match + direction + ranges.Count) % ranges.Count;
        MatchCount.Text = $"{match + 1} of {ranges.Count}";
        var location = SqlEditor.Document.GetLocation(ranges[match].Start);
        SqlEditor.Select(ranges[match].Start, 0);
        SqlEditor.ScrollTo(location.Line, location.Column);
    }

    private void PreviousMatch(object sender, RoutedEventArgs e) => Move(-1);
    private void NextMatch(object sender, RoutedEventArgs e) => Move(1);
    private void ShowSqlTarget(object sender, RoutedEventArgs e) => RevealSource();

    private void ShowColumn(object sender, RoutedEventArgs e)
    {
        if (model.SqlTarget is { HasColumn: true } link)
            SelectText(SqlEditor, link.ColumnStart, link.ColumnLength);
    }

    private static void SelectText(TextEditor editor, int start, int length)
    {
        if (start < 0 || length < 0 || start + length > editor.Document.TextLength) return;
        editor.Select(start, length);
        if (length == 0) return;
        var location = editor.Document.GetLocation(start);
        editor.ScrollTo(location.Line, location.Column);
    }
}
