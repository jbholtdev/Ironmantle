using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Ironmantle.Services;

/// <summary>Reads the aliases made with Lich's ;alias. Changes nothing there.</summary>
public static partial class LichAliases
{
    /// <summary>Where Lich keeps them. Null if there is no Lich here, or it never had an alias.</summary>
    public static string? Find() => AppPaths.FindLichRoot() is { } root && Path.Combine(root, "data", "alias.db3") is var path && File.Exists(path) ? path : null;

    /// <summary>Every list by character, in lower case as Lich names them. The shared list is under an empty name.</summary>
    public static Dictionary<string, List<Alias>> Read(string path)
    {
        var lists = new Dictionary<string, List<Alias>>();
        using var file = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        file.Open();
        var tables = new List<string>();
        using (var names = file.CreateCommand())
        {
            names.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
            using var row = names.ExecuteReader();
            while (row.Read())
            {
                tables.Add(row.GetString(0));
            }
        }

        // The live game's list comes first, in case a character of the same name is on the test server.
        foreach (var table in tables.OrderByDescending(table => table.StartsWith("gsiv_", StringComparison.Ordinal)))
        {
            var match = CharacterTable().Match(table);
            if (table != "global" && !match.Success)
            {
                continue;
            }

            var name = match.Success ? match.Groups[1].Value : string.Empty;
            var list = lists.TryGetValue(name, out var known) ? known : lists[name] = [];
            using var all = file.CreateCommand();
            all.CommandText = $"SELECT trigger, target FROM \"{table}\"";
            using var item = all.ExecuteReader();
            while (item.Read())
            {
                if (!item.IsDBNull(0) && !item.IsDBNull(1))
                {
                    list.Add(new Alias(item.GetString(0), item.GetString(1)));
                }
            }
        }

        return lists;
    }

    // Lich drops everything but letters from the game's and the character's name.
    [GeneratedRegex("^gs[a-z]*_([a-z_]+)$")]
    private static partial Regex CharacterTable();
}
