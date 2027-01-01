using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Media;
using Ironmantle.Models;
using Ironmantle.ViewModels;

namespace Ironmantle.Services;

/// <summary>One thing a right-click menu offers: a code from the command list, or a command as it is.</summary>
public readonly record struct MenuOffer(string Code, string? Noun, string? Text, string? Command);

/// <summary>
/// Reads the game's XML feed a line at a time. Text goes out through <see cref="LineReady"/> with
/// the stream it belongs to ("" is the main story); everything else updates <see cref="GameState"/>.
/// Call it from the UI thread.
/// </summary>
public sealed partial class GameStreamReader(GameState state)
{
    // Dialogs the HUD draws itself, or that only make sense in the official client.
    private static readonly HashSet<string> IgnoredDialogs = new(StringComparer.OrdinalIgnoreCase)
    {
        "quick", "quick-combat", "quick-simu", "mapMaster", "mapViewMain", "espMasterDialog", "espMasterData", "befriend"
    };

    private static readonly HashSet<string> KnownDialogs = new(StringComparer.OrdinalIgnoreCase)
    {
        "minivitals", "expr", "stance", "encum", "injuries", "combat",
        GameState.SpellGroup, GameState.BuffGroup, GameState.DebuffGroup, GameState.CooldownGroup
    };

    private readonly StringBuilder _carry = new();
    private readonly List<string> _streams = [];
    private readonly List<FeedSegmentViewModel> _segments = [];
    private readonly StringBuilder _dialogXml = new();

    private string _style = string.Empty;
    private string _preset = string.Empty;
    private int _bold;
    private (string? Exist, string? Noun, string? Command, bool FromText, string? Url)? _link;
    private string? _component;
    private string? _capture;
    private readonly StringBuilder _captured = new();
    private string? _dialog;
    private bool _customDialog;
    private string _customId = string.Empty;
    private string _openDialog = string.Empty;
    private string? _boxText;
    private bool _textSincePrompt;
    private bool _lastBlank = true;
    private bool _mono;
    private bool _lineMono;
    private int? _menu;
    private readonly List<MenuOffer> _menuOffers = [];
    private readonly List<(string Code, string Menu, string Command, string Category)> _newCommands = [];

    private readonly ObjectiveReader _objectives = new();

    public event Action<string, FeedLineViewModel>? LineReady;

    public event Action<string>? StreamCleared;

    public event Action<LichTag>? DialogOpened;

    public event Action<LichTag>? DialogUpdated;

    public event Action<string>? DialogClosed;

    /// <summary>The game wants a dialog it already sent to be on screen.</summary>
    public event Action<string>? DialogRaised;

    /// <summary>A line for a read-only text box in a dialog, by the box's id; null empties the box.</summary>
    public event Action<string, string?>? DialogText;

    public event Action? PromptSeen;

    /// <summary>The game's clock at the last prompt, in seconds.</summary>
    public long PromptTime { get; private set; }

    /// <summary>The container whose contents are being read.</summary>
    private string _containerId = string.Empty;

    /// <summary>The game calls the container you stow into "stow", and says only once which one it is.</summary>
    private readonly Dictionary<string, string> _containerTargets = [];

    public event Action? RoomChanged;

    /// <summary>A creature's health and conditions: its id, what they were, and what they are now.</summary>
    public event Action<string, CreatureVitals, CreatureVitals>? CreatureRead;

    /// <summary>A prepared spell is no longer ready.</summary>
    public event Action<string>? SpellReleased;

    public event Action? CastTimeStarted;

    /// <summary>The game wants a web page opened.</summary>
    public event Action<string>? PageRequested;

    /// <summary>The answer to a right-click: the number it was asked with, and what is on offer.</summary>
    public event Action<int, IReadOnlyList<MenuOffer>>? MenuRead;

    /// <summary>The game wants to bring the named command list up to date.</summary>
    public event Action<string>? CommandListWanted;

    /// <summary>Which game this is, by its code: GS4, GSF, GST and so on.</summary>
    public event Action<string>? GameNamed;

    /// <summary>Lich's list of running scripts, sent whenever it changes.</summary>
    public event Action<string>? ScriptListRead;

    /// <summary>Lets the app take a line meant for it, before the story knows it arrived.</summary>
    public Func<string, bool>? Intercept { get; set; }

    /// <summary>Offered every line of the main text, blank ones too; true keeps it out of the story.</summary>
    public Func<string, bool>? Quiet { get; set; }

