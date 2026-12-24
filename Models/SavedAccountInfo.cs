namespace Ironmantle.Models;

public sealed class SavedAccountInfo
{
    public string AccountName { get; init; } = string.Empty;

    public override string ToString()
    {
        return AccountName;
    }
}
