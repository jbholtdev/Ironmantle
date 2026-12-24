using System.Collections.Generic;

namespace Ironmantle.Models;

public enum LichTagState
{
    Open,
    Closed
}

public sealed class LichTag
{
    public LichTag(string name, string gameName = "")
    {
        Name = name;
        GameName = gameName;
    }

    public string Name { get; }

    public string GameName { get; }

    public Dictionary<string, string> Attrs { get; } = [];

    public List<LichTag> Children { get; } = [];

    public string Text { get; set; } = string.Empty;

    public LichTagState State { get; set; } = LichTagState.Open;
}