    /// <summary>The same, for those who need the links in the line. Not asked about blank lines.</summary>
    public Func<IReadOnlyList<FeedSegmentViewModel>, bool>? QuietLine { get; set; }

    private string Stream => _streams.Count == 0 ? string.Empty : _streams[^1];

    public void Reset()
    {
        _carry.Clear();
        _streams.Clear();
        _segments.Clear();
        _dialogXml.Clear();
        _captured.Clear();
        _style = _preset = string.Empty;
        _bold = 0;
        _link = null;
        _component = _capture = _dialog = null;
        _customDialog = false;
        _openDialog = string.Empty;
        _boxText = null;
        _objectives.Reset();
        _textSincePrompt = false;
        _lastBlank = true;
        _mono = _lineMono = false;
        _menu = null;
        _menuOffers.Clear();
        _newCommands.Clear();
    }

    /// <summary>Network reads split lines anywhere, so only whole lines are read; the rest waits.</summary>
    public void Feed(string chunk)
    {
        _carry.Append(chunk);
        var text = _carry.ToString();
        var end = text.LastIndexOf('\n');
        if (end < 0)
        {
            return;
        }

        _carry.Clear();
        _carry.Append(text, end + 1, text.Length - end - 1);
        foreach (var line in text[..end].Split('\n'))
        {
            ReadLine(line.TrimEnd('\r'));
        }

        state.Publish();
    }

    private void ReadLine(string line)
    {
        if (line.Length == 0)
        {
            if (_component is null && _dialog is null)
            {
                EmitBlank();
            }

            return;
        }

        foreach (Match token in TokenRegex().Matches(line))
        {
            if (token.ValueSpan[0] == '<' && token.Length > 1)
            {
                ReadTag(token.Value);
            }
            else
            {
                AddText(WebUtility.HtmlDecode(token.Value));
            }
        }

        if (_capture == "dynaStream")
        {
            _captured.Append('\n');
        }

        if (_component is null)
        {
            EmitLine();
        }
    }

    private void AddText(string text)
    {
        if (_customDialog)
        {
            _dialogXml.Append(WebUtility.HtmlEncode(text));
            return;
        }

        if (_dialog is not null)
        {
            return;
        }

        if (_capture is not null)
        {
            _captured.Append(text);
            return;
        }

        _lineMono |= _mono;
        var brush = FeedColors.Text;
        var strong = false;
        if (_bold > 0)
        {
            (brush, strong) = (FeedColors.Creature, true);
        }
        else if (_style == "roomName")
        {
            (brush, strong) = (FeedColors.RoomName, true);
        }
        else if (_link is not null)
        {
            brush = FeedColors.Link;
        }
        else if (_preset is "speech")
        {
            brush = FeedColors.Speech;
        }
        else if (_preset is "whisper")
        {
            brush = FeedColors.Whisper;
        }
        else if (_preset is "thought")
        {
            brush = FeedColors.Link;
        }

        if (_link is { } link)
        {
            var command = link.Command ?? (link.FromText ? text : null);
            _segments.Add(new FeedLinkSegmentViewModel(text, brush, link.Exist, link.Noun, command) { Strong = strong, Url = link.Url });
        }
        else
        {
            _segments.Add(new FeedTextSegmentViewModel(text, brush) { Strong = strong });
        }
    }

    private void EmitLine()
    {
        if (_segments.Count == 0)
        {
            return;
        }

        var segments = MarkFriends(_segments);
        var mono = _lineMono;
        _segments.Clear();
        _lineMono = false;
        if (segments.All(segment => string.IsNullOrWhiteSpace(segment.Text)))
        {
            return;
        }

        if (mono && Intercept?.Invoke(string.Concat(segments.Select(segment => segment.Text))) == true)
        {
            return;
        }

        if (Stream.Length == 0 && (QuietLine?.Invoke(segments) == true || Quiet?.Invoke(string.Concat(segments.Select(segment => segment.Text))) == true))
        {
            return;
        }

        if (Stream.Length == 0)
        {
            _textSincePrompt = true;
            _lastBlank = false;
        }

        var line = new FeedLineViewModel(string.Empty, FeedColors.Accent(segments), FeedColors.Text) { Mono = mono };
        if (Stream == "container" && ShopKeeper.ItemIn(line, _containerId) is { } item && state.Containers.TryGetValue(_containerId, out var held) && !held.Contains(item))
        {
            held.Add(item);
        }

        LineReady?.Invoke(Stream, line);
    }

    private string ContainerId(string id) => _containerTargets.GetValueOrDefault(id, id);

