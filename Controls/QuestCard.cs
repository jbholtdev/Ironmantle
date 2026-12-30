using System;
using System.Collections.Generic;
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

/// <summary>Bounty, society task and quests in one place. Click an entry for its details.</summary>
public sealed class QuestCard : UserControl
{
    private static readonly IPen Line = new Pen(HudTheme.BrassDark);

    private readonly MainWindowViewModel _vm;
    private readonly ObservableCollection<FeedLineViewModel> _society;
    private readonly Action<string> _send;
    private readonly StackPanel _rest = new() { Margin = new Thickness(7, 0, 7, 5) };
    private readonly HashSet<string> _open = [];
    private string? _asking;
    private bool _waiting;
    private int? _level;

    public QuestCard(MainWindowViewModel vm, Action<string> send)
    {
        _vm = vm;
        _send = send;
        _society = vm.StreamLines("society");
        MaxWidth = 460;
        HorizontalAlignment = HorizontalAlignment.Left;
        Content = new StackPanel { Children = { new BountyCard(vm.StreamLines("bounty"), vm.Game), _rest } };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _society.CollectionChanged += OnSociety;
        _vm.Game.Changed += OnGame;
        Fill();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _society.CollectionChanged -= OnSociety;
        _vm.Game.Changed -= OnGame;
        base.OnDetachedFromVisualTree(e);
    }

    // The width the panel has, not the width the text would like.
    protected override Size MeasureOverride(Size available)
    {
        var size = base.MeasureOverride(available);
        return double.IsFinite(available.Width) ? size.WithWidth(Math.Min(available.Width, MaxWidth)) : size;
    }

    private void OnGame(HudTopic topics)
    {
        if (topics.HasFlag(HudTopic.Objectives) || (topics.HasFlag(HudTopic.Experience) && _vm.Level != _level))
        {
            Fill();
        }
    }

    // The game empties the panel and sends it again; wait until it has done both.
    private void OnSociety(object? sender, NotifyCollectionChangedEventArgs e)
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
        _rest.Children.Clear();
        _level = _vm.Level;
        var all = _vm.Game.Objectives;

        var words = string.Join(' ', _society.Select(line => string.Concat(line.Segments.Select(segment => segment.Text)).Trim()).Where(line => line.Length > 0));
        var society = all.Where(item => item.IsSociety).ToList();
        if (society.Count > 0)
        {
            Head("Society");
            society.ForEach(item => Entry(item, words));
        }
        else if (words.Length > 0 && !words.Contains("no active society task", StringComparison.OrdinalIgnoreCase))
        {
            Head("Society");
            _rest.Children.Add(Words(words, HudTheme.Ink));
        }

        var quests = all.Where(item => !item.IsBounty && !item.IsSociety).ToList();
        var active = quests.Where(item => item.Active).ToList();
        if (active.Count > 0)
        {
            Head($"Quests ({active.Count})");
            active.ForEach(item => Entry(item, string.Empty));
        }

