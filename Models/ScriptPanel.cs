using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Ironmantle.Models;

/// <summary>One control as a script describes it. A script always sends the whole control, never just a part.</summary>
public sealed record ScriptControl
{
    public string Id { get; init; } = string.Empty;

    /// <summary>label, bar, button, toggle, choice, field or table.</summary>
    public string Type { get; init; } = string.Empty;

    /// <summary>Controls with the same number sit side by side; 0 is a line of its own.</summary>
    public int Line { get; init; }

    /// <summary>The caption, for the kinds whose value is something else.</summary>
    public string? Text { get; init; }

    /// <summary>Text, a number, true or false, or for a table its rows.</summary>
    public JsonElement Value { get; init; }

    public double Max { get; init; } = 100;

    /// <summary>What a bar reads, instead of its numbers.</summary>
    public string? Note { get; init; }

    public string? Color { get; init; }

    public string? Hint { get; init; }

    public bool Enabled { get; init; } = true;

    /// <summary>Whether a table wants to hear about clicks.</summary>
    public bool Click { get; init; }

    public List<string>? Choices { get; init; }

    public List<string>? Columns { get; init; }

    public string ValueText => Value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => string.Empty,
        _ => Value.ToString()
    };

    public double ValueNumber => Value.ValueKind == JsonValueKind.Number && Value.TryGetDouble(out var number) ? number : 0;

    public bool ValueOn => Value.ValueKind == JsonValueKind.True;

    /// <summary>A table's rows. A cell is {"text": ..., "color": ...}.</summary>
    public List<List<ScriptCell>> Rows()
    {
        if (Value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return Value.EnumerateArray().Take(500).Where(row => row.ValueKind == JsonValueKind.Array)
            .Select(row => row.EnumerateArray().Take(20).Select(Cell).ToList()).ToList();

        static ScriptCell Cell(JsonElement cell) => cell.ValueKind == JsonValueKind.Object
            ? new ScriptCell(Part(cell, "text") ?? string.Empty, Part(cell, "color"))
            : new ScriptCell(cell.ToString(), null);

        static string? Part(JsonElement cell, string name) =>
            cell.TryGetProperty(name, out var part) && part.ValueKind != JsonValueKind.Null ? part.ToString() : null;
    }
}

public sealed record ScriptCell(string Text, string? Color);

/// <summary>What a script is told about a panel: any panel, not only its own.</summary>
public sealed record PanelInfo(string Id, string Title, string Shelf, bool Open, bool Showing, bool Floating);

/// <summary>A panel a running script put in this window. It lasts as long as the script's connection.</summary>
public sealed class ScriptPanel(string id, string title, string script, Action<string, object?> tell)
{
    private const int MostControls = 200;

    private readonly Dictionary<string, ScriptControl?> _news = [];
    private readonly HashSet<string> _held = [];
    private bool _told;

    /// <summary>The same every time the script runs, so the dock remembers where it goes.</summary>
    public string Id { get; } = "script:" + id;

    public string Title { get; } = title;

    /// <summary>The script wants it over the game instead of in a dock.</summary>
    public bool PopUp { get; init; }

    public string Script { get; } = script;

    /// <summary>There is news to collect. Raised off the UI thread, and not again until it is collected.</summary>
    public event Action? Changed;

    /// <summary>Tells the script that a control was used.</summary>
    public void Tell(string control, object? value) => tell(control, value);

    /// <summary>A new or changed control; null for one that is gone.</summary>
    public void Put(string control, ScriptControl? now)
    {
        lock (_news)
        {
            if (now is null)
            {
                _held.Remove(control);
            }
            else if (!_held.Contains(control) && _held.Count >= MostControls)
            {
                return;
            }
            else
            {
                _held.Add(control);
            }

            _news[control] = now;
            if (_told)
            {
                return;
            }

            _told = true;
        }

        Changed?.Invoke();
    }

    /// <summary>What changed since the last time. A control that changed often in between comes once.</summary>
    public List<(string Id, ScriptControl? Control)> Collect()
    {
        lock (_news)
        {
            var news = _news.Select(change => (change.Key, change.Value)).ToList();
            _news.Clear();
            _told = false;
            return news;
        }
    }
}