    /// <summary>The game sends familiars and foes alike in bold. Gives friendly ones, with the "a" before them, their own colour.</summary>
    private FeedSegmentViewModel[] MarkFriends(List<FeedSegmentViewModel> line)
    {
        var segments = line.ToArray();
        for (var i = 0; i < segments.Length; i++)
        {
            if (segments[i] is not FeedLinkSegmentViewModel { Strong: true, ObjectId.Length: > 0 } link || !ReferenceEquals(link.Foreground, FeedColors.Creature) || !state.IsFriendly(link.ObjectId))
            {
                continue;
            }

            segments[i] = new FeedLinkSegmentViewModel(link.Text, FeedColors.Friendly, link.ObjectId, link.Noun, link.Command) { Strong = true, Url = link.Url };
            if (i > 0 && segments[i - 1] is FeedTextSegmentViewModel { Strong: true } before && ReferenceEquals(before.Foreground, FeedColors.Creature))
            {
                segments[i - 1] = new FeedTextSegmentViewModel(before.Text, FeedColors.Friendly) { Strong = true };
            }
        }

        return segments;
    }

    private void EmitBlank()
    {
        if (Stream.Length > 0 || _lastBlank || Quiet?.Invoke(string.Empty) == true)
        {
            return;
        }

        _lastBlank = true;
        LineReady?.Invoke(string.Empty, new FeedLineViewModel(string.Empty, " ", FeedColors.Text));
    }

