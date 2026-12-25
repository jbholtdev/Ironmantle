using System.Collections.Generic;

namespace Ironmantle.Models;

/// <summary>Quick play characters with the same group name, started together.</summary>
public sealed record LaunchGroup(string Name, IReadOnlyList<QuickLogin> Members)
{
    public string Label => $"Launch {Name} ({Members.Count})";
}
