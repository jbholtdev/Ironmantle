using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Ironmantle.Controls;
using Ironmantle.Scripting;
using Ironmantle.Services;

namespace Ironmantle.Views;

/// <summary>
/// Code completion and error marks for a C# script. The compiler that knows the answers runs in a process of its own,
/// which goes when the editor closes.
/// </summary>
internal sealed class CodeAssist : IBackgroundRenderer, IDisposable
{
    private static readonly IPen Wrong = new Pen(HudTheme.Solid("#FF5A5A"), 1.4);

    private readonly TextEditor _editor;
    private readonly Action<string?> _say;
    private readonly DispatcherTimer _pause = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly Dictionary<int, TextBlock> _abouts = [];
    private ScriptHostProcess? _host;
    private CompletionWindow? _list;
    private List<CodeProblem> _problems = [];
    private int _asked;
    private int _askedItems;
    private int _askedCheck;

    /// <summary>Say gets the first error, or null when there is none.</summary>
    public CodeAssist(TextEditor editor, Action<string?> say)
    {
        _editor = editor;
        _say = say;
        if (!CSharpScripts.On)
        {
            say("C# scripts are turned off under Menu > Game menu > Advanced, so there is no code completion.");
            return;
        }

        try
        {
            _host = new ScriptHostProcess(
                message => Dispatcher.UIThread.Post(() => OnAnswer(message)),
                _ => Dispatcher.UIThread.Post(() => _host = null));
        }
        catch (Exception ex) when (ex is IOException or Win32Exception)
        {
            say($"No code completion: {ex.Message}");
        }

        editor.TextArea.TextView.BackgroundRenderers.Add(this);
        editor.TextArea.TextEntering += OnEntering;
        editor.TextArea.TextEntered += OnEntered;
        editor.TextArea.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        editor.TextChanged += (_, _) =>
        {
            _pause.Stop();
            _pause.Start();
        };
        _pause.Tick += (_, _) =>
        {
            _pause.Stop();
            _host?.Tell(new ToHost { Do = "check", Id = _askedCheck = ++_asked, Code = _editor.Text });
        };
        _pause.Start();
    }

    internal CompletionWindow? List => _list;

    internal IReadOnlyList<CodeProblem> Problems => _problems;

