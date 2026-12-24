using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>Your bounty at a glance: what, how many are left, where. Click it for the game's own words.</summary>
public sealed class BountyCard : UserControl
{
    private static readonly IBrush DoneInk = HudTheme.Solid("#7FD694");
    private static readonly IBrush FailedInk = HudTheme.Solid("#FF8C8C");

    private readonly ObservableCollection<FeedLineViewModel> _lines;
    private readonly GameState _game;
    private readonly StackPanel _body = new() { Margin = new Thickness(7, 3, 7, 5), Spacing = 2 };
    private string _task = string.Empty;
    private int _most;
    private bool _whole;
    private bool _waiting;

    public BountyCard(ObservableCollection<FeedLineViewModel> lines, GameState game)
    {
        _lines = lines;
        _game = game;
        Background = HudTheme.Clear;
        MaxWidth = 460;
        HorizontalAlignment = HorizontalAlignment.Left;
        Content = _body;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _lines.CollectionChanged += OnLines;
        _game.Changed += OnGame;
        Fill();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _lines.CollectionChanged -= OnLines;
        _game.Changed -= OnGame;
        base.OnDetachedFromVisualTree(e);
    }

    // The width the panel has, not the width the text would like.
    protected override Size MeasureOverride(Size available)
    {
        var size = base.MeasureOverride(available);
        return double.IsFinite(available.Width) ? size.WithWidth(Math.Min(available.Width, MaxWidth)) : size;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _whole = !_whole;
            Fill();
            e.Handled = true;
        }
    }

    private void OnGame(HudTopic topics)
    {
        if (topics.HasFlag(HudTopic.Objectives))
        {
            Fill();
        }
    }

    // The game empties the panel and sends it again; wait until it has done both.
    private void OnLines(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_waiting)
        {
            _waiting = true;
            Dispatcher.UIThread.Post(() =>
            {
                _waiting = false;
                Fill();
            });
        }
    }

    private void Fill()
    {
        var bounty = BountyReader.Read(string.Join(' ', _lines.Select(line => string.Concat(line.Segments.Select(segment => segment.Text)))));
        var listed = _game.Objectives.Find(item => item.IsBounty && item.Active);
        if (bounty.Text.Length == 0 && listed is not null)
        {
            // Listed, but not described yet.
            bounty = new Bounty(BountyState.Active, "Bounty", listed.Name, null, [], string.Empty);
        }

        // The words only say how many are left. The game's list has the total; until it comes, use the most we have seen.
        var task = bounty.Left is null ? string.Empty : $"{bounty.Kind}|{bounty.Target}|{string.Join('|', bounty.Facts)}";
        _most = task == _task ? Math.Max(_most, bounty.Left ?? 0) : bounty.Left ?? 0;
        _task = task;
        var goal = listed?.Tasks.Find(step => step.Max > 0);
        var counted = goal is not null && bounty.State == BountyState.Active && (bounty.Left ?? 0) <= goal.Max;
        var total = counted ? goal!.Max : _most;
        var done = counted ? Math.Max(goal!.Count, goal.Max - (bounty.Left ?? goal.Max)) : _most - (bounty.Left ?? 0);

        _body.Children.Clear();
        var ink = bounty.State switch
        {
            BountyState.None => HudTheme.Dim,
            BountyState.Done => DoneInk,
            BountyState.Failed => FailedInk,
            _ => HudTheme.Gold
        };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        head.Children.Add(new TextBlock { Text = bounty.Kind, FontFamily = HudTheme.Caps, FontWeight = FontWeight.ExtraBold, FontSize = 19, Foreground = ink, TextTrimming = TextTrimming.CharacterEllipsis });
        if (bounty.Left is { } left)
        {
            var count = new TextBlock { Text = $"{left} left", FontSize = 16, FontWeight = FontWeight.Bold, Foreground = HudTheme.White, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(count, 1);
            head.Children.Add(count);
        }

        _body.Children.Add(head);
        if (bounty.Target.Length > 0)
        {
            _body.Children.Add(new TextBlock { Text = bounty.Target, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = HudTheme.White, TextWrapping = TextWrapping.Wrap });
        }

        if (counted || (bounty.Left is not null && done > 0))
        {
            _body.Children.Add(new CountMeter(done, total) { Margin = new Thickness(0, 2, 0, 3) });
        }

        foreach (var (label, value) in bounty.Facts)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("66,*") };
            var said = new TextBlock { Text = value, FontSize = 14, Foreground = HudTheme.Ink, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(said, 1);
            row.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = HudTheme.Muted, Margin = new Thickness(0, 1, 0, 0) });
            row.Children.Add(said);
            _body.Children.Add(row);
        }

        // An assignment's own words say who to see.
        var onlyWords = bounty.Facts.Count == 0 && bounty.Target.Length == 0;
        if (bounty.Text.Length > 0 && bounty.State != BountyState.None && (_whole || onlyWords))
        {
            _body.Children.Add(new TextBlock { Text = bounty.Text, FontSize = 13, Foreground = HudTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        }

        var opens = bounty.State != BountyState.None && !onlyWords;
        Cursor = opens ? HudTheme.Hand : Cursor.Default;
        ToolTip.SetTip(this, opens ? _whole ? "Click to hide the full text" : "Click for the full text" : null);
    }
}
