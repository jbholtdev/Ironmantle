namespace Ironmantle.Models;

public enum LichSessionAvailability
{
    Unknown,
    Listening,
    Occupied,
    Stale
}

public sealed class LichSessionDescriptor
{
    public string Name { get; init; } = string.Empty;

    public string Host { get; init; } = "127.0.0.1";

    public int Port { get; init; }

    public LichSessionAvailability Availability { get; init; }
}
