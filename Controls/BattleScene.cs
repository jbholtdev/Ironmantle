using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Controls;

/// <summary>
/// The fight drawn out: you and your other characters on the left, creatures on the right. It only
/// redraws on a clock while something is moving.
/// </summary>
public sealed class BattleScene : Decorator
{
    private const double FeetLine = 700.0 / 768;
    private const double Human = 6;

    /// <summary>The least of a painting's height to show: enough to keep the horizon in view.</summary>
    private const double LeastHeight = 0.62;

    /// <summary>However wide the panel is, the two sides stay within reach of each other.</summary>
    private const double WidestStage = 3.2;

    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(33);
    private static readonly TimeSpan Slow = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan ActLength = TimeSpan.FromMilliseconds(520);
    private static readonly TimeSpan HitDelay = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan FlashLength = TimeSpan.FromMilliseconds(280);
    private static readonly TimeSpan FloatLength = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan LeaveLength = TimeSpan.FromMilliseconds(900);
    private static readonly TimeSpan EffectFrame = TimeSpan.FromMilliseconds(55);

    private static readonly IBrush Sky = HudTheme.Down("#1B222B", "#10141A");
    private static readonly IBrush Floor = HudTheme.Down("#2A2620", "#15130F");
    private static readonly IBrush Shadow = HudTheme.Solid("#70000000");
    private static readonly IBrush ShadeLeft = HudTheme.Across("#D0080B0F", "#00080B0F");
    private static readonly IBrush ShadeRight = HudTheme.Across("#00080B0F", "#D0080B0F");
    private static readonly IBrush Plate = HudTheme.Solid("#B00B0E13");
    private static readonly IBrush Hostile = HudTheme.Solid("#FFB3B3");
    private static readonly IBrush Condition = HudTheme.Solid("#FFCB70");
    private static readonly IBrush Hurt = HudTheme.Solid("#FFE12E");
    private static readonly IBrush HurtMine = HudTheme.Solid("#FF9A3D");
    private static readonly IPen Outline = new Pen(Brushes.Black, 5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IBrush Miss = HudTheme.Solid("#D9DFE7");
    private static readonly IPen Ring = new Pen(HudTheme.Solid("#FFD24A"), 2);
    private static readonly IPen HoverRing = new Pen(HudTheme.Solid("#90FFFFFF"), 1.5);

    // Game names for a condition (creatures use lower case, characters upper), and what to call it.
    private static readonly (string Flag, string Word)[] Conditions =
    [
        ("dead", "Dead"), ("stunned", "Stunned"), ("webbed", "Webbed"), ("immobile", "Bound"), ("rooted", "Rooted"),
        ("sleeping", "Asleep"), ("disoriented", "Dazed"), ("calmed", "Calm"), ("prone", "Prone"), ("kneeling", "Kneeling"),
        ("sitting", "Sitting"), ("hidden", "Hidden"), ("invisible", "Invisible"), ("bleeding", "Bleeding"),
        ("poisoned", "Poisoned"), ("diseased", "Diseased")
    ];

    private static readonly IBrush CountBack = HudTheme.Solid("#C010141A");

    private readonly MainWindowViewModel _vm;
    private readonly GameState _game;
    private readonly Action<Foe, PointerEventArgs> _menu;
    private readonly DispatcherTimer _timer;
    private readonly Viewbox _compass;
    private FormattedText _others = CountLabel("Others: ", 0, HudTheme.Gold);
    private FormattedText _hidden = CountLabel("Hidden: ", 0, RoomList.Warning);
    private readonly List<Actor> _actors = [];
    private readonly List<Floater> _floaters = [];
    private readonly List<Burst> _bursts = [];
    private readonly HashSet<string> _hostile = [];
    private string _room = string.Empty;
    private string? _place;
    private bool _placed;
    private RoomScene? _scene;
    private bool _fighting;
    private FormattedText? _deadCount;
    private Foe[] _hazards = [];
    private Rect _hazardSpace;
    private readonly List<(Rect Box, FormattedText Label, string Tip)> _signs = [];
    private string? _hazardTip;
    private DateTime _nextAct;
    private DateTime _hitAt;
    private Actor? _hover;
    private long _idleFrame;

    public BattleScene(MainWindowViewModel vm, Action<Foe, PointerEventArgs> menu, Action<string> send)
    {
        _vm = vm;
        _game = vm.Game;
        _menu = menu;
        _compass = new Viewbox
        {
            Child = new CompassRose(_game, send),
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsVisible = vm.Hud.ShowBattleCompass
        };
        Child = _compass;
        _timer = new DispatcherTimer(Fast, DispatcherPriority.Background, (_, _) => OnTick());
        _timer.Stop();
        ClipToBounds = true;
        MinHeight = 120;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.MediumQuality);
    }

    /// <summary>You were clicked: the way to pick another picture.</summary>
    public event Action? LookRequested;

    internal sealed class Actor(string id)
    {
        public string Id { get; } = id;

        public string Name = string.Empty;
        public string? Look;
        public Sprite Sprite = new();
        public CreatureEntry? Entry;
        public Foe? Foe;
        public bool Ours;
        public bool Bystander;
        public bool Current;
        public double Health = -1;
        public string HealthText = string.Empty;
        public List<string> Flags = [];
        public string Words = string.Empty;
        public List<(string Name, ArtShape[] Art)> Icons = [];
        public string? ConditionTip;
        public Point Place;
        public Point Goal;
        public double Size;
        public double Slot;
        public DateTime ActsAt = DateTime.MinValue;
        public string Act = "attack";
        public DateTime HurtAt = DateTime.MinValue;
        public DateTime? LeftAt;
        public Rect Body;
        public Rect Label;

        public bool Is(string flag) => Flags.Contains(flag);
    }

    private sealed record Floater(Actor Over, string Text, IBrush Brush, double Size, DateTime At, double Side);

