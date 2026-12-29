using System;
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
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 8, Margin = new Thickness(8, 6) };
        Control[] cells = [save, find, _note, _place];
        for (var i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            bar.Children.Add(cells[i]);
        }

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        Grid.SetRow(_question, 1);
        Grid.SetRow(_editor, 2);
        root.Children.AddRange([bar, _question, _editor]);
        Content = root;

        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Read();
        Opened += (_, _) => _editor.TextArea.Focus();
        if (CSharpScripts.IsOne(path))
        {
            _editor.TextArea.IndentationStrategy = new AvaloniaEdit.Indentation.CSharp.CSharpIndentationStrategy(_editor.Options);
            Opened += (_, _) => _assist = new CodeAssist(_editor, ShowWrong);
            Closed += (_, _) => _assist?.Dispose();
        }
    }

    public string FilePath { get; }

    public TextEditor Editor => _editor;

    internal CodeAssist? Assist => _assist;

    /// <summary>The first error in a C# script, in place of whatever the note said.</summary>
    private void ShowWrong(string? problem)
    {
        if (problem is not null || _wrong is not null)
        {
            _note.Text = problem ?? FilePath;
            _note.Foreground = problem is null ? HudTheme.Dim : HudTheme.Solid("#FF8A7A");
            ToolTip.SetTip(_note, problem);
        }

        _wrong = problem;
    }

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
