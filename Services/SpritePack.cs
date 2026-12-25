using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia.Media.Imaging;

namespace Ironmantle.Services;

/// <summary>The pictures of one character found in a pack, checked and ready to save.</summary>
public sealed class PackedLook
{
    /// <summary>The character's name if the pack says it, otherwise empty.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>File name, such as attack_2.png, and what is in it.</summary>
    public Dictionary<string, byte[]> Pictures { get; } = [];

    /// <summary>What was left out, and what may look off.</summary>
    public List<string> Notes { get; } = [];
}

/// <summary>
/// Reads a zip of character sprites made to Library/custom/HOW-TO.md. Only the picture names count, not the
/// folders above them, and nothing is written until the pack is saved for a character.
/// </summary>
public static partial class SpritePack
{
    private const int Side = 768;
    private const int MostPictures = 300;
    private const int MostBytes = 12_000_000;

    /// <summary>The lowest part of the figure, by the rules.</summary>
    private const double Ground = 701;

    /// <summary>What is in the zip. Throws InvalidDataException with a reason to show if it is not a sprite pack.</summary>
    public static List<PackedLook> Read(string path)
    {
        ZipArchive zip;
        try
        {
            zip = ZipFile.OpenRead(path);
        }
        catch (InvalidDataException)
        {
            throw new InvalidDataException("That file is not a zip, or it is damaged.");
        }

        using (zip)
        {
            // Macs add a "._" twin for every file.
            var pictures = zip.Entries
                .Select(entry => (Entry: entry, Parts: entry.FullName.Split('/', '\\')))
                .Where(item => item.Parts[^1].EndsWith(".png", StringComparison.OrdinalIgnoreCase) && !item.Parts[^1].StartsWith('.') && !item.Parts.Contains("__MACOSX"))
                .ToList();
            if (pictures.Count == 0)
            {
                throw new InvalidDataException("There are no PNG pictures in that zip.");
            }

            if (pictures.Count > MostPictures)
            {
                throw new InvalidDataException($"That zip holds {pictures.Count} pictures, too many for a sprite pack.");
            }

            var folders = pictures.GroupBy(item => string.Join('/', item.Parts[..^1]), StringComparer.OrdinalIgnoreCase).ToList();
            var withIdle = folders.Where(folder => folder.Any(item => item.Parts[^1].Equals("idle.png", StringComparison.OrdinalIgnoreCase))).ToList();
            if (withIdle.Count == 0)
            {
                throw new InvalidDataException("There is no idle.png in that zip. Every character needs one.");
            }

            return withIdle.Select(folder =>
            {
                var home = folder.First().Parts is { Length: > 1 } parts ? parts[^2] : Path.GetFileNameWithoutExtension(path);
                return Check(CleanName(home) ?? string.Empty, folder.Select(item => (item.Parts[^1].ToLowerInvariant(), item.Entry)));
            }).ToList();
        }
    }

    /// <summary>The name as the game writes it, or null if no character can be called that.</summary>
    public static string? CleanName(string name)
    {
        name = name.Trim();
        return name.Length is > 1 and <= 30 && name.All(char.IsAsciiLetter) && !name.Equals("Example", StringComparison.OrdinalIgnoreCase)
            ? char.ToUpperInvariant(name[0]) + name[1..].ToLowerInvariant()
            : null;
    }

    public static bool Exists(string name) => Directory.Exists(ArtLibrary.LookFolder($"{ArtLibrary.OwnLooks}/{name}"));

    /// <summary>Saves the pictures for a character. Any that were there are kept in sprite-backups; the result is where, or null.</summary>
    public static string? Save(PackedLook look, string name)
    {
        if (ArtLibrary.Root is null || CleanName(name) != name)
        {
            throw new IOException("There is no Library folder to save to.");
        }

        var target = ArtLibrary.LookFolder($"{ArtLibrary.OwnLooks}/{name}");
        var fresh = $"{target}.{Environment.ProcessId}.new";
        var old = $"{target}.{Environment.ProcessId}.old";
        string? backup = null;
        try
        {
            Directory.CreateDirectory(fresh);
            foreach (var (file, bytes) in look.Pictures)
            {
                File.WriteAllBytes(Path.Combine(fresh, file), bytes);
            }

            if (Directory.Exists(target))
            {
                backup = Path.Combine(AppPaths.Root, "sprite-backups", $"{name}-{DateTime.Now:yyyyMMdd-HHmmss-fff}");
                Directory.CreateDirectory(backup);
                foreach (var file in Directory.EnumerateFiles(target))
                {
                    File.Copy(file, Path.Combine(backup, Path.GetFileName(file)));
                }

                Directory.Move(target, old);
            }

            try
            {
                Directory.Move(fresh, target);
            }
            catch (Exception) when (Directory.Exists(old))
            {
                Directory.Move(old, target);
                throw;
            }
        }
        finally
        {
            Remove(fresh);
            if (Directory.Exists(target))
            {
                Remove(old);
            }
        }

        return backup;
    }

