using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Ironmantle.Models;

namespace Ironmantle.Controls;

/// <summary>The parts of a form that hold other parts: groups, rows and tabs.</summary>
public sealed partial class ScriptPanelView
{
    private const double Gap = 5;

    private interface IHolder
    {
        /// <summary>Lets go of everything, so that it can be put somewhere else.</summary>
        void Empty();

        void Fill(IReadOnlyList<Part> parts);
    }

    /// <summary>One below the other, except those of the same line, which share it in equal widths.</summary>
    private sealed class Pile : StackPanel, IHolder
    {
        public Pile() => Spacing = Gap;

        public void Empty()
        {
            foreach (var row in Children.OfType<Grid>())
            {
                row.Children.Clear();
            }

            Children.Clear();
        }

        public void Fill(IReadOnlyList<Part> parts)
        {
            for (var i = 0; i < parts.Count;)
            {
                var line = parts[i].Control.Line;
                var together = line == 0 ? 1 : parts.Skip(i).TakeWhile(part => part.Control.Line == line).Count();
                var row = new Grid { ColumnSpacing = Gap };
                for (var column = 0; column < together; column++)
                {
                    row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                    var view = parts[i + column].View;
                    PutAt(view, 0, column, 1);
                    row.Children.Add(view);
                }

                Children.Add(row);
                i += together;
            }
        }
    }

    private static void PutAt(Control view, int row, int column, int span)
    {
        Grid.SetRow(view, row);
        Grid.SetColumn(view, column);
        Grid.SetColumnSpan(view, span);
    }

    /// <summary>Side by side. A width of 2 takes twice the room of a width of 1.</summary>
    private sealed class Row : Grid, IHolder
    {
        public Row() => ColumnSpacing = Gap;

        public void Empty() => Children.Clear();

        public void Fill(IReadOnlyList<Part> parts)
        {
            ColumnDefinitions.Clear();
            for (var i = 0; i < parts.Count; i++)
            {
                ColumnDefinitions.Add(new ColumnDefinition(Math.Max(1, parts[i].Control.Width), GridUnitType.Star));
                PutAt(parts[i].View, 0, i, 1);
                Children.Add(parts[i].View);
            }
        }
    }

    /// <summary>A frame with its title in it. With more than one column, what it holds fills them line by line.</summary>
    private sealed class Group : Border, IHolder
    {
        private readonly TextBlock _title = new() { FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = HudTheme.Gold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly Grid _body = new() { ColumnSpacing = Gap, RowSpacing = Gap };
        private int _across = 1;

        public Group()
        {
            BorderBrush = HudTheme.BrassDark;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(4);
            Padding = new Thickness(7, 5, 7, 7);
            var pile = new StackPanel { Spacing = Gap };
            pile.Children.AddRange([_title, _body]);
            Child = pile;
        }

        public void Show(ScriptControl now)
        {
            _title.Text = now.Text;
            _title.IsVisible = !string.IsNullOrEmpty(now.Text);
            _across = Math.Clamp(now.Across, 1, 12);

            // The names are ink colors, far too bright to read on.
            Background = now.Color?.StartsWith('#') == true ? Ink(now.Color)
                : Ink(now.Color) is ISolidColorBrush ink ? new SolidColorBrush(ink.Color, 0.14) : null;
        }

        public void Empty() => _body.Children.Clear();

        public void Fill(IReadOnlyList<Part> parts)
        {
            _body.ColumnDefinitions.Clear();
            _body.RowDefinitions.Clear();
            for (var i = 0; i < _across; i++)
            {
                _body.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            }

            var (row, column) = (0, 0);
            foreach (var part in parts)
            {
                var span = Math.Clamp(part.Control.Width, 1, _across);
                if (column + span > _across)
                {
                    (row, column) = (row + 1, 0);
                }

                while (_body.RowDefinitions.Count <= row)
                {
                    _body.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                }

                PutAt(part.View, row, column, span);
                _body.Children.Add(part.View);
                column += span;
            }
        }
    }

    /// <summary>Shows one tab at a time. The others keep what is in them.</summary>
    private sealed class Tabs : DockPanel, IHolder
    {
        private readonly Action<string> _pick;
        private readonly Border _strip = new() { BorderBrush = HudTheme.BrassLine, BorderThickness = new Thickness(0, 0, 0, 1) };
        private readonly Panel _body = new() { Margin = new Thickness(0, Gap + 2, 0, 0) };
        private IReadOnlyList<Part> _parts = [];
        private string _open = string.Empty;

        public List<(string Id, Control View)> Heads { get; } = [];

        public Tabs(Action<string> pick)
        {
            _pick = pick;
            SetDock(_strip, Dock.Top);
            Children.AddRange([_strip, _body]);
        }

        public void Open(string id)
        {
            _open = id;
            ShowOpen();
        }

        public void Empty() => _body.Children.Clear();

        public void Fill(IReadOnlyList<Part> parts)
        {
            _parts = parts;
            _body.Children.AddRange(parts.Select(part => part.View));
            ShowOpen();
        }

        private void ShowOpen()
        {
            // The script may have hidden the open one.
            var open = _parts.FirstOrDefault(part => part.Control.Id == _open) ?? (_parts.Count > 0 ? _parts[0] : null);
            Control? front = null;
            Heads.Clear();
            foreach (var part in _parts)
            {
                var isOpen = part == open;
                part.View.IsVisible = isOpen;
                var tab = new Border
                {
                    Background = isOpen ? HudTheme.ActiveTab : HudTheme.Clear,
                    BorderBrush = isOpen ? HudTheme.Brass : HudTheme.Clear,
                    BorderThickness = new Thickness(0, 0, 0, 2),
                    Padding = new Thickness(10, 3),
                    Cursor = HudTheme.Hand,
                    IsEnabled = part.Control.Enabled,
                    Opacity = part.Control.Enabled ? 1 : 0.45,
                    Child = new TextBlock { Text = string.IsNullOrEmpty(part.Control.Text) ? part.Control.Id : part.Control.Text, FontSize = 14, Foreground = isOpen ? HudTheme.Gold : HudTheme.Dim }
                };
                ToolTip.SetTip(tab, part.Control.Hint);
                tab.PointerPressed += (_, e) =>
                {
                    if (e.GetCurrentPoint(tab).Properties.IsLeftButtonPressed && _open != part.Control.Id)
                    {
                        e.Handled = true;
                        Open(part.Control.Id);
                        _pick(part.Control.Id);
                    }
                };
                front = isOpen ? tab : front;
                Heads.Add((part.Control.Id, tab));
            }

            _strip.Child = new TabStrip(Heads.Select(head => head.View), front);
        }
    }
}
