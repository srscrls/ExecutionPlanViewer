using System.Windows;
using System.Windows.Controls;
using ICSharpCode.AvalonEdit;
using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Wpf;

public partial class ExpressionCard : UserControl
{
    private readonly SqlColourizer colourizer = new();
    private CancellationTokenSource? pending;

    public bool IsExpanded
    {
        get => Details.IsExpanded;
        set => Details.IsExpanded = value;
    }

    public ExpressionCard()
    {
        InitializeComponent();
        Editor.TextArea.TextView.LineTransformers.Add(colourizer);
        DataContextChanged += (_, _) => Refresh(this, new RoutedEventArgs());
    }

    private void Stop(object sender, RoutedEventArgs e) => pending?.Cancel();

    private async void Refresh(object sender, RoutedEventArgs e)
    {
        if (e.RoutedEvent == Expander.ExpandedEvent && e.OriginalSource != Details) return;
        if (!IsLoaded || !Details.IsExpanded || DataContext is not ComputedExpression expression) return;
        pending?.Cancel();
        using var request = new CancellationTokenSource();
        pending = request;
        var navigation = ShowSource.Tag as SqlNavigation;
        ShowSource.IsEnabled = false;
        ShowSource.CommandParameter = null;
        SourceSummary.Text = navigation == null ? "SQL unavailable" : "Matching SQL...";
        int mode = Mode.SelectedIndex;
        CopyButton.IsEnabled = ExpandButton.IsEnabled = false;
        Editor.Text = "";
        Message.Text = expression.Notice ?? "";
        try
        {
            var (text, tokens) = await Task.Run(() =>
            {
                string value = mode switch
                {
                    1 => expression.Original,
                    2 => ExpressionText.Format(expression.Resolve(request.Token)),
                    _ => ExpressionText.Format(expression.Original)
                };
                request.Token.ThrowIfCancellationRequested();
                return (value, ExpressionText.Tokenize(value));
            }, request.Token);
            if (request.IsCancellationRequested) return;
            colourizer.Tokens = tokens;
            Editor.Text = text;
            CopyButton.IsEnabled = ExpandButton.IsEnabled = true;
            if (navigation == null) return;
            var link = await Task.Run(() => navigation.LocateFormula(expression, request.Token), request.Token);
            if (request.IsCancellationRequested || ShowSource.Tag != navigation) return;
            SourceSummary.Text = link.Message;
            ShowSource.CommandParameter = link;
            ShowSource.IsEnabled = link.Length > 0 || link.HasCandidates;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) { Message.Text = error.Message; }
        finally { if (pending == request) pending = null; }
    }

    private void Copy(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(Editor.Text); }
        catch (System.Runtime.InteropServices.ExternalException error) { Message.Text = error.Message; }
    }

    private void Expand(object sender, RoutedEventArgs e)
    {
        var editor = new TextEditor
        {
            IsReadOnly = true, WordWrap = true, FontFamily = Editor.FontFamily, FontSize = 16,
            Padding = new Thickness(14), Text = Editor.Text
        };
        editor.TextArea.TextView.LineTransformers.Add(new SqlColourizer { Tokens = colourizer.Tokens });
        new Window
        {
            Title = ((ComputedExpression)DataContext).Label, Owner = Window.GetWindow(this),
            Content = editor, Width = 840, Height = 540, WindowStartupLocation = WindowStartupLocation.CenterOwner
        }.Show();
    }
}