    private static bool IsWord(char letter) => char.IsLetterOrDigit(letter) || letter == '_';

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            Ask(string.Empty);
        }
    }

    /// <summary>A dot or bracket takes the marked word too, if it goes on from what was typed.</summary>
    private void OnEntering(object? sender, TextInputEventArgs e)
    {
        if (_list is { } list && e.Text is "." or "(" or ";" && list.CompletionList.SelectedItem is { } item &&
            _editor.Document.GetText(list.StartOffset, Math.Max(0, _editor.CaretOffset - list.StartOffset)) is { Length: > 1 } typed &&
            item.Text.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
        {
            list.CompletionList.RequestInsertion(e);
        }
    }

    private void OnEntered(object? sender, TextInputEventArgs e)
    {
        var at = _editor.CaretOffset;
        if (e.Text is not { Length: 1 } text || (IsWord(text[0]) && (_list is not null || (at > 1 && IsWord(_editor.Document.GetCharAt(at - 2))))))
        {
            return;
        }

        if (text == "." || char.IsLetter(text[0]) || text[0] == '_')
        {
            Ask(text);
        }
    }

    private void Ask(string typed)
    {
        _list?.Close();
        _host?.Tell(new ToHost { Do = "complete", Id = _askedItems = ++_asked, Code = _editor.Text, At = _editor.CaretOffset, Typed = typed });
    }

    private void OnAnswer(FromHost answer)
    {
        switch (answer.Say)
        {
            case "items" when answer.Id == _askedItems && answer.Items is { Count: > 0 } items:
                Show(answer.Start, items);
                break;
            case "about" when _abouts.Remove(answer.Id, out var about) && answer.Text.Length > 0:
                about.Text = answer.Text;
                break;
            case "problems" when answer.Id == _askedCheck:
                _problems = answer.Problems ?? [];
                _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
                _say(_problems.Count == 0 ? null : $"Line {_problems[0].Line}: {_problems[0].Message}");
                break;
        }
    }

    private void Show(int start, List<CodeItem> items)
    {
        // Typing went on while the answer was on its way. That is fine as long as it is still the same word.
        var caret = _editor.CaretOffset;
        if (start > caret || caret > _editor.Document.TextLength || !_editor.Document.GetText(start, caret - start).All(IsWord))
        {
            return;
        }

        var list = new CompletionWindow(_editor.TextArea) { StartOffset = start, EndOffset = caret, Width = 340, MaxHeight = 320, CloseWhenCaretAtBeginning = false };
        for (var i = 0; i < items.Count; i++)
        {
            list.CompletionList.CompletionData.Add(new Choice(this, i, items[i]));
        }

        list.Closed += (_, _) =>
        {
            if (ReferenceEquals(_list, list))
            {
                _list = null;
            }
        };
        _list = list;
        list.Show();
        list.CompletionList.ApplyTemplate();
        if (caret > start)
        {
            list.CompletionList.SelectItem(_editor.Document.GetText(start, caret - start));
            // What is marked shows only after the list is laid out, but what is left in it is known now.
            if (list.CompletionList.ListBox is { ItemCount: 0 })
            {
                list.Close();
            }
        }
    }

    KnownLayer IBackgroundRenderer.Layer => KnownLayer.Selection;

    /// <summary>A wavy red line under what is wrong.</summary>
    void IBackgroundRenderer.Draw(TextView view, DrawingContext context)
    {
        if (!view.VisualLinesValid)
        {
            return;
        }

        var length = _editor.Document.TextLength;
        foreach (var problem in _problems.Where(problem => problem.Start <= length))
        {
            var start = Math.Min(problem.Start, Math.Max(0, length - 1));
            var end = Math.Min(length, Math.Max(problem.End, start + 1));
            foreach (var box in BackgroundGeometryBuilder.GetRectsForSegment(view, new TextSegment { StartOffset = start, EndOffset = end }))
            {
                var wave = new StreamGeometry();
                using (var draw = wave.Open())
                {
                    draw.BeginFigure(new Point(box.Left, box.Bottom - 1), isFilled: false);
                    var up = true;
                    for (var x = box.Left + 3; x < Math.Max(box.Right, box.Left + 7); x += 3, up = !up)
                    {
                        draw.LineTo(new Point(x, box.Bottom - (up ? 4 : 1)));
                    }

                    draw.EndFigure(isClosed: false);
                }

                context.DrawGeometry(null, Wrong, wave);
            }
        }
    }

    public void Dispose()
    {
        _pause.Stop();
        _list?.Close();
        _host?.Dispose();
        _host = null;
    }

    private sealed class Choice(CodeAssist owner, int index, CodeItem item) : ICompletionData
    {
        private TextBlock? _about;

        public IImage? Image => null;

        public string Text => item.Text;

        public object Content => new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = Mark, Foreground = Ink, Width = 14, TextAlignment = TextAlignment.Center, FontFamily = HudTheme.Mono },
                new TextBlock { Text = item.Shown, FontFamily = HudTheme.Mono }
            }
        };

        /// <summary>Asked for once the item is marked, and filled in when the answer comes.</summary>
        public object Description
        {
            get
            {
                if (_about is null)
                {
                    _about = new TextBlock { Text = item.Shown, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
                    var number = ++owner._asked;
                    owner._abouts[number] = _about;
                    owner._host?.Tell(new ToHost { Do = "describe", Id = number, At = index });
                }

                return _about;
            }
        }

        public double Priority => 0;

        private string Mark => item.Kind switch { "Method" or "ExtensionMethod" => "()", "Property" or "Field" => "=", "Keyword" => "k", "Local" or "Parameter" => "x", _ => "T" };

        private IBrush Ink => HudTheme.Solid(item.Kind switch { "Method" or "ExtensionMethod" => "#D3AB58", "Property" or "Field" => "#7FE3CD", "Keyword" => "#BFAAFF", "Local" or "Parameter" => "#8FBCFF", _ => "#95A0AF" });

        public void Complete(TextArea area, ISegment segment, EventArgs e) => area.Document.Replace(segment, item.Text);
    }
}
