using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ironmantle.Services;

/// <summary>What your characters do for each other when somebody in the group is in trouble. Shared by all windows.</summary>
public sealed class AssistSettings
{
    public const double ShortestWait = 0.1;
    public const int LongestWait = 120;

    public bool On { get; set; }

    /// <summary>Pull up those who are lying down.</summary>
    public bool Pull { get; set; } = true;

    public bool PullSitting { get; set; } = true;

    /// <summary>Off, because crossbow users kneel on purpose.</summary>
    public bool PullKneeling { get; set; }

    public bool Unstun { get; set; } = true;

    public bool Unweb { get; set; } = true;

    public bool Unpoison { get; set; } = true;

    public bool Undisease { get; set; } = true;

    public bool Surge { get; set; } = true;

    /// <summary>Troubadour's Rally, 40 mana. Off, because it is dear.</summary>
    public bool Rally { get; set; }

    /// <summary>Opens a closed group when one of your own characters wants in.</summary>
    public bool OpenGroup { get; set; } = true;

    /// <summary>Seconds before the same help is given to the same person again.</summary>
    [JsonIgnore]
    public double Wait
    {
        get => WaitSeconds ?? WholeSeconds;
        set
        {
            var seconds = double.IsNaN(value) ? 10 : Math.Clamp(value, ShortestWait, LongestWait);
            WholeSeconds = Math.Max(5, Math.Ceiling(seconds));
            WaitSeconds = seconds == WholeSeconds ? null : seconds;
        }
    }

    // Older windows expect an integer named Wait, with a five-second minimum. Read the two
    // fields independently so the precise value wins in either order.
    [JsonInclude, JsonPropertyName(nameof(Wait))]
    private double WholeSeconds { get; set; } = 10;

    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private double? WaitSeconds { get; set; }

    /// <summary>Characters who never help. They still get help.</summary>
    public List<string> Excluded { get; set; } = [];

    public bool Excludes(string name) => Excluded.Contains(name, StringComparer.OrdinalIgnoreCase);

    public static string FilePath => Path.Combine(AppPaths.Root, "assist.json");

    public static AssistSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<AssistSettings>(File.ReadAllText(FilePath)) is { } loaded)
            {
                return loaded.Repair();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // The defaults do: nobody helps.
        }

        return new AssistSettings();
    }

    public AssistSettings Repair()
    {
        Wait = WaitSeconds ?? WholeSeconds;
        Excluded = (Excluded ?? []).Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        return this;
    }

    public void Save() => AppPaths.WriteWhole(FilePath, JsonSerializer.Serialize(this));
}