    private void ReadTag(string raw)
    {
        var closing = raw[1] == '/';
        var selfClosing = raw[^2] == '/';
        var name = NameRegex().Match(raw).Value;
        var attrs = closing ? Empty : Attributes(raw);
        string Attr(string key) => attrs.GetValueOrDefault(key, string.Empty);

        if (_customDialog && name == "prompt")
        {
            // Never inside a dialog: one that was cut short must not swallow the rest of the game.
            _dialogXml.Append("</dialogData>");
            PublishCustomDialog();
        }

        if (_customDialog && name != "openDialog")
        {
            _dialogXml.Append(raw);
            if (closing && name == "dialogData")
            {
                PublishCustomDialog();
            }

            return;
        }

        if (name == "prompt")
        {
            // A block that was cut short ends here.
            _objectives.Reset();
        }
        else if (_objectives.IsReading || name == "objectives")
        {
            if (_objectives.Read(name, closing, selfClosing, attrs, state.Objectives))
            {
                state.Touch(HudTopic.Objectives);
            }

            return;
        }

        switch (name)
        {
            case "prompt":
                if (closing)
                {
                    EndPrompt();
                }
                else
                {
                    EmitLine();
                    CloseEverything();
                    if (long.TryParse(Attr("time"), out var time))
                    {
                        state.SyncClock(time);
                        PromptTime = time;
                    }

                    StartCapture("prompt");
                }

                return;

            case "pushStream":
                EmitLine();
                _streams.Add(Attr("id"));
                return;

            case "popStream":
                EmitLine();
                if (_streams.Count > 0)
                {
                    _streams.RemoveAt(_streams.Count - 1);
                }

                return;

            case "stream":
                EmitLine();
                if (!closing && !selfClosing)
                {
                    _streams.Add(Attr("id"));
                }
                else if (closing && _streams.Count > 0)
                {
                    _streams.RemoveAt(_streams.Count - 1);
                }

                return;

            case "clearStream":
                if (Attr("id") == "Spells")
                {
                    state.KnownSpells.Clear();
                }

                StreamCleared?.Invoke(Attr("id"));
                return;

            case "pushBold":
                _bold++;
                return;

            case "popBold":
                _bold = Math.Max(0, _bold - 1);
                return;

            case "b":
                _bold = Math.Max(0, _bold + (closing ? -1 : 1));
                return;

            case "output":
                // Tables and other lined-up text, from the game or a Lich script.
                _mono = !closing && Attr("class") == "mono";
                return;

            case "style":
                _style = Attr("id");
                if (_style == "roomName" && Stream.Length == 0)
                {
                    // The room is about to be shown again. A line further on says whether somebody hides there.
                    ForgetHiding();
                }

                return;

            case "preset":
                _preset = closing ? string.Empty : Attr("id");
                return;

            case "a":
                if (!closing && Stream == "Spells" && int.TryParse(Attr("noun"), out var spell))
                {
                    state.KnownSpells.Add(spell);
                }

                _link = closing ? null : (Attr("exist"), Attr("noun"), LinkCommands.ForCode(Attr("coord"), Attr("exist"), Attr("noun")), false, attrs.GetValueOrDefault("href"));
                return;

            case "d":
                _link = closing ? null : (null, null, attrs.GetValueOrDefault("cmd"), true, null);
                return;

            case "menu":
                if (!closing)
                {
                    _menu = int.TryParse(Attr("id"), out var number) ? number : null;
                    _menuOffers.Clear();
                }

                if ((closing || selfClosing) && _menu is { } answered)
                {
                    _menu = null;
                    MenuRead?.Invoke(answered, _menuOffers.ToArray());
                }

                return;

            case "mi":
                if (_menu is not null && !closing)
                {
                    _menuOffers.Add(new MenuOffer(Attr("coord"), attrs.GetValueOrDefault("noun"), attrs.GetValueOrDefault("text"), attrs.GetValueOrDefault("cmd")));
                }

                return;

            case "updateverbs":
                CommandListWanted?.Invoke(Attr("default"));
                return;

            case "cli":
                if (!closing && Attr("coord").Length > 0)
                {
                    _newCommands.Add((Attr("coord"), Attr("menu"), Attr("command"), Attr("menu_cat")));
                }

                return;

            case "cmdlist":
                if (closing)
                {
                    LinkCommands.Add(_newCommands);
                    _newCommands.Clear();
                }

                return;

            case "cmdtimestamp":
                if (Attr("data").Length > 0)
                {
                    LinkCommands.Save(Attr("data"));
                }

                return;

            case "settingsInfo":
                if (Attr("instance") is { Length: > 0 } instance)
                {
                    GameNamed?.Invoke(instance);
                }

                return;

            case "lichScripts":
                ScriptListRead?.Invoke(Attr("list"));
                return;

            case "LaunchURL":
                if (LinkCommands.GamePage(Attr("src")) is { } page)
                {
                    PageRequested?.Invoke(page);
                }

                return;

            case "component" or "compDef":
                ReadComponent(closing, selfClosing, Attr("id"));
                return;

            case "streamWindow":
                if (Attr("id") is "main" or "room" && attrs.TryGetValue("subtitle", out var subtitle))
                {
                    state.RoomTitle = subtitle.TrimStart(' ', '-').Trim();
                    state.Touch(HudTopic.Room);
                }

                return;

            case "nav":
                state.RoomId = Attr("rm");
                state.Setting = null;
                state.CreatureStates.Clear();
                state.Hazards.Clear();
                ForgetHiding();
                state.Touch(HudTopic.Room);
                RoomChanged?.Invoke();
                return;

            case "roommeta":
                state.Setting = new RoomSetting(
                    int.TryParse(Attr("terrain"), out var terrain) ? terrain : 0,
                    int.TryParse(Attr("climate"), out var climate) ? climate : 0,
                    Attr("inside") == "1");
                state.Touch(HudTopic.Room);
                return;

            case "crtrStatus":
                ReadCreatureStatus(attrs);
                return;

            case "compass":
                if (!closing)
                {
                    state.Exits.Clear();
                    state.Touch(HudTopic.Exits);
                }

                return;

            case "dir":
                state.Exits.Add(Attr("value"));
                return;

            case "left" or "right" or "spell":
                if (!closing)
                {
                    _held = (Attr("exist"), Attr("noun"));
                }

                if (closing || selfClosing)
                {
                    EndHand(name);
                }
                else
                {
                    StartCapture(name);
                }

                return;

            case "roundTime":
                if (long.TryParse(Attr("value"), out var roundtime))
                {
                    state.SetRoundtime(roundtime);
                }

                return;

            case "castTime":
                if (long.TryParse(Attr("value"), out var cast))
                {
                    state.SetCastTime(cast);
                    CastTimeStarted?.Invoke();
                }

                return;

            case "indicator":
                var icon = Attr("id").Replace("Icon", string.Empty, StringComparison.Ordinal);
                if (Attr("visible") == "y" ? state.Indicators.Add(icon) : state.Indicators.Remove(icon))
                {
                    state.Touch(HudTopic.Status);
                }

                return;

            case "container":
                if (!closing && Attr("target").TrimStart('#') is { Length: > 0 } target)
                {
                    _containerTargets[Attr("id")] = target;
                }

                return;

            case "clearContainer":
                state.ContainerLines.Clear();
                state.Containers[ContainerId(Attr("id"))] = [];
                return;

            case "inv":
                if (!closing)
                {
                    EmitLine();
                    _containerId = ContainerId(Attr("id"));
                    _streams.Add("container");
                }
                else if (_streams.Count > 0)
                {
                    EmitLine();
                    _streams.RemoveAt(_streams.Count - 1);
                }

                return;

            case "openDialog":
                if (!closing)
                {
                    _openDialog = Attr("id");
                    OpenDialog(attrs);
                }

                if (closing || selfClosing)
                {
                    _openDialog = string.Empty;
                }

                return;

            case "closeDialog":
                DialogClosed?.Invoke(Attr("id"));
                return;

            case "exposeDialog":
                DialogRaised?.Invoke(Attr("id"));
                return;

            case "clearDynaStream":
                DialogText?.Invoke(Attr("id"), null);
                return;

            case "dynaStream":
                if (closing && _boxText is not null)
                {
                    _capture = null;
                    DialogText?.Invoke(_boxText, _captured.ToString().Trim());
                    _boxText = null;
                }
                else if (!closing && !selfClosing)
                {
                    EmitLine();
                    _boxText = Attr("id");
                    StartCapture(name);
                }

                return;

            case "dialogData":
                ReadDialogData(raw, closing, selfClosing, attrs);
                return;

            default:
                if (_dialog is not null && !closing)
                {
                    ReadDialogItem(name, attrs);
                }

                return;
        }
    }

