using System.Security.Cryptography;
using System.Text;

namespace Ironmantle.Scripting;

/// <summary>
/// Compiled scripts, kept so that starting one again needs no compiler, which is slow to load and takes the most
/// memory. A kept one is only used for the very same source, the same toolkit and the same .NET.
/// </summary>
internal static class Compiled
{
    private const int HashSize = SHA256.HashSizeInBytes;

    private static string PathFor(string name) => Path.Combine(Store.Folder, "compiled", name.ToLowerInvariant() + ".bin");

    /// <summary>The script ready to run, or what is wrong with it.</summary>
    public static (byte[]? Code, byte[] Symbols, List<CodeProblem> Problems) Get(string name, string source)
    {
        var mark = MarkOf(source);
        if (Read(name, mark) is { } kept)
        {
            return (kept.Code, kept.Symbols, []);
        }

        var made = ScriptCompiler.Compile(name, source);
        if (made.Code is not null)
        {
            Keep(name, mark, made.Code, made.Symbols);
        }

        return made;
    }

    private static byte[] MarkOf(string source) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"{typeof(Compiled).Module.ModuleVersionId} {Environment.Version}\n{source}"));

    // The file: the mark, a hash of the rest, how long the code is, the code, the symbols.
    private static (byte[] Code, byte[] Symbols)? Read(string name, byte[] mark)
    {
        try
        {
            var file = File.ReadAllBytes(PathFor(name)).AsSpan();
            if (file.Length < (2 * HashSize) + 4 || !file[..HashSize].SequenceEqual(mark))
            {
                return null;
            }

            var rest = file[(2 * HashSize)..];
            if (!SHA256.HashData(rest).AsSpan().SequenceEqual(file[HashSize..(2 * HashSize)]))
            {
                return null;
            }

            var length = BitConverter.ToInt32(rest);
            return (rest.Slice(4, length).ToArray(), rest[(4 + length)..].ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void Keep(string name, byte[] mark, byte[] code, byte[] symbols)
    {
        var path = PathFor(name);
        var temp = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            byte[] rest = [.. BitConverter.GetBytes(code.Length), .. code, .. symbols];
            File.WriteAllBytes(temp, [.. mark, .. SHA256.HashData(rest), .. rest]);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another character's host may be reading it. It is compiled again next time, that is all.
            try
            {
                File.Delete(temp);
            }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