    private static void Remove(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another program has a picture open. The new ones are in place all the same.
        }
    }

    private static PackedLook Check(string name, IEnumerable<(string File, ZipArchiveEntry Entry)> files)
    {
        var look = new PackedLook { Name = name };
        SpriteFrame? idle = null;
        foreach (var (file, entry) in files.OrderBy(item => item.File != "idle.png").ThenBy(item => item.File, StringComparer.Ordinal))
        {
            var pose = NameRegex().Match(file) is { Success: true } match ? match.Groups[1].Value : null;
            if (pose is null || !ArtLibrary.PoseNames.Contains(pose))
            {
                look.Notes.Add($"{file} is left out: that is not the name of a pose.");
                continue;
            }

            var (bytes, frame, problem) = Open(entry);
            if (problem is not null)
            {
                if (file == "idle.png")
                {
                    throw new InvalidDataException($"{(name.Length > 0 ? name + ": " : string.Empty)}idle.png {problem}.");
                }

                look.Notes.Add($"{file} is left out: it {problem}.");
                continue;
            }

            if (!look.Pictures.TryAdd(file, bytes))
            {
                continue;
            }

            idle ??= frame!;
            if (Doubt(pose, frame!, idle) is { } doubt)
            {
                look.Notes.Add($"{file} {doubt}.");
            }
        }

        if (ArtLibrary.PoseNames.Where(pose => !look.Pictures.Keys.Any(file => NameRegex().Match(file).Groups[1].Value == pose)).ToList() is { Count: > 0 } missing)
        {
            look.Notes.Add($"No picture for {string.Join(", ", missing)}. Another pose is shown instead.");
        }

        return look;
    }

    private static (byte[] Bytes, SpriteFrame? Frame, string? Problem) Open(ZipArchiveEntry entry)
    {
        try
        {
            // The size a zip claims can be wrong, so stop by what really comes out of it.
            using var from = entry.Open();
            var buffer = new byte[MostBytes + 1];
            var length = from.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            if (length > MostBytes)
            {
                return ([], null, "is too big");
            }

            var bytes = buffer[..length];
            if (length < 33 || !bytes.AsSpan(0, 8).SequenceEqual<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            {
                return ([], null, "is not a PNG picture");
            }

            if (!IsWhole(bytes))
            {
                return ([], null, "is damaged or cut short");
            }

            var width = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16));
            var height = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20));
            if (width != Side || height != Side)
            {
                return ([], null, $"is {width} by {height}, and must be {Side} by {Side}");
            }

            using var image = new Bitmap(new MemoryStream(bytes));
            var frame = ArtLibrary.Measure(image, new Avalonia.PixelRect(image.PixelSize));
            return frame.Solid switch
            {
                0 => ([], null, "is empty"),
                > 0.9 => ([], null, "has no transparent background"),
                _ => (bytes, frame, null)
            };
        }
        catch (Exception)
        {
            return ([], null, "cannot be read");
        }
    }

    /// <summary>A PNG is a row of parts, each with its length in front, and the last is IEND. Half a picture would still open.</summary>
    private static bool IsWhole(byte[] png)
    {
        for (long at = 8; at + 12 <= png.Length;)
        {
            if (png.AsSpan((int)at + 4, 4).SequenceEqual("IEND"u8))
            {
                return true;
            }

            at += 12 + System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan((int)at));
        }

        return false;
    }
    private static string? Doubt(string pose, SpriteFrame frame, SpriteFrame idle)
    {
        var box = frame.Box;
        return box.X <= 0 || box.Y <= 0 || box.Right >= 1 || box.Bottom >= 1 ? "touches the edge, so part of it may be cut off"
            : Math.Abs((box.Bottom * Side) - Ground) > 4 ? "does not stand at the usual height, so it may float or sink"
            : pose is "prone" or "dead" && box.Height > box.Width ? "should be lying down"
            : frame.Solid / idle.Solid is < 0.35 or > 2.2 ? "is a very different size from idle"
            : null;
    }

    [GeneratedRegex(@"^([a-z]+)(?:_?\d+)?\.png$")]
    private static partial Regex NameRegex();
}
