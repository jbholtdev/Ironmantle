// Search invdb across characters, bags and lockers. Try #invdb katana
/* form inventory "InvDB" popup width=875
  row
    field query "Find" width=5 hint="Item, type, owner or container • press Enter"
    button clear "Clear"
    button reload "Reload" hint="Read inv.db3 again without running any game commands."
  row
    choice world "Game" choices="All" value="All" width=2
    choice owner "Owner" choices="Everyone" value="Everyone" width=3
    choice where "Where" choices="Everywhere" value="Everywhere" width=3
  row
    choice kind "Type" choices="All types" value="All types" width=3
    choice flag "Flags" choices="Any | Marked | Registered | Hidden | Stacked" value="Any" width=2
    choice order "Sort" choices="Item | Owner | Quantity | Latest change" value="Item" width=3
  label summary "Reading inventory…" color=gold
  tabs pages
    tab "Items"
      row
        label "Item" width=9 color=gray
        label "Qty" width=1 color=gray
        label "Owner" width=3 color=gray
        label "Location" width=4 color=gray
        label "Container" width=3 color=gray
        label "Changed" width=3 color=gray
        label "" width=2
      row item0 hidden
        label name0 "" width=9
        label qty0 "" width=1
        label person0 "" width=3
        label site0 "" width=4
        label bag0 "" width=3
        label date0 "" width=3
        button itempick0 "Details" width=2
      row item1 hidden
        label name1 "" width=9
        label qty1 "" width=1
        label person1 "" width=3
        label site1 "" width=4
        label bag1 "" width=3
        label date1 "" width=3
        button itempick1 "Details" width=2
      row item2 hidden
        label name2 "" width=9
        label qty2 "" width=1
        label person2 "" width=3
        label site2 "" width=4
        label bag2 "" width=3
        label date2 "" width=3
        button itempick2 "Details" width=2
      row item3 hidden
        label name3 "" width=9
        label qty3 "" width=1
        label person3 "" width=3
        label site3 "" width=4
        label bag3 "" width=3
        label date3 "" width=3
        button itempick3 "Details" width=2
      row item4 hidden
        label name4 "" width=9
        label qty4 "" width=1
        label person4 "" width=3
        label site4 "" width=4
        label bag4 "" width=3
        label date4 "" width=3
        button itempick4 "Details" width=2
      row item5 hidden
        label name5 "" width=9
        label qty5 "" width=1
        label person5 "" width=3
        label site5 "" width=4
        label bag5 "" width=3
        label date5 "" width=3
        button itempick5 "Details" width=2
      row item6 hidden
        label name6 "" width=9
        label qty6 "" width=1
        label person6 "" width=3
        label site6 "" width=4
        label bag6 "" width=3
        label date6 "" width=3
        button itempick6 "Details" width=2
      row item7 hidden
        label name7 "" width=9
        label qty7 "" width=1
        label person7 "" width=3
        label site7 "" width=4
        label bag7 "" width=3
        label date7 "" width=3
        button itempick7 "Details" width=2
      row item8 hidden
        label name8 "" width=9
        label qty8 "" width=1
        label person8 "" width=3
        label site8 "" width=4
        label bag8 "" width=3
        label date8 "" width=3
        button itempick8 "Details" width=2
      row
        button itemprev "Previous"
        label itemposition "Page 1" width=2
        button itemnext "Next"
      label detail "Select an item to see its full path and flags." color=blue
    tab "Locations"
      label guide "Choose Show to browse a location. Dates reflect the latest change to a matching record." color=gray
      row
        label "Location" width=5 color=gray
        label "Game" width=2 color=gray
        label "Owner" width=4 color=gray
        label "Records" width=3 color=gray
        label "Quantity" width=3 color=gray
        label "Last change" width=4 color=gray
        label "" width=2
      row place0 hidden
        label location0 "" width=5
        label game0 "" width=2
        label char0 "" width=4
        label total0 "" width=3
        label amount0 "" width=3
        label change0 "" width=4
        button placepick0 "Show" width=2
      row place1 hidden
        label location1 "" width=5
        label game1 "" width=2
        label char1 "" width=4
        label total1 "" width=3
        label amount1 "" width=3
        label change1 "" width=4
        button placepick1 "Show" width=2
      row place2 hidden
        label location2 "" width=5
        label game2 "" width=2
        label char2 "" width=4
        label total2 "" width=3
        label amount2 "" width=3
        label change2 "" width=4
        button placepick2 "Show" width=2
      row place3 hidden
        label location3 "" width=5
        label game3 "" width=2
        label char3 "" width=4
        label total3 "" width=3
        label amount3 "" width=3
        label change3 "" width=4
        button placepick3 "Show" width=2
      row place4 hidden
        label location4 "" width=5
        label game4 "" width=2
        label char4 "" width=4
        label total4 "" width=3
        label amount4 "" width=3
        label change4 "" width=4
        button placepick4 "Show" width=2
      row place5 hidden
        label location5 "" width=5
        label game5 "" width=2
        label char5 "" width=4
        label total5 "" width=3
        label amount5 "" width=3
        label change5 "" width=4
        button placepick5 "Show" width=2
      row place6 hidden
        label location6 "" width=5
        label game6 "" width=2
        label char6 "" width=4
        label total6 "" width=3
        label amount6 "" width=3
        label change6 "" width=4
        button placepick6 "Show" width=2
      row place7 hidden
        label location7 "" width=5
        label game7 "" width=2
        label char7 "" width=4
        label total7 "" width=3
        label amount7 "" width=3
        label change7 "" width=4
        button placepick7 "Show" width=2
      row place8 hidden
        label location8 "" width=5
        label game8 "" width=2
        label char8 "" width=4
        label total8 "" width=3
        label amount8 "" width=3
        label change8 "" width=4
        button placepick8 "Show" width=2
      row
        button placeprev "Previous"
        label placeposition "Page 1" width=2
        button placenext "Next"
    tab "Update"
      label source "Lich inventory database" color=gold
      label help "Search uses saved records, including offline characters. Reload rereads the database. A scan runs Lich's invdb script for this window's character only, regardless of the filters."
      label character "Current character" color=blue
      row
        button bags "Scan inventory" hint="Runs ;invdb refresh inv. Lich may open and close containers."
        button lockers "Scan lockers" hint="Runs ;invdb refresh locker. Access depends on your subscription and location."
      label status "Use scans while idle. Check Story for any problems reported by Lich." color=amber
*/

