using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Ironmantle.Models;

/// <summary>A character saved for one-click login. The password stays in the encrypted account store.</summary>
public sealed class QuickLogin
{
    public string AccountName { get; set; } = string.Empty;

    public string CharacterName { get; set; } = string.Empty;

    public string GameCode { get; set; } = "GS3";

    public string GameName { get; set; } = "GemStone IV";

    public bool ThroughLich { get; set; } = true;

    private List<string> _groups = [];
    private string? _groupText;

    /// <summary>Names of the groups this character is started with.</summary>
    public List<string> Groups
    {
        get => _groups;
        set => _groups = value ?? [];
    }

    /// <summary>The groups as typed on the login screen, with commas between them.</summary>
    [JsonIgnore]
    public string GroupText
    {
        get => _groupText ?? string.Join(", ", Groups);
        set
        {
            if (value is not null && value != GroupText)
            {
                _groupText = value;
                Groups = ReadGroups(value);
            }
        }
    }

    public static List<string> ReadGroups(string? text) =>
        (text ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    [JsonIgnore]
    public bool GroupsEdited => _groupText is not null;

    [JsonIgnore]
    public bool HasGroups => Groups.Count > 0;

    [JsonIgnore]
    public string Detail => $"{GameName}, {(ThroughLich ? "through Lich" : "direct")}";

    public bool IsSameAs(QuickLogin other) => IsFor(other.AccountName, other.CharacterName, other.GameCode);

    public bool IsFor(string account, string character, string gameCode) =>
        AccountName.Equals(account.Trim(), StringComparison.OrdinalIgnoreCase) &&
        CharacterName.Equals(character, StringComparison.OrdinalIgnoreCase) &&
        GameCode.Equals(gameCode, StringComparison.OrdinalIgnoreCase);
}