    private sealed record Burst(Actor Over, Sprite Sprite, DateTime At, double Scale, TimeSpan Frame);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _game.Changed += OnGameChanged;
        _vm.GroupChanged += Refresh;
        _vm.HudLoaded += Refresh;
        _vm.Battle.Acted += OnActed;
        _vm.Battle.Flared += OnFlared;
        _vm.Battle.Damaged += OnDamaged;
        _vm.Battle.Missed += OnMissed;
        ArtLibrary.Loaded += Refresh;
        ArtLibrary.LooksChanged += FindLooks;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _game.Changed -= OnGameChanged;
        _vm.GroupChanged -= Refresh;
        _vm.HudLoaded -= Refresh;
        _vm.Battle.Acted -= OnActed;
        _vm.Battle.Flared -= OnFlared;
        _vm.Battle.Damaged -= OnDamaged;
        _vm.Battle.Missed -= OnMissed;
        ArtLibrary.Loaded -= Refresh;
        ArtLibrary.LooksChanged -= FindLooks;
        _timer.Stop();
        SetHover(null);
        _actors.Clear();
        _floaters.Clear();
        _bursts.Clear();
        base.OnDetachedFromVisualTree(e);
    }

    // Only the rose takes input. The rest of the sky stays available to the scene.
    private static Size CompassSpace(Size size) => new(size.Width * 0.30, size.Height * 0.25);

    protected override Size MeasureOverride(Size available)
    {
        var size = new Size(double.IsFinite(available.Width) ? available.Width : 480, double.IsFinite(available.Height) ? available.Height : 280);
        _compass.Measure(CompassSpace(size));
        return size;
    }

    protected override Size ArrangeOverride(Size size)
    {
        _compass.Arrange(new Rect(new Point(4, 4), CompassSpace(size)));
        ArrangeHazards(size.Width);
        Arrange(size, jump: true);
        return size;
    }

    // ---- who is here ----------------------------------------------------------------------

    private void OnGameChanged(HudTopic topics)
    {
        if ((topics & (HudTopic.Foes | HudTopic.CreatureStates | HudTopic.Room | HudTopic.Status | HudTopic.Vitals)) != 0)
        {
            Refresh();
        }
    }

    /// <summary>Repaints now and keeps the clock running until everything has settled.</summary>
    private void Wake()
    {
        InvalidateVisual();
        Pace(Fast);
    }

    // Setting the interval restarts the wait, so only when it changes.
    private void Pace(TimeSpan interval)
    {
        if (_timer.Interval != interval)
        {
            _timer.Stop();
            _timer.Interval = interval;
        }

        _timer.Start();
    }

    internal (int Others, int Hidden) People { get; private set; }

    private static FormattedText CountLabel(string title, int count, IBrush warning)
    {
        var text = title + count;
        var label = HudTheme.Label(text, HudTheme.Regular, 13, HudTheme.Dim);
        label.SetFontWeight(FontWeight.Bold, title.Length, text.Length - title.Length);
        if (count > 0) label.SetForegroundBrush(warning, title.Length, text.Length - title.Length);
        return label;
    }

    private void Refresh()
    {
        _compass.IsVisible = _vm.Hud.ShowBattleCompass;
        var others = _vm.Strangers().Count;
        if (People.Others != others) _others = CountLabel("Others: ", others, HudTheme.Gold);
        if (People.Hidden != _game.HiddenPeople) _hidden = CountLabel("Hidden: ", _game.HiddenPeople, RoomList.Warning);
        People = (others, _game.HiddenPeople);

        var now = DateTime.UtcNow;
        if (_room != _game.RoomId)
        {
            // Nobody from the last room walks out of this one.
            _room = _game.RoomId;
            _actors.RemoveAll(actor => !actor.Ours);
            _floaters.Clear();
            _bursts.Clear();
            _hostile.Clear();
            _fighting = _placed = false;
            ForgetLooks();
        }

        var health = _game.Vitals.GetValueOrDefault("health", Gauge.Empty);
        var seen = new HashSet<Actor>
        {
            Ours(BattleReader.Me, _vm.CharacterName, _vm.Hud.Look, health.Percent, health.Text, _game.Indicators)
        };
        foreach (var member in _vm.GroupMembers.Where(member => _game.RoomId.Length > 0 && member.RoomId == _game.RoomId))
        {
            seen.Add(Ours(member.Id, member.Name, member.Look, member.Health, member.HealthText, member.Indicators));
        }

        _hostile.UnionWith(_game.TargetIds);
        var hiddenDead = 0;
        foreach (var foe in _game.Creatures)
        {
            var known = _actors.Find(actor => actor.Id == foe.Id);
            var leaving = known?.LeftAt;
            var actor = Creature(foe);
            if (actor.Is("dead") && _vm.Hud.HideDead)
            {
                // One that dies in view fades away; the rest never appear.
                hiddenDead++;
                actor.LeftAt = leaving ?? now;
                if (known is null)
                {
                    _actors.Remove(actor);
                }

                continue;
            }

            if (actor.Bystander && _vm.Hud.HideFriendlies)
            {
                _actors.Remove(actor);
                continue;
            }

            seen.Add(actor);
        }

        foreach (var actor in _actors.Where(actor => !seen.Contains(actor)))
        {
            actor.LeftAt ??= now;
        }

        if (_hover is not null && !seen.Contains(_hover)) SetHover(null);
        _deadCount = hiddenDead > 0 ? HudTheme.Label($"Dead: {hiddenDead}", HudTheme.Bold, 15, HudTheme.Gold) : null;
        ArrangeHazards(Bounds.Width);

        // The last place stays up until a fight starts here, so walking about does not flicker.
        // A room with a scene of its own shows it at once.
        _scene = ArtLibrary.RoomFor(_game.RoomTitle, _game.RoomId);
        var here = _placed ? null : ArtLibrary.PlaceFor(_game.RoomTitle, _game.Setting, _actors.Where(actor => actor.Entry is not null && !actor.Bystander).Select(actor => actor.Entry!).ToList());
        if (here is not null && (_fighting || _place is null))
        {
            // Once per fight, so it does not change as creatures come and die.
            _place = here;
            _placed = _fighting;
        }

        Arrange(Bounds.Size, jump: false);
        Wake();
    }

    private Actor Find(string id)
    {
        var actor = _actors.FirstOrDefault(known => known.Id == id);
        if (actor is null)
        {
            _actors.Add(actor = new Actor(id));
        }

        actor.LeftAt = null;
        return actor;
    }

    private void FindLooks()
    {
        ForgetLooks();
        Refresh();
    }

    /// <summary>Has the pictures of your own characters looked up again.</summary>
    private void ForgetLooks()
    {
        foreach (var actor in _actors)
        {
            actor.Look = null;
        }
    }
    private Actor Ours(string id, string name, string look, double percent, string text, IEnumerable<string> indicators)
    {
        var actor = Find(id);
        actor.Ours = true;
        actor.Name = name;
        actor.Health = percent;
        actor.HealthText = text;
        look = ArtLibrary.LookNamed(name) ?? look;
        actor.Flags = indicators.Select(name => name.ToLowerInvariant()).ToList();
        actor.Words = actor.Is("dead") ? "Dead" : string.Join(", ", Conditions.Where(item => actor.Is(item.Flag)).Select(item => item.Word));
        if (actor.Look != look || actor.Sprite.Poses.Count == 0)
        {
            actor.Look = look;
            actor.Sprite = ArtLibrary.CharacterSprite(look.Length > 0 ? look : ArtLibrary.DefaultLook(_vm.Hud.Figure));
        }

        return actor;
    }

    private Actor Creature(Foe foe)
    {
        var actor = Find(foe.Id);
        if (actor.Name != foe.Name)
        {
            actor.Name = foe.Name;
            actor.Entry = ArtLibrary.FindCreature(foe.Name);
            actor.Sprite = ArtLibrary.CreatureSprite(foe.Name, actor.Entry);
        }

        actor.Foe = foe;
        actor.Current = foe.IsCurrent;
        var vitals = _game.CreatureStates.GetValueOrDefault(foe.Id, CreatureVitals.Unknown);
        actor.Health = vitals.Max > 0 ? 100.0 * vitals.Health / vitals.Max : -1;
        actor.HealthText = vitals.Max > 0 ? $"{Math.Max(0, vitals.Health)}/{vitals.Max}" : string.Empty;

        var flags = CreatureFlags(vitals.Flags, foe.Status);
        if (!actor.Flags.SequenceEqual(flags))
        {
            actor.Flags = flags;
            (actor.Icons, actor.Words) = CreatureConditions(flags);
            var names = actor.Icons.Select(icon => icon.Name);
            actor.ConditionTip = actor.Icons.Count == 0 && actor.Words.Length == 0 ? null
                : string.Join(", ", actor.Words.Length > 0 ? names.Append(actor.Words) : names);
            if (actor == _hover) ToolTip.SetTip(this, actor.ConditionTip);
        }

        // Shopkeepers, pets and escorts are never on the game's list of targets.
        actor.Bystander = !_hostile.Contains(foe.Id) && !actor.Is("hostile") && !actor.Is("dead");
        return actor;
    }

    // The room's own words fill in for a creature the game sends no conditions for.
    // Whole words matter here: a flying creature isn't lying down.
    internal static List<string> CreatureFlags(IEnumerable<string> flags, string status)
    {
        static string Normalize(string flag) => flag.ToLowerInvariant() switch
        {
            "immobile" or "bound" or "bind" or "held" => "immobile",
            "root" or "rooted" => "rooted",
            "lying" => "prone", "asleep" => "sleeping",
            "dazed" => "disoriented", "calm" => "calmed", var other => other
        };
        var words = status.Split([' ', ',', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries).Select(Normalize);
        return flags.Select(Normalize).Concat(words.Where(word => Conditions.Any(item => item.Flag == word))).Distinct().ToList();
    }

    internal static (List<(string Name, ArtShape[] Art)> Icons, string Words) CreatureConditions(List<string> flags)
    {
        if (flags.Contains("dead")) return (StateStrip.InEffect(["DEAD"]), string.Empty);
        var icons = StateStrip.InEffect(flags.Select(flag => flag.ToUpperInvariant()).ToList());
        if (flags.Contains("immobile")) icons.Add(("Bound", HudArt.Bound));
        if (flags.Contains("rooted")) icons.Add(("Rooted", HudArt.Rooted));
        var words = Conditions.Where(item => item.Flag is "sleeping" or "disoriented" or "calmed")
            .Where(item => flags.Contains(item.Flag)).Select(item => item.Word);
        return (icons, string.Join(", ", words));
    }

    // ---- what happens ---------------------------------------------------------------------

    private void OnActed(BattleAct act)
    {
        // Whatever attacks one of you is no friend, even if the game never listed it as a target.
        if (act.Effect is null && act.From is not null && _actors.Any(actor => actor.Ours && actor.Id == act.To)
            && _game.Creatures.Any(foe => foe.Id == act.From) && _hostile.Add(act.From))
        {
            Refresh();
        }

        FightStarts(act.From, act.To);

        // Several blows arrive at once; play them one after another, but never fall far behind.
        var now = DateTime.UtcNow;
        var late = _nextAct - now;
        var at = late > TimeSpan.Zero ? _nextAct : now;
        _nextAct = at + (late > TimeSpan.FromSeconds(1) ? TimeSpan.FromMilliseconds(30) : TimeSpan.FromMilliseconds(170));
        _hitAt = at + HitDelay;
        if (_actors.FirstOrDefault(actor => actor.Id == act.From) is { } from)
        {
            from.ActsAt = at;
            from.Act = act.Effect is null ? "attack" : "cast";
        }

        if (act.Effect is not null && _actors.FirstOrDefault(actor => actor.Id == act.To) is { } to)
        {
            _bursts.Add(new Burst(to, ArtLibrary.EffectSprite(act.Effect), _hitAt, ArtLibrary.EffectScale(act.Effect), EffectFrame));
        }

        Wake();
    }

    private void OnFlared(string id, string effect)
    {
        // Better to leave one out than to show it long after the hit, or a pile of them at once.
        if (_bursts.Count >= 30 || HitTime() - DateTime.UtcNow > TimeSpan.FromSeconds(1.5)) return;
        if (_actors.FirstOrDefault(actor => actor.Id == id) is not { } actor) return;
        var quick = effect.StartsWith("flare", StringComparison.Ordinal);
        _bursts.Add(new Burst(actor, ArtLibrary.EffectSprite(effect), HitTime(),
            quick ? .88 : 1, quick ? TimeSpan.FromMilliseconds(32) : EffectFrame));
        Wake();
    }

    private void FightStarts(params string?[] who)
    {
        if (!_fighting && _game.Creatures.Any(foe => who.Contains(foe.Id)))
        {
            _fighting = true;
            Refresh();
        }
    }

    private void OnDamaged(string id, int amount)
    {
        FightStarts(id);
        if (_actors.FirstOrDefault(actor => actor.Id == id) is not { } actor)
        {
            return;
        }

        var at = HitTime();
        actor.HurtAt = at;
        Float(actor, amount.ToString(), actor.Ours ? HurtMine : Hurt, amount >= 100 ? 34 : 27, at);
    }

    private void OnMissed(string id, string word)
    {
        if (_actors.FirstOrDefault(actor => actor.Id == id) is { } actor)
        {
            Float(actor, word, Miss, 18, HitTime());
        }
    }

    private DateTime HitTime() => _hitAt > DateTime.UtcNow ? _hitAt : DateTime.UtcNow;

    private void Float(Actor actor, string text, IBrush brush, double size, DateTime at)
    {
        // Numbers close together fan out instead of covering each other.
        var close = _floaters.Count(floater => floater.Over == actor && at - floater.At < TimeSpan.FromMilliseconds(700));
        _floaters.Add(new Floater(actor, text, brush, size, at, close == 0 ? 0 : ((close + 1) / 2) * (close % 2 == 0 ? -36 : 36)));
        while (_floaters.Count > 60)
        {
            _floaters.RemoveAt(0);
        }

        Wake();
    }

    private void OnTick()
    {
        var now = DateTime.UtcNow;
        _floaters.RemoveAll(floater => now - floater.At > FloatLength);
        _bursts.RemoveAll(burst => now - burst.At > burst.Frame * Math.Max(1, burst.Sprite.Frames(Sprite.Idle).Length));
        if (_actors.RemoveAll(actor => now - actor.LeftAt > LeaveLength) > 0)
        {
            Arrange(Bounds.Size, jump: false);
        }

        var moving = false;
        foreach (var actor in _actors)
        {
            var gap = actor.Goal - actor.Place;
            if (Math.Abs(gap.X) + Math.Abs(gap.Y) > 0.5)
            {
                actor.Place += gap * 0.2;
                moving = true;
            }

            moving |= actor.LeftAt is not null || now < actor.ActsAt + ActLength || now < actor.HurtAt + FlashLength;
        }

        if (moving || _floaters.Count > 0 || _bursts.Count > 0)
        {
            Pace(Fast);
            InvalidateVisual();
            return;
        }

        // Settled. Only creatures with more than one standing picture still need the clock, a slow one.
        if (_actors.Any(actor => actor.Sprite.Frames(Pose(actor, now).Name).Length > 1)
            || _scene?.Sprites?.Any(item => ArtLibrary.RoomArt(item.Art).Frames(Sprite.Idle).Length > 1) == true)
        {
            Pace(Slow);
            var frame = now.Ticks / Slow.Ticks;
            if (frame != _idleFrame)
            {
                _idleFrame = frame;
                InvalidateVisual();
            }
        }
        else
        {
            _timer.Stop();
            InvalidateVisual();
        }
    }

    // ---- where they stand -----------------------------------------------------------------

    private void Arrange(Size size, bool jump) => ArrangeFormation(_actors, size, jump);

    internal static void ArrangeFormation(List<Actor> actors, Size size, bool jump)
    {
        if (size.Width < 40 || size.Height < 40)
        {
            return;
        }

        var width = StageWidth(size);
        var start = (size.Width - width) / 2;
        var person = Person(size);
        var party = actors.Where(actor => actor.Ours).ToList();
        var others = actors.Where(actor => !actor.Ours).OrderBy(actor => actor.Bystander).ToList();
        var ours = MeasureSide(party, person);
        var theirs = MeasureSide(others, person);
        var (left, right) = SideWidths(width, ours);
        // Match the party's scale unless the creatures need to shrink further to fit.
        var partyFit = Stand(party, size, start + width * 0.01, left, ours, jump);
        Stand(others, size, start + width * 0.99 - right, right, theirs, jump, partyFit);
    }

    // Keep the same party formation as creatures arrive and leave, even between fights.
    internal static (double Party, double Creatures) SideWidths(double width, double ours)
    {
        // Sprites overhang their slots. Keep 14% clear between slots, plus 1% at each edge.
        var available = width * 0.84;
        var party = Math.Clamp(ours, width * 0.35, available / 2);
        return (party, available - party);
    }

    internal static int Rows(int count) => count < 3 ? 1 : 3;

    private static double MeasureSide(List<Actor> actors, double person)
    {
        var rows = Rows(actors.Count);
        var overlap = actors.Count switch { < 3 => 0.85, <= 6 => 0.50, _ => 0.42 };
        for (var i = 0; i < actors.Count; i++)
        {
            actors[i].Size = person * Tallness(actors[i]) * (1 - (0.10 * (i % rows)));
            actors[i].Slot = actors[i].Size * overlap;
        }
        return actors.Sum(actor => actor.Slot);
    }

    private static double Stand(List<Actor> actors, Size size, double left, double space, double natural, bool jump, double maxFit = 1)
    {
        if (actors.Count == 0) return maxFit;
        // They stand side by side in turn, each a step further back than the last, so that nobody is
        // right behind anybody else. The deeper the crowd, the more neighbours may overlap.
        var rows = Rows(actors.Count);
        var fit = Math.Min(maxFit, space / natural);
        var spare = (space - natural * fit) / (actors.Count + 1);
        var x = left + spare;
        for (var i = 0; i < actors.Count; i++)
        {
            var actor = actors[i];
            actor.Size *= fit;
            actor.Slot *= fit;
            actor.Goal = new Point(x + (actor.Slot / 2), size.Height * (0.95 - (0.13 * (i % rows))));
            x += actor.Slot + spare;
            if (jump || actor.Place == default)
            {
                actor.Place = actor.Goal;
            }
        }

        return fit;
    }

    /// <summary>
    /// Real heights, evened out so that a rat can still be seen beside a giant. Pictures fill their
    /// canvas, so the height of what is drawn on it counts too.
    /// </summary>
    private static double Tallness(Actor actor)
    {
        if (actor.Ours)
        {
            return 1;
        }

        var feet = actor.Entry?.HeightFeet ?? actor.Entry?.Size switch { "tiny" => 1.5, "small" => 3, "large" => 9, "huge" => 13, "massive" or "gigantic" => 17, _ => Human };
        var scale = Math.Clamp(Math.Pow(feet / Human, 0.6), 0.5, 1.45) * (actor.Bystander ? 0.8 : 1);
        var frames = actor.Sprite.Frames(Sprite.Idle);
        var share = frames.Length > 0 ? frames[0].Box.Height : 0.88;
        return Math.Min(scale * 0.88 / Math.Max(0.35, share), 1.6);
    }

    // ---- drawing --------------------------------------------------------------------------

    private static (string Name, bool Fallen) Pose(Actor actor, DateTime now)
    {
        if (actor.Is("dead"))
        {
            return actor.Sprite.Has("dead") ? ("dead", false) : actor.Sprite.Has("prone") ? ("prone", false) : (Sprite.Idle, true);
        }

        if (actor.Is("prone"))
        {
            return actor.Sprite.Has("prone") ? ("prone", false) : (Sprite.Idle, true);
        }

        if (now >= actor.ActsAt && now < actor.ActsAt + ActLength)
        {
            return (actor.Act == "cast" && !actor.Sprite.Has("cast") ? "attack" : actor.Act, false);
        }

        if (now >= actor.HurtAt && now < actor.HurtAt + FlashLength && actor.Sprite.Has("hurt"))
        {
            return ("hurt", false);
        }

        return (actor.Is("sitting") ? "sit" : actor.Is("kneeling") ? "kneel" : Sprite.Idle, false);
    }

    internal Rect PeopleBounds => new(_compass.IsVisible ? _compass.Bounds.Right + 4 : 6, 6,
        Math.Ceiling(Math.Max(_others.Width, _hidden.Width)) + 12, _others.Height + _hidden.Height + 4);

    internal Rect DeadBounds(double width)
    {
        if (_deadCount is not { } count) return default;
        var box = new Rect(width - count.Width - 18, 6, count.Width + 12, count.Height + 4);
        var people = PeopleBounds;
        var compass = _compass.IsVisible ? _compass.Bounds : default;
        return box.Intersects(people) || box.Intersects(compass)
            ? box.WithY(Math.Max(people.Bottom, compass.Bottom) + 3) : box;
    }

    internal IReadOnlyList<(Rect Box, FormattedText Label, string Tip)> HazardSigns => _signs;

    // Reuse the measured names while the fight animates. Equal names are still separate hazards.
    private void ArrangeHazards(double width)
    {
        if (_game.Hazards.Count == 0 && _hazards.Length == 0) return;
        var people = PeopleBounds;
        var dead = DeadBounds(width);
        var right = dead.Width > 0 && dead.Top < people.Bottom ? dead.Left - 4 : width - 6;
        var space = new Rect(people.Right + 4, people.Top, right - people.Right - 4, people.Height);
        if (width >= 40 && space.Width < 32)
        {
            // Very narrow docks may have room for just one sign on a second line beside Dead.
            var top = Math.Max(people.Bottom, _compass.IsVisible ? _compass.Bounds.Bottom : 0) + 3;
            right = dead.Bottom > top ? dead.Left - 4 : width - 6;
            space = right >= 38 ? new Rect(6, top, right - 6, people.Height)
                : new Rect(6, dead.Bottom + 3, width - 12, people.Height);
        }
        if (space == _hazardSpace && _game.Hazards.SequenceEqual(_hazards)) return;

        if (_hazardTip is not null) SetHover(null);
        _hazardSpace = space;
        _hazards = _game.Hazards.ToArray();
        _signs.Clear();
        if (_hazards.Length == 0 || width < 40) return;

        const int gap = 3, minimum = 56, more = 36;
        var available = space.Width + gap;
        var shown = _hazards.Length;
        if (shown > 1 && shown * minimum > available)
            shown = Math.Max(available >= 68 ? 1 : 0, (int)((available - more) / minimum));
        var overflow = shown < _hazards.Length;
        var slot = Math.Min(128, Math.Floor((available - (overflow ? more : 0)) / Math.Max(1, shown)));
        var left = space.Left;
        for (var i = 0; i < shown; i++)
        {
            var name = _hazards[i].Name;
            Add(name, name, slot - gap);
        }
        if (overflow)
            Add($"+{_hazards.Length - shown}", string.Join("\n", _hazards.Skip(shown).Select(hazard => hazard.Name)), space.Right - left);

        void Add(string text, string tip, double room)
        {
            var label = HudTheme.Label(text, HudTheme.Semi, 13, RoomList.Warning, room - 6);
            var box = new Rect(left, space.Top, Math.Min(room, Math.Max(28, Math.Ceiling(label.Width) + 8)), space.Height);
            _signs.Add((box, label, tip));
            left = box.Right + gap;
        }
    }

    public override void Render(DrawingContext context)
    {
        var now = DateTime.UtcNow;
        var all = new Rect(Bounds.Size);
        DrawPlace(context, all);
        foreach (var actor in _actors.OrderBy(actor => actor.Place.Y))
        {
            DrawActor(context, actor, now);
        }

        foreach (var burst in _bursts.Where(burst => now >= burst.At))
        {
            var frames = burst.Sprite.Frames(Sprite.Idle);
            if (frames.Length > 0)
            {
                var frame = frames[Math.Min(frames.Length - 1, (int)((now - burst.At) / burst.Frame))];
                var width = Math.Max(90, burst.Over.Size * 1.05) * burst.Scale;
                context.DrawImage(frame.Image, frame.Source, burst.Over.Body.Center is var at ? new Rect(at.X - (width / 2), at.Y - (width / 2), width, width) : all);
            }
        }

        // Labels go on last so that no creature hides another's health.
        var crowded = _actors.Count(actor => !actor.Ours) > 6 || Bounds.Width < 420;
        var taken = new List<Rect>();
        if (_compass.IsVisible) taken.Add(_compass.Bounds);
        var people = PeopleBounds;
        taken.Add(people);
        context.DrawRectangle(CountBack, null, people, 3, 3);
        context.DrawText(_others, new Point(people.X + 6, people.Y + 2));
        context.DrawText(_hidden, new Point(people.X + 6, people.Y + 2 + _others.Height));
        foreach (var (sign, label, _) in _signs)
        {
            taken.Add(sign);
            context.DrawRectangle(CountBack, null, sign, 3, 3);
            using (context.PushTransform(Matrix.CreateTranslation(sign.Center.X - 7, sign.Y + 3)))
                context.DrawGeometry(RoomList.Warning, null, RoomList.HazardIcon);
            context.DrawText(label, new Point(sign.Center.X - label.Width / 2, sign.Bottom - label.Height - 2));
        }
        if (_deadCount is { } count)
        {
            var box = DeadBounds(all.Width);
            taken.Add(box);
            context.DrawRectangle(CountBack, null, box, 3, 3);
            context.DrawText(count, new Point(box.X + 6, box.Y + 2));
        }

        foreach (var actor in _actors.Where(actor => actor.LeftAt is null).OrderByDescending(actor => actor.Current || actor.Ours)
                     .ThenByDescending(actor => actor == _hover).ThenByDescending(actor => actor.Place.Y))
        {
            DrawLabel(context, actor, crowded, taken);
        }

        foreach (var floater in _floaters.Where(floater => now >= floater.At))
        {
            var age = (now - floater.At) / FloatLength;
            var label = HudTheme.Label(floater.Text, HudTheme.CapsHeavy, floater.Size, floater.Brush);
            var x = Math.Clamp(floater.Over.Body.Center.X + floater.Side - (label.Width / 2), 2, Math.Max(2, all.Width - label.Width - 2));
            var y = Math.Max(2, floater.Over.Body.Center.Y - (floater.Size / 2) - (age * 46));
            using var fade = context.PushOpacity(age < 0.6 ? 1 : (1 - age) / 0.4);
            if (label.BuildGeometry(new Point(x, y)) is { } shape)
            {
                context.DrawGeometry(null, Outline, shape);
            }

            context.DrawText(label, new Point(x, y));
        }
    }

    private void DrawPlace(DrawingContext context, Rect all)
    {
        var image = _scene?.File is { } file ? ArtLibrary.Painting(file) : null;
        // Not while the right one is still being read, or the default would flash up first.
        image ??= (_place ?? (_scene?.File is null ? ArtLibrary.DefaultPlace : null)) is { } place ? ArtLibrary.Painting(place) : null;
        if (image is not null)
        {
            DrawPainting(context, image, all);
        }
        else
        {
            var horizon = all.Height * 0.6;
            context.FillRectangle(Sky, all.WithHeight(horizon));
            context.FillRectangle(Floor, new Rect(0, horizon, all.Width, all.Height - horizon));
        }

        foreach (var item in _scene?.Sprites ?? [])
        {
            DrawRoomSprite(context, item, all.Size);
        }
    }

    /// <summary>Somebody or something that belongs to the room, behind the fighters.</summary>
    private static void DrawRoomSprite(DrawingContext context, RoomSprite item, Size size)
    {
        var frames = ArtLibrary.RoomArt(item.Art).Frames(Sprite.Idle);
        if (frames.Length == 0)
        {
            return;
        }

        var frame = frames[(int)(DateTime.UtcNow.Ticks / Slow.Ticks % frames.Length)];
        var width = StageWidth(size);
        var tall = Person(size) * Math.Clamp(item.Height, 0.1, 3) / Math.Max(0.05, frame.Box.Height);
        var wide = tall * frame.Source.Width / Math.Max(1, frame.Source.Height);
        var middle = ((size.Width - width) / 2) + (width * Math.Clamp(item.X, 0, 1));
        var box = new Rect(middle - (wide * frame.Box.Center.X), (size.Height * 0.88) - (tall * frame.Box.Bottom), wide, tall);
        context.DrawImage(frame.Image, frame.Source, box);
    }

    private static double StageWidth(Size size) => Math.Min(size.Width, size.Height * WidestStage);

    private static double Person(Size size) => Math.Min(size.Height * 0.62, StageWidth(size) * 0.3);

    /// <summary>
    /// Fills the panel with the ground at the bottom. A panel too wide for the painting gets mirrored
    /// copies at the sides, which meet without a seam, instead of a close-up of the floor.
    /// </summary>
    private static void DrawPainting(DrawingContext context, Bitmap image, Rect all)
    {
        var (wide, tall) = (image.Size.Width, image.Size.Height);
        var scale = Math.Max(all.Height / tall, Math.Min(all.Width / wide, all.Height / (tall * LeastHeight)));
        var shown = all.Height / scale;
        var width = wide * scale;
        var from = new Rect(0, tall - shown, wide, shown);
        var left = (all.Width - width) / 2;
        var sides = Math.Max(0, (int)Math.Ceiling(left / width));
        for (var i = -sides; i <= sides; i++)
        {
            var x = left + (i * width);
            var flip = i % 2 == 0 ? Matrix.Identity : Matrix.CreateScale(-1, 1) * Matrix.CreateTranslation((2 * x) + width, 0);
            using var _ = context.PushTransform(flip);
            context.DrawImage(image, from, new Rect(x - 0.5, 0, width + 1, all.Height));
        }

        // The copies sink into shadow, so the eye stays on the fight.
        if (left > 1)
        {
            context.FillRectangle(ShadeLeft, new Rect(0, 0, left, all.Height));
            context.FillRectangle(ShadeRight, new Rect(all.Width - left, 0, left, all.Height));
        }
    }

    private void DrawActor(DrawingContext context, Actor actor, DateTime now)
    {
        var (pose, fallen) = Pose(actor, now);
        var frames = actor.Sprite.Frames(pose);
        var acting = now >= actor.ActsAt && now < actor.ActsAt + ActLength;
        var feet = actor.Place;
        if (acting && !actor.Is("prone"))
        {
            var step = Math.Sin((now - actor.ActsAt) / ActLength * Math.PI);
            feet += new Point(step * StageWidth(Bounds.Size) * (actor.Act == "cast" ? 0.015 : 0.07) * (actor.Ours ? 1 : -1), 0);
        }

        var hurting = now >= actor.HurtAt && now < actor.HurtAt + FlashLength;
        if (hurting)
        {
            feet += new Point(Math.Sin((now - actor.HurtAt).TotalMilliseconds / 14) * 4, 0);
        }

        var size = actor.Size;
        var ground = new Rect(feet.X - (size * 0.3), feet.Y - (size * 0.04), size * 0.6, size * 0.08);
        context.DrawEllipse(Shadow, actor.Current ? Ring : actor == _hover ? HoverRing : null, ground);
        if (frames.Length == 0)
        {
            actor.Body = new Rect(feet.X - (size * 0.25), feet.Y - (size * 0.8), size * 0.5, size * 0.8);
            return;
        }

        var at = pose is Sprite.Idle or "prone" or "dead" or "sit" or "kneel"
            ? (int)(now.Ticks / Slow.Ticks % frames.Length)
            : (int)Math.Clamp((now - (pose == "hurt" ? actor.HurtAt : actor.ActsAt)) / (pose == "hurt" ? FlashLength : ActLength) * frames.Length, 0, frames.Length - 1);
        var frame = frames[at];
        var canvas = size * actor.Sprite.ScaleOf(frame);
        if (pose is "prone" or "dead")
        {
            // Lying down is long: no longer than it was tall, give or take.
            canvas = Math.Min(canvas, size * 1.15 / Math.Max(0.3, frame.Box.Width));
        }

        var box = new Rect(feet.X - (canvas / 2), feet.Y - (canvas * FeetLine), canvas, canvas);
        var over = Math.Max(0, box.X + ((frame.Box.X + frame.Box.Width) * canvas) - Bounds.Width + 2);
        box = box.Translate(new Vector(-over + Math.Max(0, 2 - (box.X - over + (frame.Box.X * canvas))), 0));
        if (!actor.Is("dead") && !actor.Is("prone") && (actor.Is("flying") || actor.Is("hovering")))
        {
            box = box.Translate(new Vector(0, -size * 0.14));
        }

        var body = new Rect(box.X + (frame.Box.X * canvas), box.Y + (frame.Box.Y * canvas), frame.Box.Width * canvas, frame.Box.Height * canvas);
        var turn = Matrix.Identity;
        if (fallen)
        {
            turn = Fall(actor, ref body, feet);
        }

        actor.Body = body;
        var opacity = (actor.Is("dead") ? 0.55 : actor.Is("hidden") || actor.Is("invisible") ? 0.45 : actor.Bystander ? 0.7 : 1)
            * (actor.LeftAt is { } left ? Math.Clamp(1 - ((now - left) / LeaveLength), 0, 1) : 1)
            * (hurting && (int)((now - actor.HurtAt).TotalMilliseconds / 60) % 2 == 0 ? 0.35 : 1);
        using var fade = context.PushOpacity(opacity);
        using (context.PushTransform(turn))
        {
            context.DrawImage(frame.Image, frame.Source, box);
        }

        if (!actor.Is("dead"))
        {
            DrawConditions(context, actor);
        }
    }

    /// <summary>Without a picture for lying down, two-legged ones tip over backwards and the rest roll onto their backs.</summary>
    private static Matrix Fall(Actor actor, ref Rect body, Point feet)
    {
        if (actor.Sprite.Body is "biped" or "hybrid" or "plant" or "elemental")
        {
            var angle = (actor.Ours ? -1 : 1) * Math.PI / 2;
            var middle = body.Center;
            var lying = new Rect(middle.X - (body.Height / 2), feet.Y - body.Width, body.Height, body.Width);
            var turn = Matrix.CreateTranslation(-middle.X, -middle.Y) * Matrix.CreateRotation(angle) * Matrix.CreateTranslation(lying.Center.X, lying.Center.Y);
            body = lying;
            return turn;
        }

        var center = body.Center.Y;
        return Matrix.CreateTranslation(0, -center) * Matrix.CreateScale(1, -1) * Matrix.CreateTranslation(0, center);
    }

    private static void DrawConditions(DrawingContext context, Actor actor)
    {
        var body = actor.Body;
        void Over(string effect)
        {
            var frames = ArtLibrary.EffectSprite(effect).Frames(Sprite.Idle);
            if (frames.Length > 0)
            {
                var frame = frames[frames.Length / 2];
                var width = Math.Max(body.Width, body.Height) * 0.95;
                using var fade = context.PushOpacity(0.75);
                context.DrawImage(frame.Image, frame.Source, new Rect(body.Center.X - (width / 2), body.Center.Y - (width / 2), width, width));
            }
        }

        if (actor.Is("immobile"))
        {
            Over("bind");
        }

        if (actor.Is("rooted"))
        {
            Over("vines");
        }

        if (actor.Is("webbed"))
        {
            var width = Math.Min(body.Width, body.Height) * 0.95;
            using var fade = context.PushOpacity(0.85);
            HudTheme.Art(context, HudArt.Web, body.Center.X - (width / 2), body.Center.Y - (width / 2), width / 40);
        }

        if (actor.Ours && actor.Is("stunned"))
        {
            var width = Math.Clamp(actor.Size * 0.3, 24, 46);
            HudTheme.Art(context, HudArt.Stun, body.X + (body.Width * 0.62) - (width / 2), body.Y - (width * 0.35), width / 40);
        }

        if (actor.Ours && actor.Is("sleeping"))
        {
            HudTheme.Text(context, "z z z", HudTheme.CapsHeavy, 20, HudTheme.White, body.Right - 20, body.Y + 6);
        }
    }

    internal Rect LabelBounds(string id) => _actors.Find(actor => actor.Id == id)?.Label ?? default;

    private void DrawLabel(DrawingContext context, Actor actor, bool crowded, List<Rect> taken)
    {
        var full = !crowded || actor.Current || actor == _hover || (actor.Ours && Bounds.Width >= 420);
        var limit = actor.Ours ? 180 : Math.Max(10, Bounds.Width / 2 - 4);
        var width = Math.Min(limit, Math.Clamp(actor.Slot, !full && !actor.Ours && Bounds.Width < 340 ? 46 : 56, full ? 170 : 90));
        var name = full ? HudTheme.Label(actor.Name, HudTheme.Semi, 13, actor.Ours ? HudTheme.Gold : actor.Bystander ? HudTheme.Muted : Hostile,
            Math.Min(limit - 8, Math.Max(width, 150))) : null;
        var step = full ? 21 : 17;
        var room = Math.Min(limit - 8, full ? Math.Max(width, 150) : actor.Ours ? 90 : width - 8);
        var count = Math.Min(actor.Icons.Count, (int)(room / step));
        if (count < actor.Icons.Count) count = Math.Max(0, count - 1);
        var caption = count < actor.Icons.Count ? $"+{actor.Icons.Count - count}" : actor.Words;
        var words = caption.Length > 0 ? HudTheme.Label(caption, HudTheme.Semi, 13, Condition, Math.Min(room - count * step, Math.Max(width, 90))) : null;
        var stripHeight = Math.Max(count > 0 ? step : 0, words?.Height ?? 0);
        var stripWidth = count * step + (words?.Width ?? 0);
        var bar = actor.Health >= 0 && !actor.Bystander && !actor.Is("dead");
        var height = (name?.Height ?? 0) + stripHeight + (bar ? 14 : 0);
        if (height == 0)
        {
            actor.Label = default;
            return;
        }

        var reach = Math.Max(width, Math.Max(stripWidth, name?.Width ?? 0) + 8);
        var half = (actor.Ours ? width : reach) / 2;
        var left = (actor.Ours ? 0 : Bounds.Width / 2) + half + 2;
        var middle = Math.Clamp(actor.Place.X, left, Math.Max(left, Bounds.Width - half - 2));
        var y = Math.Clamp(actor.Body.Y - height - (actor.Ours && actor.Is("stunned") ? 16 : 4), 2, Math.Max(2, Bounds.Height - height - 2));
        double Above(double top)
        {
            while (top >= 2 && taken.FirstOrDefault(other => other.Intersects(new Rect(middle - (reach / 2), top, reach, height))) is { Height: > 0 } other)
                top = other.Y - height - 1;
            return top;
        }

        var preferred = y;
        y = Above(y);
        // In a crowd try to keep at least the health bar. Prefer full labels on hover.
        if (y < 2 && !full && !actor.Ours && bar && stripHeight > 0)
        {
            height -= stripHeight;
            preferred += stripHeight;
            stripHeight = 0;
            y = Above(preferred);
        }
        if (y < 2 && (!actor.Ours || middle - reach / 2 < PeopleBounds.Right || _signs.Count > 0))
        {
            // No space above. Keep the selected and hovered labels readable instead
            // of stacking the rest of a crowd on top of them at the upper edge.
            y = preferred;
            while (taken.FirstOrDefault(other => other.Intersects(new Rect(middle - (reach / 2), y, reach, height))) is { Height: > 0 } below)
                y = below.Bottom + 1;
            // Keep the first label pushed just below the warnings, even on a narrow panel.
            var underSigns = _signs.Count > 0 && y == _signs[0].Box.Bottom + 1;
            if (!actor.Ours && !actor.Current && actor != _hover && !underSigns && y + height > actor.Body.Y)
            {
                actor.Label = default;
                return;
            }
            // A second row of hazards can leave room for only the name and health bar.
            // Keep conditions in the hover tip instead of clamping their icons over a warning.
            var bottom = Bounds.Height - 2;
            if (stripHeight > 0 && (bar || name is not null) && y + height > bottom &&
                _signs.Any(sign => sign.Box.Intersects(new Rect(middle - reach / 2, bottom - height, reach, height))))
            {
                height -= stripHeight;
                stripHeight = 0;
            }
            y = Math.Min(y, Math.Max(2, bottom - height));
        }

        y = Math.Max(2, y);
        actor.Label = new Rect(middle - (reach / 2), y, reach, height);
        taken.Add(actor.Label);
        if (stripHeight > 0)
        {
            var x = middle - stripWidth / 2;
            context.DrawRectangle(Plate, null, new Rect(x - 4, y, stripWidth + 8, stripHeight), 2, 2);
            for (var i = 0; i < count; i++)
            {
                HudTheme.Art(context, actor.Icons[i].Art, x + 1, y + 1, (step - 2) / 40.0);
                x += step;
            }
            if (words is not null) context.DrawText(words, new Point(x, y + (stripHeight - words.Height) / 2));
            y += stripHeight;
        }

        if (name is not null)
        {
            var x = middle - name.Width / 2;
            context.DrawRectangle(Plate, null, new Rect(x - 4, y, name.Width + 8, name.Height), 2, 2);
            context.DrawText(name, new Point(x, y));
            y += name.Height;
        }

        if (bar)
        {
            var box = new Rect(middle - (width / 2), y + 1, width, 13);
            HudTheme.Meter(context, box, MeterStyle.Health, string.Empty, string.Empty, actor.Health, 0, showPercent: false);
            var text = HudTheme.Label(actor.HealthText, HudTheme.Bold, width < 56 ? 10 : 12, HudTheme.White, width - 4);
            context.DrawText(text, new Point(middle - (text.Width / 2), box.Center.Y - (text.Height / 2)));
        }
    }

    // ---- pointer --------------------------------------------------------------------------

    // Labels are painted over the front row, including when shifted to avoid another name.
    private Actor? At(Point point) =>
        _actors.FirstOrDefault(actor => actor.LeftAt is null && actor.Label.Contains(point)) ??
        _actors.Where(actor => actor.LeftAt is null && actor.Body.Contains(point)).MaxBy(actor => actor.Place.Y);

    private string? HazardAt(Point point) => _signs.FirstOrDefault(sign => sign.Box.Contains(point)).Tip;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        var tip = HazardAt(point);
        SetHover(e.Source == this && tip is null ? At(point) : null, tip);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetHover(null);
    }

    private void SetHover(Actor? over, string? hazardTip = null)
    {
        if (over == _hover && hazardTip == _hazardTip) return;
        _hover = over;
        _hazardTip = hazardTip;
        if (over is null && hazardTip is null) ToolTip.SetIsOpen(this, false);
        ToolTip.SetTip(this, hazardTip ?? over?.ConditionTip);
        Cursor = over is null || (over.Ours && over.Id != BattleReader.Me) ? Cursor.Default : HudTheme.Hand;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Source != this) return;
        var point = e.GetPosition(this);
        if (HazardAt(point) is not null)
        {
            e.Handled = true;
            return;
        }
        if (At(point) is not { } actor) return;

        var button = e.GetCurrentPoint(this).Properties;
        if (actor.Id == BattleReader.Me)
        {
            LookRequested?.Invoke();
        }
        else if (actor.Foe is { } foe && button.IsLeftButtonPressed)
        {
            _vm.TargetFromHud(foe.Id);
        }
        else if (actor.Foe is { } other && button.IsRightButtonPressed)
        {
            _menu(other, e);
        }

        e.Handled = true;
    }
}