        var offered = quests.Where(item => !item.Active).ToList();
        if (offered.Count > 0)
        {
            var hidden = _vm.Hud.HideOfferedQuests;
            var head = Head($"Available ({offered.Count})");
            var turn = HudTheme.FlatButton(hidden ? "Show" : "Hide", () =>
            {
                _vm.Hud.HideOfferedQuests = !hidden;
                _vm.QueueHudSave();
                Fill();
            });
            Grid.SetColumn(turn, 1);
            head.Children.Add(turn);
            if (!hidden)
            {
                offered.ForEach(item => Entry(item, string.Empty));
            }
        }
    }

    private Grid Head(string text)
    {
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = 24, Margin = new Thickness(0, 4, 0, 1) };
        head.Children.Add(new Rule { VerticalAlignment = VerticalAlignment.Top, [Grid.ColumnSpanProperty] = 2 });
        head.Children.Add(new TextBlock { Text = text, FontFamily = HudTheme.Caps, FontWeight = FontWeight.Bold, FontSize = 16, Foreground = HudTheme.Brass, VerticalAlignment = VerticalAlignment.Center });
        _rest.Children.Add(head);
        return head;
    }

    private void Entry(Objective item, string words)
    {
        var open = _open.Contains(item.Id);
        var body = new StackPanel { Spacing = 1, Margin = new Thickness(0, 1, 0, 4) };
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        top.Children.Add(new TextBlock
        {
            Text = item.Name,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            Foreground = item.Active ? HudTheme.White : HudTheme.Ink,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = open ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            TextWrapping = open ? TextWrapping.Wrap : TextWrapping.NoWrap
        });

        // Weekly and monthly quests mostly say so in their names already.
        var side = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(side, 1);
        if (item.Cadence.Length > 0 && !item.Name.StartsWith(item.Cadence, StringComparison.OrdinalIgnoreCase))
        {
            side.Children.Add(new TextBlock { Text = item.Cadence, FontSize = 13, Foreground = HudTheme.Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        }

        if (!item.Active && item.Accept.Length > 0)
        {
            side.Children.Add(HudTheme.FlatButton("Accept", () => _send(item.Accept), "hud-plate"));
        }

        top.Children.Add(side);
        body.Children.Add(top);

        foreach (var told in item.Tasks)
        {
            // The game only sends its meter when you log in. Ours goes on from there.
            var task = told is { Percent: true, Max: 100 } && item.IsSociety && Voln.RankIn(item.Name) == _vm.Hud.Voln.Rank ? told with { Count = (int)_vm.Hud.Voln.Now(_level) } : told;
            if (task.Max > 0)
            {
                if (task.Text.Length > 0)
                {
                    body.Children.Add(Words(task.Text, HudTheme.Muted));
                }

                body.Children.Add(new CountMeter(task) { Margin = new Thickness(0, 1, 0, 2) });
                if (task.Percent && task.Count < task.Max && item.IsSociety && Voln.RankIn(item.Name) is { } rank && _level is { } level)
                {
                    AddVoln(body, rank, level);
                }
            }
            else if (task.Text.Length > 0)
            {
                body.Children.Add(Words((item.Tasks.Count > 1 ? "Then: " : string.Empty) + task.Text, HudTheme.Muted));
            }
        }

        if (open)
        {
            if (item.Description.Length > 0)
            {
                body.Children.Add(Words(item.Description, HudTheme.Ink));
            }

            if (words.Length > 0)
            {
                body.Children.Add(Words(words, HudTheme.Ink));
            }

            if (item.Location.Length > 0)
            {
                body.Children.Add(Words("Where: " + item.Location, HudTheme.Ink));
            }

            if (item.Rewards.Count > 0)
            {
                body.Children.Add(Words("Reward: " + string.Join(", ", item.Rewards), HudTheme.Gold));
            }

            if (item.Active && item.Abandon.Length > 0)
            {
                body.Children.Add(BuildAbandon(item));
            }
        }

        // A see-through ground, so a click between the words counts too.
        var row = new Border { Background = HudTheme.Clear, Child = body };
        if (open || item.Description.Length > 0 || item.Rewards.Count > 0 || item.Location.Length > 0 || words.Length > 0 || item.Abandon.Length > 0)
        {
            row.Cursor = HudTheme.Hand;
            ToolTip.SetTip(row, open ? "Click to hide the details" : "Click for the details");
            row.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed)
                {
                    return;
                }

                e.Handled = true;
                _asking = null;
                if (!_open.Remove(item.Id))
                {
                    _open.Add(item.Id);
                }

                Fill();
            };
        }

        _rest.Children.Add(row);
    }

    /// <summary>How much favor the step still takes, and about how many undead that is.</summary>
    private void AddVoln(StackPanel body, int rank, int level)
    {
        var pace = _vm.Hud.Voln;
        var cost = Voln.StepCost(rank, level);
        var left = Voln.Left(cost, pace.Now(level));
        var undead = pace.Undead ?? level;
        var alone = Voln.Kills(left, Voln.Alone(level, undead));
        var watching = Voln.Kills(left, Voln.Watching(level, undead));
        Line("Favor left, about", $"{left:N0} of {cost:N0}", "Counted from the undead you release. The cost goes up when you gain a level. Using symbols does not take any of this away.");
        Line($"Solo kills, level {undead}", $"{alone:N0}", $"A level {undead} undead you release by yourself gives {Voln.Alone(level, undead):N0} favor.");
        Line("Group kills", $"{alone:N0} to {watching:N0}", $"Depends on how much of the damage you do.\nOnly watching gives about a fifth: {Voln.Watching(level, undead):N0} favor.");
        if (pace.ToGo(left) is { } more)
        {
            Line("At your pace", $"{more:N0} more", "If the releases to come are worth as much as those counted so far.");
        }

        if (pace.Since > 0)
        {
            Line("Counted since", pace.Exact ? $"step start, {pace.Since:N0} released" : $"{pace.Percent}%, {pace.Since:N0} released", "The game only tells how far you are when you log in, in steps of 10%. Since then each release moves the bar here.\nThe next login puts it right, or pray in a Voln monastery and it follows your vision.");
        }

        void Line(string label, string value, string tip)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Background = HudTheme.Clear };
            var number = new TextBlock { Text = value, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = HudTheme.White };
            Grid.SetColumn(number, 1);
            row.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = HudTheme.Muted, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(number);
            ToolTip.SetTip(row, tip);
            body.Children.Add(row);
        }
    }

    // Progress would be lost, so it asks first.
    private Control BuildAbandon(Objective item)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 3, 0, 0) };
        if (_asking != item.Id)
        {
            row.Children.Add(HudTheme.FlatButton("Abandon", () => Ask(item.Id), "hud-plate"));
            return row;
        }

        row.Children.Add(new TextBlock { Text = "Abandon this quest?", FontSize = 14, Foreground = HudTheme.Gold, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(HudTheme.FlatButton("Abandon it", () =>
        {
            Ask(null);
            _send(item.Abandon);
        }, "hud-plate"));
        row.Children.Add(HudTheme.FlatButton("Keep", () => Ask(null), "hud-plate"));
        return row;
    }

    private void Ask(string? id)
    {
        _asking = id;
        Fill();
    }

    private static TextBlock Words(string text, IBrush ink) => new() { Text = text, FontSize = 13, Foreground = ink, TextWrapping = TextWrapping.Wrap };

    private sealed class Rule : Control
    {
        protected override Size MeasureOverride(Size available) => new(0, 1);

        public override void Render(DrawingContext context) => context.DrawLine(Line, new Point(0, 0.5), new Point(Bounds.Width, 0.5));
    }
}

/// <summary>How far along a counted task is.</summary>
public sealed class CountMeter(int done, int all, bool percent = false) : Control
{
    public CountMeter(ObjectiveTask task) : this(task.Count, task.Max, task.Percent)
    {
    }

    protected override Size MeasureOverride(Size available) => new(double.IsFinite(available.Width) ? available.Width : 200, 20);

    public override void Render(DrawingContext context) =>
        HudTheme.Meter(context, new Rect(Bounds.Size), MeterStyle.Experience, string.Empty, percent ? string.Empty : $"{done:N0} of {all:N0}", 100.0 * done / all, 0);
}
