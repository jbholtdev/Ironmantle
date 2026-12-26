using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ironmantle.Services;

namespace Ironmantle.Models;

/// <summary>A panel that shows a web page, such as one a script serves on this computer. All characters share the list.</summary>
public sealed class WebPanel
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>What the layout knows it by, so it can be renamed.</summary>
    public string Id { get; set; } = "web:" + Guid.NewGuid().ToString("N")[..8];

    public string Title { get; set; } = string.Empty;

    public string Address { get; set; } = string.Empty;

    /// <summary>Has everything a panel needs, and an address that is allowed.</summary>
    [JsonIgnore]
    public bool IsWhole => Id is { Length: > 4 } && Id.StartsWith("web:", StringComparison.Ordinal) && Title is { Length: > 0 } && Parse(Address) is not null;

    private static string FilePath => Path.Combine(AppPaths.Root, "web-panels.json");

    public static List<WebPanel> Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<List<WebPanel>>(File.ReadAllText(FilePath)) is { } read)
            {
                return read.Where(panel => panel is { IsWhole: true })
                    .DistinctBy(panel => panel.Id)
                    .ToList();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // The rest of the window works without them.
        }

        return [];
    }

    public static void Save(IEnumerable<WebPanel> panels) => AppPaths.WriteWhole(FilePath, JsonSerializer.Serialize(panels, Options));

    /// <summary>
    /// The address as typed, made whole: "8080" and "localhost:8080" are pages on this computer, "example.com" is a site,
    /// and a path is a page saved on disk. Null if it is none of these.
    /// </summary>
    public static Uri? Parse(string? text)
    {
        text = text?.Trim().Trim('"') ?? string.Empty;
        if (text.Length == 0)
        {
            return null;
        }

        if (text.All(char.IsAsciiDigit))
        {
            return ushort.TryParse(text, out var port) && port > 0 ? new Uri($"http://127.0.0.1:{port}/") : null;
        }

        if (Path.IsPathFullyQualified(text) || text.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            return Uri.TryCreate(text, UriKind.Absolute, out var file) && file is { IsFile: true, IsUnc: false } ? file : null;
        }

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            // Scripts serve plain http; the rest of the web does not.
            text = (Uri.TryCreate("http://" + text, UriKind.Absolute, out var bare) && IsNearby(bare) ? "http://" : "https://") + text;
        }

        return Uri.TryCreate(text, UriKind.Absolute, out var address) && IsWeb(address) && address.Host.Length > 0 ? address : null;
    }

    public static bool IsWeb(Uri address) => address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps;

    private static bool IsNearby(Uri address) => address.IsLoopback || IPAddress.TryParse(address.Host, out _) || !address.Host.Contains('.');
}
