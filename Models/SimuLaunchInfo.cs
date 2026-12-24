namespace Ironmantle.Models;

public sealed class SimuLaunchInfo
{
    public string CharacterName { get; init; } = string.Empty;

    public string GameCode { get; init; } = "GS4";

    public string GameName { get; init; } = "GemStone IV";

    public string GameHost { get; init; } = string.Empty;

    public int GamePort { get; init; }

    public string LoginKey { get; init; } = string.Empty;

    public string RawGameHost { get; init; } = string.Empty;

    public int RawGamePort { get; init; }
}