    // The id and noun of what is in the hand being read.
    private (string Id, string Noun) _held;

    private void StartCapture(string what)
    {
        _capture = what;
        _captured.Clear();
    }

    // Nothing the game sends goes on past a prompt. Something never closed, as Cry For Help leaves its window,
    // would swallow all that follows.
    private void CloseEverything()
    {
        _streams.Clear();
        _component = _dialog = _boxText = null;
        _openDialog = string.Empty;
    }

    private void EndPrompt()
    {
        var text = _captured.ToString().Trim();
        _capture = null;

        // A line can carry a prompt after stray style tags; styles never outlive one.
        _style = _preset = string.Empty;
        _bold = 0;
        _link = null;
        if (_textSincePrompt)
        {
            LineReady?.Invoke(string.Empty, new FeedLineViewModel(string.Empty, text, FeedColors.Dim));
            _textSincePrompt = false;
            _lastBlank = true;
        }

        PromptSeen?.Invoke();
    }

    private HeldItem? Held(string name) => name.Length == 0 || _held.Id.Length == 0 ? null : new HeldItem(_held.Id, _held.Noun, name);

    private void EndHand(string which)
    {
        var text = _capture == which ? _captured.ToString().Trim() : string.Empty;
        _capture = null;
        if (text is "Empty" or "None")
        {
            text = string.Empty;
        }

        switch (which)
        {
            case "left":
                state.LeftHand = text;
                state.LeftItem = Held(text);
                break;
            case "right":
                state.RightHand = text;
                state.RightItem = Held(text);
                break;
            default:
                var ready = state.PreparedSpell;
                state.PreparedSpell = text;
                if (ready.Length > 0 && text.Length == 0)
                {
                    SpellReleased?.Invoke(ready);
                }

                break;
        }

        state.Touch(HudTopic.Hands);
    }

    private void ReadComponent(bool closing, bool selfClosing, string id)
    {
        if (!closing)
        {
            EmitLine();
            _component = id;
            if (!selfClosing)
            {
                return;
            }
        }

        var part = _component;
        var segments = MarkFriends(_segments);
        _segments.Clear();
        _component = null;
        if (part is null || !part.StartsWith("room ", StringComparison.Ordinal))
        {
            return;
        }

        state.RoomParts[part[5..]] = new FeedLineViewModel(string.Empty, FeedColors.Accent(segments), FeedColors.Text);
        state.Touch(HudTopic.Room);
        if (part == "room objs")
        {
            ReadCreatures(segments);
        }
    }

    // A full snapshot each time: a condition that is not listed is over.
    private void ReadCreatureStatus(Dictionary<string, string> attrs)
    {
        if (attrs.GetValueOrDefault("exist") is not { Length: > 0 } id)
        {
            return;
        }

        _ = int.TryParse(attrs.GetValueOrDefault("health"), out var health);
        _ = int.TryParse(attrs.GetValueOrDefault("maxhealth"), out var max);
        var flags = attrs.Where(pair => pair.Value == "1" && pair.Key is not ("exist" or "health" or "maxhealth")).Select(pair => pair.Key.ToLowerInvariant()).ToList();
        var before = state.CreatureStates.GetValueOrDefault(id, CreatureVitals.Unknown);
        var now = new CreatureVitals(health, max, flags);
        state.CreatureStates[id] = now;
        state.NoteSide(id, flags);
        state.Touch(HudTopic.CreatureStates);
        CreatureRead?.Invoke(id, before, now);
    }

