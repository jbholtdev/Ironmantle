using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Ironmantle.Scripting;

/// <summary>Asks Lich, for what only Lich knows. Needs a character signed in through Lich.</summary>
public static class Lich
{
    /// <summary>
    /// Runs a piece of Ruby in Lich and gives you what it comes to: await Lich.Eval&lt;int&gt;("Skills.perception").
    /// Throws if Lich reports an error or does not answer.
    /// </summary>
    public static async Task<T?> Eval<T>(string ruby, double seconds = 5) => (await Eval(ruby, seconds)).Deserialize<T>(ScriptRun.Here.Json);

    /// <summary>The same, as JSON to look through yourself.</summary>
    public static Task<JsonElement> Eval(string ruby, double seconds = 5) => ScriptRun.Here.AskLichAsync(ruby, seconds);

    /// <summary>The game objects a piece of Ruby comes to: await Lich.Objects("GameObj.inv").</summary>
    public static async Task<IReadOnlyList<GameObj>> Objects(string ruby)
    {
        var found = await Eval(ruby);
        return (found.ValueKind == JsonValueKind.Array ? found.EnumerateArray().ToList() : [found])
            .Where(thing => thing.ValueKind == JsonValueKind.Object && thing.TryGetProperty("id", out _))
            .Select(thing => new GameObj(Word(thing, "id"), Word(thing, "noun"), Word(thing, "name"), Word(thing, "status")))
            .ToList();
    }

    /// <summary>What you are wearing.</summary>
    public static Task<IReadOnlyList<GameObj>> Inventory() => Objects("GameObj.inv");

    /// <summary>Lich's number for this room, the one go2 uses. Null if the room is not on Lich's map.</summary>
    public static Task<int?> RoomId() => Eval<int?>("Room.current&.id");

    /// <summary>Starts a Lich script: await Lich.Start("go2 bank").</summary>
    public static Task Start(string script) => Game.Send(";" + script.TrimStart(';'));

    /// <summary>A Lich script with this name is running.</summary>
    public static Task<bool> IsRunning(string script) => Eval<bool>($"Script.running?({JsonSerializer.Serialize(script).Replace("#", "\\#")})");

    private static string Word(JsonElement thing, string name) => thing.TryGetProperty(name, out var value) ? value.ToString() : string.Empty;

    /// <summary>
    /// One line for Lich. The Ruby goes in base64, so that quotes and line breaks in it do no harm, and a mistake in it
    /// is an answer too. The window takes the reply out of the story.
    /// </summary>
    internal static string Command(int number, string ruby) =>
        ";eq require 'json'; c=proc{|v| case v; when Array then v.map{|x| c.call(x)}; when Hash then v.to_h{|k,x| [k.to_s,c.call(x)]}; " +
        "when nil,true,false,Numeric,String then v; when GameObj then {'id'=>v.id.to_s,'noun'=>v.noun.to_s,'name'=>v.name.to_s,'status'=>v.status.to_s}; else v.to_s; end}; " +
        $"a=begin; {{'ok'=>c.call(eval('{Convert.ToBase64String(Encoding.UTF8.GetBytes(ruby))}'.unpack1('m0').force_encoding('UTF-8')))}}.to_json; rescue Exception => e; {{'error'=>e.message.to_s}}.to_json; end; " +
        $"respond \"{Reply}{number} #{{[a].pack('m0')}}\"";

    internal const string Reply = "--- Lich: ironmantle-answer ";

    /// <summary>The number and the JSON in Lich's reply, or null for any other line.</summary>
    internal static (int Number, string Json)? ReadReply(string line)
    {
        if (!line.StartsWith(Reply, StringComparison.Ordinal) || line[Reply.Length..].Trim().Split(' ') is not [var number, var text] ||
            !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var asked))
        {
            return null;
        }

        try
        {
            return (asked, Encoding.UTF8.GetString(Convert.FromBase64String(text)));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>What kind of thing something is, such as "gem" or "box", from Lich's gameobj-data.xml and your own additions to it.</summary>
internal static class ItemTypes
{
    private sealed record Kind(string Name, List<(Regex? Name, Regex? Noun, Regex? Exclude)> Tests);

    private static readonly Lazy<List<Kind>> Types = new(() => Load("type"));
    private static readonly Lazy<List<Kind>> Sellable = new(() => Load("sellable"));
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, string, bool), IReadOnlyList<string>> Known = new();

    /// <summary>Lich's data folder. Empty without Lich.</summary>
    public static string Folder { get; set; } = Environment.GetEnvironmentVariable("IRONMANTLE_LICH_DATA") ?? string.Empty;

    public static IReadOnlyList<string> Of(string name, string noun, bool sellable = false) =>
        Known.GetOrAdd((name, noun, sellable), _ => (sellable ? Sellable : Types).Value.Where(kind => kind.Tests.Any(test =>
            (test.Name?.IsMatch(name) == true || test.Noun?.IsMatch(noun) == true) && test.Exclude?.IsMatch(name) != true)).Select(kind => kind.Name).Distinct().ToList());

    private static List<Kind> Load(string section)
    {
        var kinds = new List<Kind>();
        if (Folder.Length == 0)
        {
            return kinds;
        }

        foreach (var file in new[] { Path.Combine(Folder, "gameobj-data.xml"), Path.Combine(Folder, "gameobj-custom", "gameobj-data.xml") }.Where(File.Exists))
        {
            try
            {
                foreach (var type in XDocument.Load(file).Root?.Elements(section) ?? [])
                {
                    Regex? Pattern(string part) => type.Element(part)?.Value.Trim() is { Length: > 0 } text ? Read(text) : null;
                    var test = (Pattern("name"), Pattern("noun"), Pattern("exclude"));
                    var name = (string?)type.Attribute("name") ?? string.Empty;
                    if (kinds.Find(kind => kind.Name == name) is { } known)
                    {
                        known.Tests.Add(test);
                    }
                    else
                    {
                        kinds.Add(new Kind(name, [test]));
                    }
                }
            }
            catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
            {
                // Without the file things have no types.
            }
        }

        return kinds;
    }

    // Written for Ruby, which .NET nearly always reads the same way.
    private static Regex? Read(string pattern)
    {
        try
        {
            return new Regex(pattern, RegexOptions.CultureInvariant);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
