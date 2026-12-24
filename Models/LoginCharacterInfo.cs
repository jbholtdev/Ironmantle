namespace Ironmantle.Models;

public sealed class LoginCharacterInfo
{
    public string CharacterName { get; init; } = string.Empty;

    public string CharacterCode { get; init; } = string.Empty;

    public string GameCode { get; init; } = "GS3";

    public string GameName { get; init; } = "GemStone IV";

    public override string ToString()
    {
        return $"{CharacterName} ({GameCode})";
    }
}