    // Only the story tells of signs of hiding. The room's own list, sent again at every change, never does.
    private void ForgetHiding()
    {
        if (state.HiddenPeople > 0)
        {
            state.HiddenPeople = 0;
            state.Touch(HudTopic.Room);
        }
    }

    public static int SignsOfHiding(string text) => HidingRegex().Count(text);

    // The list is from hazardwindow.lic. Scenery, such as a vine-covered wall, has a negative number.
    private static bool IsHazard(FeedLinkSegmentViewModel link) =>
        !link.Strong && link.ObjectId is { Length: > 0 } id && id[0] != '-' &&
        (link.Noun?.ToLowerInvariant() is "cloud" or "clouds" or "sandstorm" or "vine" or "vines" or "web" or "webs" or "whirlwind" or "vortex" ||
         HazardRegex().IsMatch(link.Text));

    // Creatures are the bold links in the room's object list; what follows one is its condition.
    private void ReadCreatures(FeedSegmentViewModel[] segments)
    {
        state.Creatures.Clear();
        state.Hazards.Clear();
        state.Hazards.AddRange(segments.OfType<FeedLinkSegmentViewModel>()
            .Where(IsHazard)
            .Select(link => new Foe(link.ObjectId!, ArticleRegex().Replace(link.Text, string.Empty), string.Empty, false, false)));
        for (var i = 0; i < segments.Length; i++)
        {
            if (segments[i] is not FeedLinkSegmentViewModel { Strong: true, ObjectId.Length: > 0 } link)
            {
                continue;
            }

            var after = i + 1 < segments.Length && segments[i + 1] is FeedTextSegmentViewModel next ? next.Text : string.Empty;
            var match = ConditionRegex().Match(after);
            var status = match.Success ? match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value : string.Empty;
            state.Creatures.Add(new Foe(link.ObjectId!, ArticleRegex().Replace(link.Text, string.Empty), status.Trim(), false, false));
        }

        state.RefreshTargets();
    }

    private void OpenDialog(Dictionary<string, string> attrs)
    {
        var id = attrs.GetValueOrDefault("id", string.Empty);
        if (IgnoredDialogs.Contains(id) || KnownDialogs.Contains(id) || attrs.GetValueOrDefault("location") is "statBar")
        {
            return;
        }

        var tag = new LichTag("openDialog");
        foreach (var (key, value) in attrs)
        {
            tag.Attrs[key] = value;
        }

        DialogOpened?.Invoke(tag);
    }

    private void ReadDialogData(string raw, bool closing, bool selfClosing, Dictionary<string, string> attrs)
    {
        if (closing)
        {
            _dialog = null;
            return;
        }

        // Some name the dialog only in the openDialog around them.
        var id = attrs.GetValueOrDefault("id") ?? attrs.GetValueOrDefault("name") ?? _openDialog;
        if (!IgnoredDialogs.Contains(id) && !KnownDialogs.Contains(id))
        {
            _customId = id;
            _dialogXml.Clear();
            _dialogXml.Append(raw);
            if (selfClosing)
            {
                PublishCustomDialog();
            }
            else
            {
                _customDialog = true;
            }

            return;
        }

        if (attrs.GetValueOrDefault("clear") == "t")
        {
            if (state.Effects.TryGetValue(id, out var list))
            {
                list.Clear();
                state.Touch(HudTopic.Effects);
            }
            else if (id == "injuries")
            {
                state.Injuries.Clear();
                state.Touch(HudTopic.Injuries);
            }
        }

        _dialog = selfClosing ? null : id;
    }

    private void PublishCustomDialog()
    {
        _customDialog = false;
        foreach (var tag in new LichTagParser().Parse(_dialogXml.ToString()).Where(tag => tag.Name == "dialogData"))
        {
            tag.Attrs["id"] = _customId;
            DialogUpdated?.Invoke(tag);
        }

        _dialogXml.Clear();
    }

