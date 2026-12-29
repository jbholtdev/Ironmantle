using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Ironmantle.Scripting;

/// <summary>
/// Keeps things between runs. Anything you can make goes in, as JSON: Store.Mine.Save("route", new Route(...)).
/// It is one database for all your characters, and safe when several use it at once.
/// </summary>
public static class Store
{
    /// <summary>For this script and this character only.</summary>
    public static Shelf Mine => new($"{ScriptRun.Here.Name.ToLowerInvariant()}/{ScriptRun.Here.State.Character.ToLowerInvariant()}");

    /// <summary>For this script, shared by all your characters.</summary>
    public static Shelf Script => new($"{ScriptRun.Here.Name.ToLowerInvariant()}/");

    /// <summary>For all your scripts and characters.</summary>
    public static Shelf Everyone => new("/");

    /// <summary>The folder with the database and your JSON files.</summary>
    public static string Folder { get; internal set; } = Environment.GetEnvironmentVariable("IRONMANTLE_SCRIPT_DATA") ?? Path.Combine(AppContext.BaseDirectory, "script-data");
}

/// <summary>One part of the store.</summary>
public sealed class Shelf
{
    private readonly string _scope;

    internal Shelf(string scope) => _scope = scope;

    /// <summary>Keeps something under a name, in place of what was there.</summary>
    public void Save<T>(string name, T value)
    {
        using var database = Open();
        Write(database, name, value);
    }

    /// <summary>What is kept under a name, or what you give as the default.</summary>
    public T? Load<T>(string name, T? otherwise = default)
    {
        using var database = Open();
        return Read(database, name) is { } json ? From<T>(json) : otherwise;
    }

    /// <summary>
    /// Changes what is kept in one go, so that two characters cannot undo each other's change:
    /// Store.Script.Update("kills", 0, kills => kills + 1).
    /// </summary>
    public T Update<T>(string name, T first, Func<T, T> change)
    {
        using var database = Open();
        using var together = database.BeginTransaction(deferred: false);
        var value = change(Read(database, name) is { } json ? From<T>(json)! : first);
        Write(database, name, value);
        together.Commit();
        return value;
    }

    /// <summary>Something is kept under this name.</summary>
    public bool Has(string name)
    {
        using var database = Open();
        return Read(database, name) is not null;
    }

    /// <summary>Forgets what is kept under a name.</summary>
    public void Delete(string name) => Do("DELETE FROM kept WHERE scope = $scope AND name = $name", name);

    /// <summary>The names something is kept under.</summary>
    public IReadOnlyList<string> Names => Rows("SELECT name FROM kept WHERE scope = $scope ORDER BY name", string.Empty);

    /// <summary>Adds something to the end of a list. For what keeps growing, such as kills or loot.</summary>
    public void Add<T>(string list, T item) =>
        Do("INSERT INTO listed (scope, name, json) VALUES ($scope, $name, $json)", list, To(item));

    /// <summary>Everything in a list, oldest first.</summary>
    public IReadOnlyList<T> All<T>(string list) =>
        Rows("SELECT json FROM listed WHERE scope = $scope AND name = $name ORDER BY id", list).Select(json => From<T>(json)!).ToList();

    /// <summary>The newest items of a list, oldest of them first.</summary>
    public IReadOnlyList<T> Last<T>(string list, int count) =>
        Rows($"SELECT json FROM (SELECT id, json FROM listed WHERE scope = $scope AND name = $name ORDER BY id DESC LIMIT {Math.Max(0, count)}) ORDER BY id", list).Select(json => From<T>(json)!).ToList();

    /// <summary>Empties a list.</summary>
    public void Clear(string list) => Do("DELETE FROM listed WHERE scope = $scope AND name = $name", list);

    private static string To<T>(T value) => JsonSerializer.Serialize(value, ScriptRun.Here.Json);

    private static T? From<T>(string json) => JsonSerializer.Deserialize<T>(json, ScriptRun.Here.Json);

    private static SqliteConnection Open()
    {
        _ = ScriptRun.Here.Token;
        Directory.CreateDirectory(Store.Folder);
        var database = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(Store.Folder, "store.db"), DefaultTimeout = 10 }.ToString());
        database.Open();
        using var make = database.CreateCommand();
        make.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            CREATE TABLE IF NOT EXISTS kept (scope TEXT NOT NULL, name TEXT NOT NULL, json TEXT NOT NULL, PRIMARY KEY (scope, name)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS listed (id INTEGER PRIMARY KEY, scope TEXT NOT NULL, name TEXT NOT NULL, json TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS listed_by_name ON listed (scope, name, id);
            """;
        make.ExecuteNonQuery();
        return database;
    }

    private SqliteCommand Command(SqliteConnection database, string sql, string name, string? json = null)
    {
        var command = database.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$scope", _scope);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$json", (object?)json ?? DBNull.Value);
        return command;
    }

    private string? Read(SqliteConnection database, string name)
    {
        using var command = Command(database, "SELECT json FROM kept WHERE scope = $scope AND name = $name", name);
        return command.ExecuteScalar() as string;
    }

    private void Write<T>(SqliteConnection database, string name, T value)
    {
        using var command = Command(database, "INSERT INTO kept (scope, name, json) VALUES ($scope, $name, $json) ON CONFLICT (scope, name) DO UPDATE SET json = excluded.json", name, To(value));
        command.ExecuteNonQuery();
    }

    private void Do(string sql, string name, string? json = null)
    {
        using var database = Open();
        using var command = Command(database, sql, name, json);
        command.ExecuteNonQuery();
    }

    private List<string> Rows(string sql, string name)
    {
        using var database = Open();
        using var command = Command(database, sql, name);
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }
}

/// <summary>Whole objects as JSON files that you can open and change yourself.</summary>
public static class JsonFile
{
    /// <summary>Writes an object to a file: JsonFile.Save("routes", routes). Plain names go in Store.Folder, or give a full path.</summary>
    public static void Save<T>(string name, T value)
    {
        var path = PathFor(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Written beside the file and swapped in, so stopping halfway cannot leave half a file.
        var temp = $"{path}.{Environment.ProcessId}-{ScriptRun.Here.Id}.tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, new JsonSerializerOptions(ScriptRun.Here.Json) { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Reads an object back, or gives you the default if there is no such file.</summary>
    public static T? Load<T>(string name, T? otherwise = default) =>
        File.Exists(PathFor(name)) ? JsonSerializer.Deserialize<T>(File.ReadAllText(PathFor(name)), ScriptRun.Here.Json) : otherwise;

    /// <summary>Where the file is.</summary>
    public static string PathFor(string name) => Path.GetFullPath(Path.Combine(Store.Folder, Path.HasExtension(name) ? name : name + ".json"));
}
