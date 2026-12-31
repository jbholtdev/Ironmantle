using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia.Media;
using Avalonia.Threading;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>
/// The Unified Story panel: the stories of all your characters on this PC as one. Each window sends what the game tells it,
/// and only while some window has the panel. Nothing here waits: people act on what they read. This window's own
/// character has everything in it that their Story has, so it can be played from.
/// </summary>
public sealed partial class MainWindowViewModel
{
    public const string UnifiedPanel = "unified";

    /// <summary>The game ends all it says with a prompt. Should one stay out, this is how long lines wait for it.</summary>
    private static readonly TimeSpan PromptWait = TimeSpan.FromMilliseconds(100);

    /// <summary>The answer to a command comes within this time.</summary>
    private static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(1.5);

    private readonly List<ToldLine> _told = [];
    private readonly HashSet<string> _silentWindows = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(MergedBlock Block, FeedLineViewModel Line)> _shownBlocks = [];
    private readonly StoryMerger _merger = new();
    private DispatcherTimer? _overdue;
    private bool _toldQueued;
    private bool _readsUnified;
    private bool _toldQuiet;
    private bool _fromGame;
    private bool _afterPrompt = true;
    private bool _afterLocal;
    private DateTime _askedAt;

    private void InitializeUnified()
    {
        _merger.MoreTold += Retag;
        FeedLines.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add)
            {
                foreach (FeedLineViewModel line in e.NewItems!)
                {
                    OnOwnLine(line);
                }
            }
        };
        _group.StoryReceived += story => Dispatcher.UIThread.Post(() => OnStory(story));
        _group.Quiet += quiet => Dispatcher.UIThread.Post(() => OnLinkQuiet(quiet));
        _overdue = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _overdue.Tick += (_, _) =>
        {
            _merger.Overdue(DateTime.UtcNow).ForEach(ShowBlock);
            _overdue.IsEnabled = _merger.Waits;
        };
    }

    /// <summary>A story that stops for want of a link looks just like a quiet moment, so say it.</summary>
    internal void OnLinkQuiet(bool quiet)
    {
        if (_readsUnified && quiet != _toldQuiet)
        {
            _toldQuiet = quiet;
            AddUnifiedPrompt();
            AddUnified(new FeedLineViewModel(string.Empty, quiet
                ? "* Nothing is coming in from your other characters. Watch their own windows until this says they are back."
                : "* Your other characters' stories are coming in again.", WarningBrush));
            AddUnifiedPrompt();
        }
    }

    /// <summary>The panel was opened or closed, so the others must start or stop sending.</summary>
    public void UnifiedMoved()
    {
        var open = IsPanelOpen(UnifiedPanel);
        if (open != _readsUnified)
        {
            _readsUnified = open;
            QueueGroupStatus();
            NameSilentWindows();
        }
    }

    /// <summary>Says once whose story is missing because their window is an older Ironmantle.</summary>
    private void NameSilentWindows()
    {
        if (!_readsUnified)
        {
            return;
        }

        var silent = _members.Values.Where(member => member.Name.Length > 0 && !member.TellsStories && _silentWindows.Add(member.Name)).Select(member => member.Name).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (silent.Count > 0)
        {
            AddUnified(new FeedLineViewModel(string.Empty, $"* No story comes from {string.Join(", ", silent)}: an older Ironmantle is open there. Close it and start this version.", WarningBrush));
        }
    }

    /// <summary>Leaves a character out, or not. The others then tell of them as of anybody else.</summary>
    public void SetInUnified(string name, bool show)
    {
        Hud.UnifiedWithout.RemoveWhere(other => other.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (!show)
        {
            Hud.UnifiedWithout.Add(name);
            _merger.Forget(name);
        }

        QueueHudSave();
    }

    public void SetUnifiedRooms(bool show)
    {
        Hud.UnifiedHidesRooms = !show;
        QueueHudSave();
    }

    public bool IsInUnified(string name) => !Hud.UnifiedWithout.Contains(name, StringComparer.OrdinalIgnoreCase);

    private List<string> StoryReaders() => _members.Values.Where(member => member.ReadsStories).Select(member => member.Id).ToList();

    /// <summary>
    /// A line of this window's Story. What the game tells goes to everybody; the rest is only for the one who plays here:
    /// commands, prompts, tables, and what scripts and Ironmantle say.
    /// </summary>
    private void OnOwnLine(FeedLineViewModel line)
    {
        if (_fromGame && StoryFeed.Keep(line) is { } told)
        {
            TellUnified(told);
            return;
        }

        if (!_readsUnified || !IsInUnified(CharacterName))
        {
            return;
        }

        // What came before it is shown before it.
        SendTold();
        if (line.IsCommand)
        {
            _askedAt = DateTime.UtcNow;
        }

        if (StoryFeed.IsPrompt(line))
        {
            AddUnifiedPrompt(line);
        }
        else if (_afterLocal || !line.Segments.All(segment => string.IsNullOrWhiteSpace(segment.Text)))
        {
            AddUnified(line);
            _afterLocal = true;
        }
    }

    private void AddUnified(FeedLineViewModel line)
    {
        AddLine(StreamLines(UnifiedPanel), line);
        LogUnifiedLine(line);
        _afterPrompt = _afterLocal = false;
    }

    /// <summary>One between any two things that happen, as in the Story.</summary>
    private void AddUnifiedPrompt(FeedLineViewModel? line = null)
    {
        if (!_afterPrompt)
        {
            AddLine(StreamLines(UnifiedPanel), line ?? new FeedLineViewModel(string.Empty, ">", FeedColors.Dim));
            (_afterPrompt, _afterLocal) = (true, false);
        }
    }

    private void TellUnified(ToldLine told)
    {
        if (!_readsUnified && !_members.Values.Any(member => member.ReadsStories))
        {
            return;
        }

        _told.Add(told);
        if (!_toldQueued)
        {
            _toldQueued = true;
            DispatcherTimer.RunOnce(
                () =>
                {
                    _toldQueued = false;
                    SendTold();
                },
                PromptWait);
        }
    }

    private void SendTold()
    {
        if (_told.Count == 0)
        {
            return;
        }

        var block = new StoryBlock(CharacterName, Game.RoomId, _reader.PromptTime, [.. _told]);
        _told.Clear();
        if (StoryReaders() is { Count: > 0 } readers)
        {
            foreach (var story in StoryFeed.Pack(block, readers))
            {
                _group.SendStory(story);
            }
        }

        if (_readsUnified)
        {
            _merger.Asked = DateTime.UtcNow - _askedAt < AnswerTime;
            TakeBlock(block);
            _askedAt = _merger.Asked ? _askedAt : default;
            _merger.Asked = false;
        }
    }

    private void OnStory(GroupStory story)
    {
        if (_readsUnified)
        {
            TakeBlock(StoryFeed.Unpack(story));
        }
    }

    internal void TakeBlock(StoryBlock block)
    {
        if (block.Who.Length == 0 || !IsInUnified(block.Who))
        {
            return;
        }

        _merger.HidesRooms = Hud.UnifiedHidesRooms;
        if (_merger.Add(block, DateTime.UtcNow) is { } shown)
        {
            ShowBlock(shown);
        }

        if (_merger.Waits)
        {
            _overdue?.Start();
        }
    }

    private void ShowBlock(MergedBlock block)
    {
        // It never runs on from the last thing, unless that was your own command or table and this is the answer.
        if (!_afterLocal || !IsMine(block))
        {
            AddUnifiedPrompt();
        }

        var lines = StreamLines(UnifiedPanel);
        for (var i = 0; i < block.Lines.Count; i++)
        {
            var line = (FeedLineViewModel)block.Lines[i].Source!;
            AddUnified(i == 0 ? Tagged(block) : line);
            if (i == 0)
            {
                _shownBlocks.Add((block, lines[^1]));
            }
        }

        AddUnifiedPrompt();

        // Only the newest can still get another name.
        if (_shownBlocks.Count > 60)
        {
            _shownBlocks.RemoveRange(0, 30);
        }
    }

    /// <summary>The same was told to somebody else too.</summary>
    private void Retag(MergedBlock block)
    {
        var known = _shownBlocks.FindLastIndex(shown => shown.Block == block);
        if (known < 0)
        {
            return;
        }

        var lines = StreamLines(UnifiedPanel);
        for (var at = lines.Count - 1; at >= 0; at--)
        {
            if (ReferenceEquals(lines[at], _shownBlocks[known].Line))
            {
                lines[at] = Tagged(block);
                _shownBlocks[known] = (block, lines[at]);
                LogUnifiedLine(new FeedLineViewModel(string.Empty, $"(also {block.Who[^1]}: {string.Concat(((FeedLineViewModel)block.Lines[0].Source!).Segments.Select(segment => segment.Text))})", DimTextBrush));
                return;
            }
        }
    }

    /// <summary>"[Ann] You swing": who "you" is, and who sees it when that is not here. Without a name it is this window's own character.</summary>
    private FeedLineViewModel Tagged(MergedBlock block)
    {
        var line = (FeedLineViewModel)block.Lines[0].Source!;
        if (IsMine(block) || (!block.SaysYou && block.Room == Game.RoomId))
        {
            return line;
        }

        var tag = new List<FeedSegmentViewModel> { new FeedTextSegmentViewModel("[", DimTextBrush) };
        foreach (var name in block.Who)
        {
            if (tag.Count > 1)
            {
                tag.Add(new FeedTextSegmentViewModel(", ", DimTextBrush));
            }

            tag.Add(new FeedTextSegmentViewModel(name, ColorOf(name)) { Strong = true });
        }

        tag.Add(new FeedTextSegmentViewModel("] ", DimTextBrush));
        return new FeedLineViewModel(line.Prefix, [.. tag, .. line.Segments], line.Foreground);
    }

    /// <summary>This window was told, whoever else was. It goes by the window, never by the words.</summary>
    private bool IsMine(MergedBlock block) => block.Who.Contains(CharacterName, StringComparer.OrdinalIgnoreCase);

    private static readonly string[] NameColors = ["#7FC8F8", "#F6C667", "#8FD694", "#F29E9E", "#C7A6F5", "#6FD6C9", "#F2A65A", "#E58FC1", "#B7C66B", "#A9B8D0"];

    /// <summary>A color of their own for each, by their place in the alphabet, so that every window gives them the same.</summary>
    private IBrush ColorOf(string name)
    {
        var names = _members.Values.Select(member => member.Name).Append(CharacterName).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        return HudTheme.Solid(NameColors[Math.Max(0, names.FindIndex(other => other.Equals(name, StringComparison.OrdinalIgnoreCase))) % NameColors.Length]);
    }
}