    private void ReadDialogItem(string name, Dictionary<string, string> attrs)
    {
        string Attr(string key) => attrs.GetValueOrDefault(key, string.Empty);
        var id = Attr("id");

        if (name == "dropDownBox" && id == "dDBTarget")
        {
            var ids = TargetRegex().Matches(Attr("content_value")).Select(match => match.Groups[1].Value).ToList();
            state.TargetIds.Clear();
            state.TargetIds.UnionWith(ids);

            // The list starts with the current target, or with "none" when there isn't one.
            state.CurrentTargetId = Attr("content_value").StartsWith('#') ? ids.FirstOrDefault() : null;
            state.RefreshTargets();
            return;
        }

        if (name == "image" && _dialog == "injuries")
        {
            ReadInjury(id, Attr("name"));
            return;
        }

        if (name == "label" && _dialog == "expr")
        {
            SetExperience(id, Attr("value"));
            return;
        }

        if (name != "progressBar")
        {
            return;
        }

        _ = double.TryParse(Attr("value"), NumberStyles.Any, CultureInfo.InvariantCulture, out var percent);
        var text = Attr("text");
        switch (id)
        {
            case "health" or "mana" or "stamina" or "spirit":
                state.Vitals[id] = new Gauge(percent, text.StartsWith(id, StringComparison.OrdinalIgnoreCase) ? text[id.Length..].Trim() : text);
                state.Touch(HudTopic.Vitals);
                return;

            case "mindState":
                foreach (var total in new[] { "exp", "ascension_exp" })
                {
                    if (attrs.TryGetValue(total, out var amount))
                    {
                        SetExperience(total, amount);
                    }
                }

                // The percent it sends only goes in steps, one for each state of mind: 25 for all of "fresh and clear", even at 7/1005.
                var numbers = attrs.TryGetValue("field_exp", out var now) & attrs.TryGetValue("max_field_exp", out var max);
                if (numbers && double.TryParse(now, NumberStyles.Any, CultureInfo.InvariantCulture, out var held) &&
                    double.TryParse(max, NumberStyles.Any, CultureInfo.InvariantCulture, out var room) && room > 0)
                {
                    percent = 100 * held / room;
                }

                state.Mind = new Gauge(percent, numbers ? $"{now}/{max}" : string.Empty);
                state.MindState = text;
                state.Touch(HudTopic.Mind);
                return;

            case "pbarStance":
                state.Stance = new Gauge(percent, Capitalize(PercentRegex().Replace(text, string.Empty)));
                state.Touch(HudTopic.Stance);
                return;

            case "encumlevel":
                state.Encumbrance = new Gauge(percent, text);
                state.Touch(HudTopic.Encumbrance);
                return;

            case "nextLvlPB":
                state.LevelPercent = percent;
                SetExperience(id, text);
                return;
        }

        if (_dialog is GameState.SpellGroup or GameState.BuffGroup or GameState.DebuffGroup or GameState.CooldownGroup)
        {
            AddEffect(_dialog, id, text, percent, Attr("time"));
        }
    }

    private void AddEffect(string group, string id, string name, double percent, string time)
    {
        if (!state.Effects.TryGetValue(group, out var list))
        {
            state.Effects[group] = list = [];
        }

        DateTime? ends = null;
        var seconds = 0d;
        if (TimeRegex().Match(time) is { Success: true } match)
        {
            seconds = (int.Parse(match.Groups[1].Value) * 3600d) + (int.Parse(match.Groups[2].Value) * 60d) + int.Parse(match.Groups[3].Value);
            ends = DateTime.UtcNow.AddSeconds(seconds);
        }

        list.RemoveAll(effect => effect.Id == id && effect.Name == name);
        list.Add(new ActiveEffect(id, name, group == GameState.DebuffGroup, group == GameState.CooldownGroup, percent, seconds, ends));
        state.Touch(HudTopic.Effects);
    }

    private void SetExperience(string id, string text)
    {
        var index = state.Experience.FindIndex(row => row.Id == id);
        if (index >= 0)
        {
            state.Experience[index] = (id, text);
        }
        else
        {
            state.Experience.Add((id, text));
        }

        state.Touch(HudTopic.Experience);
    }

    // The image is named after its own body area when healthy, otherwise Injury1-3, Scar1-3 or Nsys1-3.
    private void ReadInjury(string id, string image)
    {
        var match = InjuryRegex().Match(image);
        if (match.Success && match.Groups[2].Value != "0")
        {
            state.Injuries[id] = (int.Parse(match.Groups[2].Value), match.Groups[1].Value.Equals("Scar", StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            state.Injuries.Remove(id);
        }

        state.Touch(HudTopic.Injuries);
    }

    private static string Capitalize(string text)
    {
        text = text.Trim();
        return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static readonly Dictionary<string, string> Empty = [];

    private static Dictionary<string, string> Attributes(string raw)
    {
        var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in AttributeRegex().Matches(raw))
        {
            attrs[match.Groups[1].Value] = WebUtility.HtmlDecode(match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value);
        }

        return attrs;
    }

    [GeneratedRegex("<[^>]*>|[^<]+|<")]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"(?<=^</?)\w+")]
    private static partial Regex NameRegex();

