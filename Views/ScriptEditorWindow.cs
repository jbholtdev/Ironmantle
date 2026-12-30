using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using AvaloniaEdit;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using AvaloniaEdit.Search;
using Ironmantle.Controls;
using Ironmantle.Scripting;
using Ironmantle.Services;

namespace Ironmantle.Views;

/// <summary>Edits one script. The first save keeps a copy of the version you opened.</summary>
public sealed class ScriptEditorWindow : Window
{
    private readonly TextEditor _editor;
    private readonly SearchPanel _search;
    private readonly TextBlock _note = new() { Foreground = HudTheme.Dim, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _place = new() { Foreground = HudTheme.Dim, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _question = new() { IsVisible = false, Background = HudTheme.Solid("#3A2A14"), BorderBrush = HudTheme.Brass, BorderThickness = new Thickness(0, 1), Padding = new Thickness(10, 6) };
    private readonly Border _mistakes = new() { IsVisible = false, Background = HudTheme.Solid("#12161B"), BorderBrush = HudTheme.Brass, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(6, 4), MaxHeight = 190 };
    private CodeAssist? _assist;
    private string? _wrong;
    private Encoding _encoding = new UTF8Encoding(false);
    private DateTime _diskTime;
    private bool _backedUp;
    private bool _closing;

    public ScriptEditorWindow(string path)
    {
        FilePath = path;
        Width = 940;
        Height = 900;
        MinWidth = 480;
        MinHeight = 300;
        Background = HudTheme.Ground;

        _editor = new TextEditor
        {
            ShowLineNumbers = true,
            FontFamily = HudTheme.Mono,
            FontSize = 14,
            Background = HudTheme.Solid("#0B0E13"),
            Foreground = HudTheme.Ink,
            LineNumbersForeground = HudTheme.Solid("#5E6875"),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            SyntaxHighlighting = Highlighting(path)
        };
        _editor.Options.ConvertTabsToSpaces = true;
        _editor.Options.IndentationSize = CSharpScripts.IsOne(path) ? 4 : 2;
        _editor.Options.AllowScrollBelowDocument = false;
        _editor.Options.EnableHyperlinks = false;
        _editor.Options.EnableEmailHyperlinks = false;
        _editor.Options.HighlightCurrentLine = true;
        _editor.TextArea.TextView.CurrentLineBackground = HudTheme.Solid("#141A21");
        _editor.TextArea.TextView.CurrentLineBorder = new Pen(HudTheme.Clear);
        _editor.TextArea.SelectionBrush = HudTheme.Solid("#5A6B5A36");
        _editor.TextArea.SelectionForeground = null;
        _editor.TextArea.Caret.PositionChanged += (_, _) => ShowPlace();
        _editor.TextChanged += (_, _) => ShowTitle();
        _search = SearchPanel.Install(_editor);

        var save = HudTheme.FlatButton("Save", () => _ = SaveAsync(), "login-primary");
        var find = HudTheme.FlatButton("Find", () => _search.Open(), "login-secondary");
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto,Auto,*,Auto"), ColumnSpacing = 8, Margin = new Thickness(8, 6) };
        var compile = HudTheme.FlatButton("Compile", Compile, "login-secondary");
        compile.IsVisible = CSharpScripts.IsOne(path);
        ToolTip.SetTip(compile, "Checks the whole script without running it (Ctrl+B)");
        var help = HudTheme.FlatButton("Help", () => HelpAsked?.Invoke(), "login-secondary");
        help.IsVisible = compile.IsVisible;
        ToolTip.SetTip(help, "The guide to C# scripts");
        var form = HudTheme.FlatButton("Form", () => _ = BuildFormAsync(), "login-secondary");
        form.IsVisible = compile.IsVisible || IsRuby(path);
        ToolTip.SetTip(form, "Draw a form for this script, or change the one it has");
        Control[] cells = [save, compile, form, find, help, _note, _place];
        for (var i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            bar.Children.Add(cells[i]);
        }

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        Grid.SetRow(_question, 1);
        Grid.SetRow(_editor, 2);
        Grid.SetRow(_mistakes, 3);
        root.Children.AddRange([bar, _question, _editor, _mistakes]);
        Content = root;

        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Read();
        Opened += (_, _) => _editor.TextArea.Focus();
        if (CSharpScripts.IsOne(path))
        {
            _editor.TextArea.IndentationStrategy = new AvaloniaEdit.Indentation.CSharp.CSharpIndentationStrategy(_editor.Options);
            Opened += (_, _) =>
            {
                _assist = new CodeAssist(_editor, ShowWrong);
                _assist.Checked += OnChecked;
            };
            Closed += (_, _) => _assist?.Dispose();
        }
    }

    public string FilePath { get; }

    public event Action? HelpAsked;

    public TextEditor Editor => _editor;

    internal CodeAssist? Assist => _assist;

    /// <summary>The first error in a C# script, or what may go wrong, in place of whatever the note said.</summary>
    private void ShowWrong(string? problem, bool hint = false)
    {
        if (problem is not null || _wrong is not null)
        {
            _note.Text = problem ?? FilePath;
            _note.Foreground = problem is null ? HudTheme.Dim : HudTheme.Solid(hint ? "#F2CF5B" : "#FF8A7A");
            ToolTip.SetTip(_note, problem);
        }

        _wrong = problem;
    }

    private void Compile()
    {
        ShowWrong(null);
        _note.Text = "Compiling...";
        _note.Foreground = HudTheme.Dim;
        _assist?.Compile();
    }

    /// <summary>The list opens when you compile, and from then on follows what you type until nothing is wrong.</summary>
    private void OnChecked(IReadOnlyList<CodeProblem> problems, bool compiled)
    {
        if (compiled)
        {
            ShowWrong(problems.Count == 0 ? null : problems.Count == 1 ? "1 error" : $"{problems.Count} errors");
            if (problems.Count == 0)
            {
                _note.Text = _editor.IsModified ? "No errors. Save it before you run it." : "No errors.";
                _note.Foreground = HudTheme.Solid("#7FE3CD");
            }
        }
        else if (!_mistakes.IsVisible)
        {
            return;
        }

        var rows = new StackPanel();
        foreach (var problem in problems)
        {
            var row = new Button
            {
                Classes = { "hud-row" },
                Content = new TextBlock { Text = $"Line {problem.Line}: {problem.Message}", Foreground = HudTheme.Ink, TextWrapping = TextWrapping.Wrap }
            };
            row.Click += (_, _) => GoTo(problem.Start);
            rows.Children.Add(row);
        }

        _mistakes.Child = new ScrollViewer { Content = rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _mistakes.IsVisible = problems.Count > 0;
    }

    private static bool IsRuby(string path) => Path.GetExtension(path).ToLowerInvariant() is ".lic" or ".rb";

    /// <summary>For tests: the form builder, while it is open.</summary>
    internal FormBuilderWindow? Builder { get; private set; }

    /// <summary>Opens the form the caret is in, the first one, or a new one.</summary>
    internal async Task BuildFormAsync()
    {
        if (_editor.IsReadOnly || Builder is not null)
        {
            return;
        }

        var script = _editor.Text;
        var (forms, problems) = FormText.Read(script, IsRuby(FilePath));
        if (problems.Count > 0)
        {
            // The builder would lose what it can't read.
            GoTo(problems[0].Start);
            _note.Text = $"Line {problems[0].Line}: {problems[0].Message} Fix this first, then press Form again.";
            _note.Foreground = HudTheme.Solid("#FF8A7A");
            return;
        }

        var here = forms.Find(form => _editor.CaretOffset >= form.Start && _editor.CaretOffset <= form.End);
        Builder = new FormBuilderWindow(script, IsRuby(FilePath), here?.Name);
        Builder.Saved += (text, at) =>
        {
            Replace(text);
            if (at is { } place)
            {
                GoTo(place);
            }

            _note.Text = "The form is in your script. Save the script to keep it.";
            _note.Foreground = HudTheme.Dim;
        };
        try
        {
            await Builder.ShowDialog(this);
        }
        finally
        {
            Builder = null;
        }
    }

    /// <summary>Only what is different, so the rest keeps its place, and one Ctrl+Z takes it back.</summary>
    private void Replace(string text)
    {
        var now = _editor.Text;
        var most = Math.Min(now.Length, text.Length);
        var (same, end) = (0, 0);
        while (same < most && now[same] == text[same])
        {
            same++;
        }

        while (end < most - same && now[^(end + 1)] == text[^(end + 1)])
        {
            end++;
        }

        if (same + end < now.Length || same + end < text.Length)
        {
            _editor.Document.Replace(same, now.Length - same - end, text[same..^end]);
        }
    }

    private void GoTo(int at)
    {
        _editor.CaretOffset = Math.Min(at, _editor.Document.TextLength);
        _editor.ScrollTo(_editor.TextArea.Caret.Line, _editor.TextArea.Caret.Column);
        _editor.TextArea.Focus();
    }

    /// <summary>For tests.</summary>
    internal Border Mistakes => _mistakes;

    internal string? Note => _note.Text;

    /// <summary>The file was written.</summary>
    public event Action? Saved;

    private static IHighlightingDefinition? Highlighting(string path)
    {
        var name = Path.GetExtension(path).ToLowerInvariant() is ".lic" or ".rb" ? "ruby" : CSharpScripts.IsOne(path) ? "csharp" : "typed";
        using var stream = AssetLoader.Open(new Uri($"avares://Ironmantle/Assets/{name}.xshd"));
        using var reader = XmlReader.Create(stream);
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

    private void Read()
    {
        try
        {
            var bytes = File.ReadAllBytes(FilePath);
            _diskTime = File.GetLastWriteTimeUtc(FilePath);
            string text;
            if (bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble))
            {
                _encoding = new UTF8Encoding(true);
                text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            }
            else
            {
                try
                {
                    _encoding = new UTF8Encoding(false, throwOnInvalidBytes: true);
                    text = _encoding.GetString(bytes);
                }
                catch (DecoderFallbackException)
                {
                    // An old script in another encoding: keep every byte as it is.
                    _encoding = Encoding.Latin1;
                    text = _encoding.GetString(bytes);
                }
            }

            _editor.Text = text;
            _editor.Document.FileName = FilePath;
            _editor.Document.UndoStack.ClearAll();
            _editor.IsModified = false;
            _note.Text = FilePath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _editor.IsReadOnly = true;
            _note.Text = $"Could not open the file: {ex.Message}";
        }

        ShowTitle();
        ShowPlace();
    }

    private void ShowTitle() => Title = $"{(_editor.IsModified ? "* " : string.Empty)}{Path.GetFileName(FilePath)} - Ironmantle script editor";

    private void ShowPlace() => _place.Text = $"Line {_editor.TextArea.Caret.Line}, column {_editor.TextArea.Caret.Column}";

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            _ = SaveAsync();
        }
        else if (e.Key == Key.B && e.KeyModifiers == KeyModifiers.Control && CSharpScripts.IsOne(FilePath))
        {
            e.Handled = true;
            Compile();
        }
    }

    public async Task<bool> SaveAsync(bool overwrite = false)
    {
        if (_editor.IsReadOnly)
        {
            return false;
        }

        if (!overwrite && File.Exists(FilePath) && File.GetLastWriteTimeUtc(FilePath) != _diskTime)
        {
            Ask(
                "This script changed on disk since you opened it, perhaps from an update.",
                ("Save mine anyway", () => _ = SaveAsync(overwrite: true)),
                ("Load the new one", () =>
                {
                    _backedUp = false;
                    Read();
                }),
                ("Cancel", () => { }));
            return false;
        }

        try
        {
            var body = _editor.Text;
            if (_encoding is not UTF8Encoding && !CanEncode(_encoding, body))
            {
                _encoding = new UTF8Encoding(false);
            }

            if (File.Exists(FilePath) && (!_backedUp || overwrite))
            {
                LichScripts.BackUp(FilePath);
                _backedUp = true;
            }

            AppPaths.WriteWhole(FilePath, [.. _encoding.GetPreamble(), .. _encoding.GetBytes(body)]);
            _diskTime = File.GetLastWriteTimeUtc(FilePath);
            _editor.IsModified = false;
            ShowTitle();
            _note.Text = $"Saved at {DateTime.Now:HH:mm:ss}. A running script keeps its old code until you restart it.";
            Saved?.Invoke();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EncoderFallbackException)
        {
            _note.Text = $"Not saved: {ex.Message}";
            return false;
        }

        static bool CanEncode(Encoding encoding, string text) => encoding.GetString(encoding.GetBytes(text)) == text;
    }

    private void Ask(string question, params (string Text, Action Pick)[] answers)
    {
        var row = new WrapPanel();
        row.Children.Add(new TextBlock { Text = question, Foreground = HudTheme.Gold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) });
        foreach (var (text, pick) in answers)
        {
            var button = HudTheme.FlatButton(text, () =>
            {
                _question.IsVisible = false;
                pick();
            }, "login-secondary");
            button.Margin = new Thickness(0, 0, 6, 0);
            row.Children.Add(button);
        }

        _question.Child = row;
        _question.IsVisible = true;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closing || !_editor.IsModified)
        {
            return;
        }

        e.Cancel = true;
        Activate();
        Ask(
            "You have unsaved changes.",
            ("Save and close", async () =>
            {
                if (await SaveAsync())
                {
                    Close();
                }
            }),
            ("Close without saving", () =>
            {
                _closing = true;
                Close();
            }),
            ("Keep editing", () => { }));
    }
}
