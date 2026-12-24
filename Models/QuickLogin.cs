using System;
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

    [JsonIgnore]
    public string Detail => $"{GameName}, {(ThroughLich ? "through Lich" : "direct")}";

    public bool IsFor(string account, string character, string gameCode) =>
        AccountName.Equals(account.Trim(), StringComparison.OrdinalIgnoreCase) &&
        CharacterName.Equals(character, StringComparison.OrdinalIgnoreCase) &&
        GameCode.Equals(gameCode, StringComparison.OrdinalIgnoreCase);
}