    [GeneratedRegex("""([\w-]+)\s*=\s*(?:"([^"]*)"|'([^']*)')""")]
    private static partial Regex AttributeRegex();

    [GeneratedRegex(@"^\s*(?:\(([^)]+)\)|that (?:is|appears(?: to be)?) (.+?)(?=,|\.| and |$))")]
    private static partial Regex ConditionRegex();

    [GeneratedRegex(@"^(?:an?|the|some) ", RegexOptions.IgnoreCase)]
    private static partial Regex ArticleRegex();

    [GeneratedRegex(@"#(-?\d+)")]
    private static partial Regex TargetRegex();

    [GeneratedRegex(@"\s*\(\d+%\)")]
    private static partial Regex PercentRegex();

    [GeneratedRegex(@"^(\d{1,6}):(\d{1,6}):(\d{1,6})$")]
    private static partial Regex TimeRegex();

    [GeneratedRegex("obvious signs of someone hiding", RegexOptions.IgnoreCase)]
    private static partial Regex HidingRegex();

    [GeneratedRegex(@"\b(?:glimmering boltstone apparatus|unearthly silvery blue globe|ghostly rift|black void)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HazardRegex();

    [GeneratedRegex(@"^(Injury|Scar|Nsys)(\d)", RegexOptions.IgnoreCase)]
    private static partial Regex InjuryRegex();
}

/// <summary>Story colours, plus the few extra highlights the HUD adds to plain text.</summary>
public static partial class FeedColors
{
    public static readonly IBrush Text = Themes.Find("#D9DFE7")!;
    public static readonly IBrush Dim = Themes.Find("#95A0AF")!;
    public static readonly IBrush Link = GameColors.Brush("link");
    public static readonly IBrush Creature = GameColors.Brush("creature");
    public static readonly IBrush Friendly = GameColors.Brush("friendly");
    public static readonly IBrush RoomName = GameColors.Brush("room");
    public static readonly IBrush Speech = GameColors.Brush("speech");
    public static readonly IBrush Exits = GameColors.Brush("exits");
    public static readonly IBrush Whisper = GameColors.Brush("whisper");
    public static readonly IBrush Warning = Brush.Parse("#F2CF5B");
    public static readonly IBrush Bright = Brush.Parse("#FFFFFF");

    public static IReadOnlyList<FeedSegmentViewModel> Accent(FeedSegmentViewModel[] segments)
    {
        var exits = segments.FirstOrDefault()?.Text.TrimStart().StartsWith("Obvious ", StringComparison.Ordinal) == true;
        var result = new List<FeedSegmentViewModel>(segments.Length);
        foreach (var segment in segments)
        {
            if (exits)
            {
                result.Add(segment is FeedLinkSegmentViewModel link
                    ? new FeedLinkSegmentViewModel(link.Text, Exits, link.ObjectId, link.Noun, link.Command) { Url = link.Url }
                    : new FeedTextSegmentViewModel(segment.Text, Exits));
                continue;
            }

            if (segment is not FeedTextSegmentViewModel || !ReferenceEquals(segment.Foreground, Text))
            {
                result.Add(segment);
                continue;
            }

            var at = 0;
            foreach (Match match in NumberRegex().Matches(segment.Text))
            {
                if (match.Index > at)
                {
                    result.Add(new FeedTextSegmentViewModel(segment.Text[at..match.Index], Text));
                }

                var isTotal = match.Value.StartsWith('+') || match.Value.StartsWith('-');
                result.Add(new FeedTextSegmentViewModel(match.Value, isTotal ? Bright : Warning) { Strong = isTotal });
                at = match.Index + match.Length;
            }

            if (at < segment.Text.Length)
            {
                result.Add(at == 0 ? segment : new FeedTextSegmentViewModel(segment.Text[at..], Text));
            }
        }

        return result;
    }

    // Damage dealt, and the end result of an attack roll.
    [GeneratedRegex(@"\d+(?= points? of damage)|(?<= = )[+-]\d+")]
    private static partial Regex NumberRegex();
}
