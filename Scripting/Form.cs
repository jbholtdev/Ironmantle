using System.Text.Json;

namespace Ironmantle.Scripting;

/// <summary>
/// A form written in this script, in a comment such as /* form heal "Group Heal" ... */. It is a panel like any other:
/// you can dock it, put it in a tab or let it float.
/// </summary>
public sealed class Form
{
    private const int QuietMilliseconds = 40;

    private readonly ScriptRun _run;
    private readonly int _number;
    private readonly Dictionary<string, FormControl> _controls;
    private readonly HashSet<string> _dirty = [];
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Form(ScriptRun run, int number, FormDesign design)
    {
        _run = run;
        _number = number;
        Name = design.Name;
        Title = design.Title;
        var controls = design.Controls();
        _controls = design.All().Zip(controls).ToDictionary(both => both.First.Id, both => new FormControl(this, both.First, both.Second), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Its name in the script.</summary>
    public string Name { get; }

    /// <summary>What it says on its tab.</summary>
    public string Title { get; }

    /// <summary>Whether it is still in the window.</summary>
    public bool IsOpen => !_closed.Task.IsCompleted;

    /// <summary>Waits until the form is closed, by you or by the script: await form.Closed.</summary>
    public Task Closed => _closed.Task.WaitAsync(_run.Token);

    /// <summary>You closed it, not the script.</summary>
    internal bool ByPlayer { get; private set; }

    /// <summary>One of its controls, by the name it has in the form.</summary>
    public FormControl this[string name] => _controls.GetValueOrDefault(name) is { } control && control.Part.Name.Length > 0
        ? control
        : throw new ArgumentException($"There is nothing called \"{name}\" in the form {Name}.");

    /// <summary>
    /// Shows a form of this script. The script goes on right away, and stays until the form is closed. Opening one that is
    /// open already gives you the same one.
    /// </summary>
    public static Form Open(string name) => ScriptRun.Here.OpenForm(name, null);

    /// <summary>The same, over the game (true) or in the dock (false), whatever the form itself says.</summary>
    public static Form Open(string name, bool popup) => ScriptRun.Here.OpenForm(name, popup);

    /// <summary>Takes the form away.</summary>
    public void Close()
    {
        if (_closed.TrySetResult())
        {
            _run.TellForm(new FromHost { Start = _number, Act = "close" });
        }
    }

    internal int Number => _number;

    internal void Show(bool popup, int width) => _run.TellForm(new FromHost
    {
        Start = _number,
        Act = "open",
        Name = Name,
        Text = Title,
        PopUp = popup,
        Width = width,
        Controls = _controls.Values.Select(control => control.Now).ToList()
    });

    /// <summary>Changes made close together go out together, so a table can be cleared and filled again without a flicker.</summary>
    internal void Changed(FormControl control)
    {
        _ = _run.Token;
        lock (_dirty)
        {
            _dirty.Add(control.Part.Id);
            if (_dirty.Count > 1)
            {
                return;
            }
        }

        _ = SendSoonAsync();
    }

    private async Task SendSoonAsync()
    {
        await Task.Delay(QuietMilliseconds);
        List<WireControl> news;
        lock (_dirty)
        {
            news = _dirty.Select(id => _controls[id].Now).ToList();
            _dirty.Clear();
        }

        if (IsOpen)
        {
            _run.TellForm(new FromHost { Start = _number, Act = "set", Controls = news });
        }
    }

    /// <summary>The player used a control, or closed the form if there is no name. On the script's own thread.</summary>
    internal void Take(string control, string json)
    {
        if (control.Length == 0)
        {
            ByPlayer = IsOpen;
            _closed.TrySetResult();
        }
        else if (IsOpen && _controls.GetValueOrDefault(control) is { } used)
        {
            used.Use(json).Run(_run);
        }
    }
}

/// <summary>One thing in a form.</summary>
public sealed class FormControl
{
    private const int MostRows = 500;

    private readonly Form _form;
    private readonly List<List<WireCell>> _rows = [];
    private FormEvent _clicked = new();
    private WireControl _now;

    internal FormControl(Form form, FormPart part, WireControl now)
    {
        _form = form;
        Part = part;
        _now = now;
    }

    internal FormPart Part { get; }

    internal WireControl Now => HasRows ? _now with { Value = JsonSerializer.Serialize(_rows, Wire.Default.ListListWireCell) } : _now;

    private bool HasRows => Part.Kind is "list" or "table";

    /// <summary>Its name in the form.</summary>
    public string Name => Part.Name;

    /// <summary>
    /// What it says: a label's or button's text, what is typed in a field, or what is picked in a drop-down. For the rest,
    /// the words next to it.
    /// </summary>
    public string Text
    {
        get => HasValue ? String(_now.Value) : _now.Text ?? string.Empty;
        set => Set(HasValue ? _now with { Value = WireControl.Json(value ?? string.Empty) } : _now with { Text = value });
    }

    private bool HasValue => Part.Kind is "label" or "button" or "field" or "choice";

    /// <summary>The words in front of a field or drop-down.</summary>
    public string Caption
    {
        get => _now.Text ?? string.Empty;
        set
        {
            Only("Caption", "field", "choice");
            Set(_now with { Text = value });
        }
    }

    /// <summary>Whether a tick box is ticked.</summary>
    public bool Checked
    {
        get
        {
            Only("Checked", "toggle");
            return _now.Value == "true";
        }
        set
        {
            Only("Checked", "toggle");
            Set(_now with { Value = WireControl.Json(value) });
        }
    }

    /// <summary>How far a bar is.</summary>
    public double Value
    {
        get
        {
            Only("Value", "bar");
            return JsonSerializer.Deserialize<double>(_now.Value!);
        }
        set
        {
            Only("Value", "bar");
            Set(_now with { Value = WireControl.Json(double.IsFinite(value) ? value : 0) });
        }
    }

    /// <summary>The number at which a bar is full, 100 unless you say.</summary>
    public double Max
    {
        get => _now.Max;
        set
        {
            Only("Max", "bar");
            Set(_now with { Max = value });
        }
    }

    /// <summary>What a bar says at its end, instead of its numbers.</summary>
    public string? Note
    {
        get => _now.Note;
        set
        {
            Only("Note", "bar");
            Set(_now with { Note = value });
        }
    }

    /// <summary>What a drop-down has to pick from.</summary>
    public IReadOnlyList<string> Choices
    {
        get => _now.Choices ?? [];
        set
        {
            Only("Choices", "choice");
            Set(_now with { Choices = [.. value] });
        }
    }

    /// <summary>What is picked in a drop-down, or the tab that is open. You can set a tab by its name too.</summary>
    public string Selected
    {
        get
        {
            Only("Selected", "choice", "tabs");
            return Part.Kind == "choice" ? Text : (Part.Parts.Find(tab => tab.Id == String(_now.Value)) ?? Part.Parts.FirstOrDefault())?.Text ?? string.Empty;
        }
        set
        {
            Only("Selected", "choice", "tabs");
            Set(_now with
            {
                Value = WireControl.Json(Part.Kind == "choice" ? value : FormText.Tab(Part, value)?.Id ?? throw new ArgumentException($"There is no tab called \"{value}\" in {Name}."))
            });
        }
    }

    /// <summary>The row of a list or table that was clicked last, cell by cell. Empty before that.</summary>
    public IReadOnlyList<string> Row { get; private set; } = [];

    /// <summary>One of the names red, orange, amber, green, blue, purple, gold, gray and white, or #rrggbb.</summary>
    public string? Color
    {
        get => _now.Color;
        set => Set(_now with { Color = value });
    }

    /// <summary>What the mouse shows over it, or the grayed words in an empty field.</summary>
    public string? Hint
    {
        get => _now.Hint;
        set => Set(_now with { Hint = value });
    }

    /// <summary>False grays it out, with everything in it.</summary>
    public bool Enabled
    {
        get => !_now.Disabled;
        set => Set(_now with { Disabled = !value });
    }

    /// <summary>False takes it out of sight, with everything in it.</summary>
    public bool Visible
    {
        get => !_now.Hidden;
        set => Set(_now with { Hidden = !value });
    }

    /// <summary>
    /// What happens when a button, or a row of a list or table, is clicked:
    /// form["heal"].Clicked += async () => await Game.Send("cure");
    /// </summary>
    public FormEvent Clicked
    {
        get => _clicked;
        set
        {
            Only("Clicked", "button", "list", "table");
            _clicked = value;
            if (HasRows && _now.Click != _clicked.Any)
            {
                Set(_now with { Click = _clicked.Any });
            }
        }
    }

    private FormEvent _changed = new();

    /// <summary>What happens when you change a field, tick box, drop-down or tab. A field counts as changed on Enter, or when you leave it.</summary>
    public FormEvent Changed
    {
        get => _changed;
        set
        {
            Only("Changed", "field", "toggle", "choice", "tabs");
            _changed = value;
        }
    }

    /// <summary>
    /// Adds a line to a list, or a row to a table: Add("Alaric", 54). For a color, give a cell as new Cell("54%", "red").
    /// The oldest go after 500.
    /// </summary>
    public void Add(params object?[] cells)
    {
        Only("Add", "list", "table");
        lock (_rows)
        {
            _rows.Add((cells ?? []).Select(cell => cell is Cell made ? new WireCell(made.Text, made.Color) : new WireCell(cell?.ToString() ?? string.Empty)).ToList());
            if (_rows.Count > MostRows)
            {
                _rows.RemoveAt(0);
            }
        }

        _form.Changed(this);
    }

    /// <summary>Empties a list, table or field.</summary>
    public void Clear()
    {
        Only("Clear", "list", "table", "field");
        if (Part.Kind == "field")
        {
            Text = string.Empty;
            return;
        }

        _rows.Clear();
        _form.Changed(this);
    }

    /// <summary>How many lines a list or table has.</summary>
    public int Count => _rows.Count;

    private static string String(string? json) => json is null ? string.Empty : JsonSerializer.Deserialize<string>(json) ?? string.Empty;

    private void Only(string what, params string[] kinds)
    {
        if (!kinds.Contains(Part.Kind))
        {
            throw new InvalidOperationException($"\"{Name}\" is a {Part.Kind}, and that has no {what}.");
        }
    }

    private void Set(WireControl now)
    {
        if (now != _now)
        {
            _now = now;
            _form.Changed(this);
        }
    }

    internal FormEvent Use(string json)
    {
        switch (Part.Kind)
        {
            case "list" or "table":
                Row = JsonSerializer.Deserialize<List<string>>(json) ?? [];
                return _clicked;
            case "button":
                return _clicked;
            default:
                _now = _now with { Value = json };
                return _changed;
        }
    }
}

/// <summary>A cell of a table with a color of its own.</summary>
public sealed class Cell(object? text, string? color = null)
{
    /// <summary>What it says.</summary>
    public string Text { get; } = text?.ToString() ?? string.Empty;

    /// <summary>One of the color names, or #rrggbb.</summary>
    public string? Color { get; } = color;
}

/// <summary>What a script does when something in a form is used. Add to it with +=.</summary>
public sealed class FormEvent
{
    private readonly Func<Task>[] _steps;

    internal FormEvent(params Func<Task>[] steps) => _steps = steps;

    internal bool Any => _steps.Length > 0;

    /// <summary>Adds something that takes time: += async () => await ...</summary>
    public static FormEvent operator +(FormEvent happens, Func<Task> step) => new([.. happens._steps, step]);

    /// <summary>Adds something quick: += () => ...</summary>
    public static FormEvent operator +(FormEvent happens, Action step) => new([.. happens._steps, () =>
    {
        step();
        return Task.CompletedTask;
    }]);

    internal void Run(ScriptRun run)
    {
        foreach (var step in _steps)
        {
            _ = run.StartJob(step);
        }
    }
}