using System.IO;
using Microsoft.Data.Sqlite;

var ui = Form.Open("inventory");
var folder = Environment.GetEnvironmentVariable("IRONMANTLE_LICH_DATA");
var dbPath = string.IsNullOrWhiteSpace(folder) ? "" : Path.Combine(folder, "inv.db3");
var entries = new List<Entry>();
var shown = new List<Entry>();
var places = new List<Place>();
const int pageSize = 9;
int placePage = 0;
int page = 0;
string error = "";
ui["query"].Text = string.Join(" ", args);
ui["source"].Text = dbPath.Length == 0 ? "No Lich data folder found." : dbPath;
ui["character"].Text = $"Scan as {Me.Name}. Inventory scans may open and close containers.";

void Options(string id, string all, IEnumerable<string> names)
{
    var old = ui[id].Selected;
    var options = names.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Prepend(all).ToArray();
    ui[id].Choices = options;
    ui[id].Selected = options.Contains(old) ? old : all;
}

void Load()
{
    try
    {
        if (dbPath.Length == 0)
            throw new IOException("Select the Lich folder in Ironmantle, then restart the script host.");
        if (!File.Exists(dbPath))
            throw new IOException("No inv.db3 yet. See Update to scan this character with Lich.");
        entries = Read(dbPath);
        error = "";
        Options("world", "All", entries.Select(e => e.Game));
        Options("owner", "Everyone", entries.Select(e => e.Owner));
        Options("where", "Everywhere", new[] { "All inventory", "All lockers" }.Concat(entries.Select(e => e.Location)));
        Options("kind", "All types", entries.SelectMany(e => e.Types));
    }
    catch (Exception ex)
    {
        error = ex is SqliteException { SqliteErrorCode: 5 or 6 }
            ? "InvDB is busy. Try Reload when the scan finishes."
            : "Could not read InvDB. " + ex.Message;
    }
    Filter();
}

