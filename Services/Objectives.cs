using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ironmantle.Services;

/// <summary>One step of an objective. Max is 0 for a step with nothing to count.</summary>
public sealed record ObjectiveTask(string Text, int Count, int Max, bool Percent);

/// <summary>A bounty, society task or quest as the game lists it. Command accepts or abandons it; empty when it offers neither.</summary>
public sealed record Objective(string Id, string Type, bool Active, string Name, string Description, string Location, string Cadence)
{
    public List<ObjectiveTask> Tasks { get; } = [];

    /// <summary>In words, such as "1,000 experience".</summary>
    public List<string> Rewards { get; } = [];

    /// <summary>All done, only not handed in yet.</summary>
    public bool Complete { get; init; }

    public string Accept { get; set; } = string.Empty;

    public string Abandon { get; set; } = string.Empty;

    public bool IsBounty => Type.Equals("BOUNTY", StringComparison.OrdinalIgnoreCase);

    public bool IsSociety => Type.Equals("SOCIETY", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Collects the tags of one objectives block, then brings the list up to date in one go.</summary>
public sealed class ObjectiveReader
{
    private readonly List<Objective> _read = [];
    private string? _action;
    private bool _inside;

    public bool IsReading => _action is not null;

    public void Reset()
    {
        _action = null;
        _inside = false;
        _read.Clear();
    }

    /// <summary>Takes one tag. True when the block has ended and <paramref name="list"/> has changed.</summary>
    public bool Read(string name, bool closing, bool selfClosing, IReadOnlyDictionary<string, string> attrs, List<Objective> list)
    {
        string Attr(string key) => attrs.GetValueOrDefault(key, string.Empty);
        switch (name)
        {
            case "objectives":
                if (!closing)
                {
                    Reset();
                    _action = Attr("action");
                }

                if (closing || selfClosing)
                {
                    var changed = Apply(list);
                    Reset();
                    return changed;
                }

                break;

            case "objective":
                _inside = !closing && !selfClosing;
                if (!closing)
                {
                    _read.Add(new Objective(
                        Attr("id"),
                        Attr("type"),
                        !Attr("state").Equals("available", StringComparison.OrdinalIgnoreCase),
                        Attr("name").Trim(),
                        Attr("description").Trim(),
                        Attr("location").Trim(),
                        Attr("cadence").Trim())
                    {
                        Complete = Attr("state").Equals("complete", StringComparison.OrdinalIgnoreCase)
                    });
                }

                break;

            case "task" when _inside && !closing:
                _read[^1].Tasks.Add(new ObjectiveTask(
                    Attr("text").Trim(), Number(Attr("count")), Number(Attr("max")), Attr("units").StartsWith("percent", StringComparison.OrdinalIgnoreCase)));
                break;

            case "reward" when _inside && !closing:
                var amount = Attr("amount").Length > 0 ? Number(Attr("amount")).ToString("N0", CultureInfo.InvariantCulture) : string.Empty;
                var words = Attr("label").Length > 0 ? Attr("label") : Attr("type");
                _read[^1].Rewards.Add($"{amount} {words}".Trim());
                break;

            case "action" when _inside && !closing:
                if (Attr("type").Equals("accept", StringComparison.OrdinalIgnoreCase))
                {
                    _read[^1].Accept = Attr("cmd");
                }
                else if (Attr("type").Equals("abandon", StringComparison.OrdinalIgnoreCase))
                {
                    _read[^1].Abandon = Attr("cmd");
                }

                break;
        }

        return false;
    }

    private bool Apply(List<Objective> list)
    {
        switch (_action)
        {
            case "full-refresh":
                list.Clear();
                list.AddRange(_read);
                return true;

            case "delete-objective":
                return list.RemoveAll(known => _read.Any(gone => gone.Id == known.Id)) > 0;

            case "patch-objective":
                foreach (var fresh in _read)
                {
                    var index = list.FindIndex(known => known.Id == fresh.Id);
                    if (index < 0)
                    {
                        list.Add(fresh);
                    }
                    else
                    {
                        list[index] = fresh;
                    }
                }

                return _read.Count > 0;

            default:
                return false;
        }
    }

    private static int Number(string text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
}
