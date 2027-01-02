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
    public const decimal ShortestWait = 0.1m;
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
        get => (double)RetrySeconds;
        set => RetrySeconds = double.IsNaN(value) ? 10 : (decimal)Math.Clamp(value, 0, LongestWait);
    }

    // Keep the control, file and retry timer in decimal units so 1.15 never becomes 1.14.
    internal static decimal LimitWait(decimal value) =>
        decimal.Round(Math.Clamp(value, ShortestWait, LongestWait), 2, MidpointRounding.ToZero);

    internal decimal RetrySeconds
    {
        get => WaitSeconds ?? WholeSeconds;
        set
        {
            var seconds = LimitWait(value);
            WholeSeconds = Math.Max(5, Math.Ceiling(seconds));
            WaitSeconds = seconds == WholeSeconds ? null : seconds;
        }
    }

    // Older windows expect an integer named Wait, with a five-second minimum. Read the two
    // fields independently so the precise value wins in either order.
    [JsonInclude, JsonPropertyName(nameof(Wait))]
    private decimal WholeSeconds { get; set; } = 10;

    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private decimal? WaitSeconds { get; set; }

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
        RetrySeconds = WaitSeconds ?? WholeSeconds;
        Excluded = (Excluded ?? []).Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        return this;
    }

    public void Save() => AppPaths.WriteWhole(FilePath, JsonSerializer.Serialize(this));
}