void Filter()
{
    var terms = ui["query"].Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    var world = ui["world"].Selected;
    var owner = ui["owner"].Selected;
    var place = ui["where"].Selected;
    var kind = ui["kind"].Selected;
    var flag = ui["flag"].Selected;
    var found = entries.Where(e =>
        (world == "All" || world == e.Game) &&
        (owner == "Everyone" || owner == e.Owner) &&
        (place switch {
            "Everywhere" => true, "All inventory" => !e.Locker, "All lockers" => e.Locker,
            _ => e.Location == place
        }) &&
        (kind == "All types" || e.Types.Contains(kind, StringComparer.OrdinalIgnoreCase)) &&
        (flag switch {
            "Marked" => e.Marked, "Registered" => e.Registered, "Hidden" => e.Hidden,
            "Stacked" => e.Stack.Length > 0 || e.Amount > 1, _ => true
        }) &&
        terms.All(t => e.Search.Contains(t, StringComparison.OrdinalIgnoreCase)));
    var sorted = ui["order"].Selected switch {
        "Quantity" => found.OrderByDescending(e => e.Amount),
        "Owner" => found.OrderBy(e => e.Owner),
        "Latest change" => found.OrderByDescending(e => e.Changed),
        _ => found.OrderBy(e => e.Name)
    };
    shown = sorted.ThenBy(e => e.Name).ThenBy(e => e.Owner).ThenBy(e => e.Location).ThenBy(e => e.Path).ToList();
    var people = shown.Select(e => (e.Game, e.Owner)).Distinct().Count();
    ui["summary"].Color = error.Length > 0 ? "amber" : "gold";
    ui["summary"].Text = error.Length > 0 ? error + (entries.Count > 0 ? " Showing previous results." : "")
        : shown.Count == 0 ? "No matches. Try Clear, or scan from Update."
        : $"{shown.Sum(e => e.Amount):N0} items   •   {shown.Count:N0} records   •   {people} character{(people == 1 ? "" : "s")}";
    places = shown.GroupBy(e => (e.Game, e.Owner, e.Location))
        .OrderBy(g => g.Key.Owner).ThenBy(g => g.Key.Location)
        .Select(g => new Place(g.Key.Game, g.Key.Owner, g.Key.Location, g.Count(), g.Sum(e => e.Amount), g.Max(e => e.Changed))).ToList();
    page = placePage = 0;
    RenderPlaces();
    Render();
}

string Date(long unix) => unix > 0 && unix <= 253402300799
    ? DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime().ToString("yyyy-MM-dd") : "—";

// Use labeled rows so older clients can display these columns too.
int Pager(string id, int current, int rows)
{
    var count = Math.Max(1, (rows + pageSize - 1) / pageSize);
    current = Math.Clamp(current, 0, count - 1);
    ui[id + "position"].Text = $"Page {current + 1} of {count}";
    ui[id + "prev"].Enabled = current > 0;
    ui[id + "next"].Enabled = current + 1 < count;
    for (int i = 0; i < pageSize; i++)
        ui[id + i].Visible = current * pageSize + i < rows;
    return current;
}

void Render()
{
    page = Pager("item", page, shown.Count);
    int i = 0;
    foreach (var e in shown.Skip(page * pageSize).Take(pageSize))
    {
        ui["name" + i].Text = e.Name;
        ui["name" + i].Color = e.Marked ? "gold" : "white";
        ui["qty" + i].Text = e.Amount.ToString();
        ui["person" + i].Text = e.Owner;
        ui["person" + i].Color = "blue";
        ui["site" + i].Text = e.Location;
        ui["site" + i].Color = e.Locker ? "purple" : "green";
        ui["bag" + i].Text = e.Path.Length == 0 ? "—" : e.Path;
        ui["date" + i].Text = Date(e.Changed);
        ui["date" + i].Color = "gray";
        i++;
    }
    ui["detail"].Text = "Details shows the full path, item types and flags. Gold names are marked.";
}

void RenderPlaces()
{
    placePage = Pager("place", placePage, places.Count);
    int i = 0;
    foreach (var p in places.Skip(placePage * pageSize).Take(pageSize))
    {
        ui["location" + i].Text = p.Location;
        ui["game" + i].Text = p.Game;
        ui["char" + i].Text = p.Owner;
        ui["char" + i].Color = "blue";
        ui["total" + i].Text = p.Count.ToString("N0");
        ui["amount" + i].Text = p.Quantity.ToString("N0");
        ui["change" + i].Text = Date(p.Changed);
        i++;
    }
}

foreach (var id in new[] { "query", "world", "owner", "where", "kind", "flag", "order" })
    ui[id].Changed += Filter;
ui["reload"].Clicked += Load;
ui["clear"].Clicked += () =>
{
    ui["query"].Clear();
    foreach (var id in new[] { "world", "owner", "where", "kind", "flag", "order" })
        ui[id].Selected = ui[id].Choices[0];
    Filter();
};
ui["itemnext"].Clicked += () => { page++; Render(); };
ui["itemprev"].Clicked += () => { page--; Render(); };
ui["placenext"].Clicked += () => { placePage++; RenderPlaces(); };
ui["placeprev"].Clicked += () => { placePage--; RenderPlaces(); };
for (int i = 0; i < pageSize; i++)
{
    int row = i;
    ui["itempick" + row].Clicked += () => Details(row);
    ui["placepick" + row].Clicked += () => ShowLocation(row);
}

void Details(int row)
{
    if (shown.ElementAtOrDefault(page * pageSize + row) is not { } e) return;
    var flags = new[] { e.Marked ? "marked" : "", e.Registered ? "registered" : "", e.Hidden ? "hidden" : "", e.Stack, e.Status };
    var path = string.Join("  ›  ", new[] { e.Game, e.Owner, e.Location, e.Path }.Where(s => s.Length > 0));
    ui["detail"].Text = $"{e.Amount} × {e.Name}   •   {path}\n" +
        string.Join("  ·  ", e.Types.Concat(flags).Where(s => s.Length > 0)) + $"   •   Changed {Date(e.Changed)}";
}

void ShowLocation(int row)
{
    if (places.ElementAtOrDefault(placePage * pageSize + row) is not { } p) return;
    ui["where"].Selected = p.Location;
    ui["world"].Selected = p.Game;
    ui["owner"].Selected = p.Owner;
    ui["pages"].Selected = "Items";
    Filter();
}

bool scanning = false;
async Task Scan(string scope)
{
    if (scanning || dbPath.Length == 0) return;
    scanning = true;
    ui["bags"].Enabled = ui["lockers"].Enabled = false;
    try
    {
        if (await Lich.IsRunning("invdb"))
        {
            ui["status"].Text = "InvDB is running already. Click Reload after it finishes.";
            return;
        }
        await Lich.Start("invdb refresh " + scope);
        ui["status"].Text = $"Requested a scan for {Me.Name}. Check Story for progress.";
        for (int i = 0; i < 60 && ui.IsOpen; i++)
        {
            await Pause(2);
            if (!ui.IsOpen || await Lich.IsRunning("invdb")) continue;
            Load();
            ui["status"].Text = "InvDB is no longer running. Check Story for scan results.";
            return;
        }
        ui["status"].Text = "Still scanning. Use Reload after InvDB finishes.";
    }
    catch (Exception ex)
    {
        ui["status"].Text = "Could not verify the scan. " + ex.Message;
    }
    finally
    {
        scanning = false;
        if (ui.IsOpen) ui["bags"].Enabled = ui["lockers"].Enabled = true;
    }
}
ui["bags"].Enabled = ui["lockers"].Enabled = dbPath.Length > 0;
ui["bags"].Clicked += async () => await Scan("inv");
ui["lockers"].Clicked += async () => await Scan("locker");
Load();

static List<Entry> Read(string path)
{
    // Lich sometimes stores the type and path as UTF-8 blobs. Read both forms as text.
    var rows = new List<Entry>();
    using var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
        DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 2
    }.ToString());
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = """
        SELECT c.game, c.name, l.type, l.name, cast(i.path as text), i.name, i.noun,
               cast(i.type as text), i.amount, i.marked, i.registered, i.hidden,
               cast(i.stack as text), cast(i.status as text), i.timestamp
        FROM item i JOIN character c ON c.id=i.character_id JOIN location l ON l.id=i.location_id
        """;
    using var r = command.ExecuteReader();
    string Str(int i) => r.IsDBNull(i) ? "" : r.GetString(i).Trim();
    while (r.Read())
    {
        var place = Str(3) switch {
            "inv" => "Inventory", "hands" => "Hands", "alongside" => "Alongside",
            "locker" => "Locker", var other => other
        };
        var types = Str(7).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var search = string.Join(" ", Str(0), Str(1), place, Str(4), Str(5), Str(6), Str(7), Str(12), Str(13));
        rows.Add(new Entry(Str(0), Str(1), Str(2) == "locker", place, Str(4), Str(5), types,
            r.IsDBNull(8) ? 1 : r.GetInt64(8), Str(9) == "Y", Str(10) == "Y", Str(11) == "Y",
            Str(12), Str(13), r.IsDBNull(14) ? 0 : r.GetInt64(14), search));
    }
    return rows;
}

record Place(string Game, string Owner, string Location, int Count, long Quantity, long Changed);
record Entry(string Game, string Owner, bool Locker, string Location, string Path, string Name,
    string[] Types, long Amount, bool Marked, bool Registered, bool Hidden, string Stack, string Status,
    long Changed, string Search);
