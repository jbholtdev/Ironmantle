# C# scripts

Ironmantle can run scripts written in C#. They are off until you turn them on: tick **C# scripts** under Menu > Game menu > Advanced.

**A C# script can do anything on your PC that you can. Only run ones you trust.**

## Your first script

1. Press **Add a C# script...** under the tick box. Later, you'll find your scripts under Menu > Scripts, on the **Built-in scripts** tab.
2. Leave **C#** ticked, type a name and press **Create**. The editor opens with a short example.
3. Save it, then type `#name` in the game.

| Type | What it does |
| --- | --- |
| `#name` | Starts a script, or starts it over |
| `#name kobold 5` | The words after the name are in `args` |
| `#kill name` | Stops it, even if it is stuck |
| `#kill all` | Stops all of this character's C# scripts |

The editor suggests words as you type, or when you press Ctrl+Space. Errors are underlined in red. A yellow line marks something that can be null, such as `GameObj.Target.Name` when you have no target. The script still runs, but stops there if it is. Write `GameObj.Target?.Name`, or check it first.

**Compile** (Ctrl+B) checks the whole script without running it, and lists everything that's wrong. Click an error to go to its line. Starting a script uses the file as you last saved it. It's only compiled again if it changed since the last time, no matter which editor you changed it in.

### Search saved inventory

Ironmantle includes `#invdb`. Enable C# scripts under **Menu > Game menu > Advanced** to use it. Editing the bundled script creates a personal copy in `%LOCALAPPDATA%\Ironmantle\scripts\invdb.cs`. Your own copy takes priority across updates. Deleting the personal copy brings back the bundled version.

Type `#invdb` to browse saved inventory and lockers across characters, or `#invdb katana` to start with a search. Press Enter to apply search terms. **Locations** groups the matches by game, owner and location. **Show** opens that group's items. **Changed** is the date the record last changed.

Search and **Reload** read Lich's `data\inv.db3` locally. The scan buttons under **Update** run Lich's `invdb` for the current window's character, regardless of the selected owner. Scan while idle because Lich may open and close containers.

## Sending and waiting

Put `await` in front of anything that takes time.

```csharp
await Game.Send("search");
var line = await Game.WaitFor("You find", 10);
if (line is null)
{
    Echo("Nothing after 10 seconds.");
}

await Me.WaitForRoundtime();
await Pause(2);

var coins = await Game.Ask("wealth", new Regex(@"You have ([\d,]+)"));
Echo(coins?.Groups[1].Value);
```

`Game.Lines()` gives you every line of text as it comes, and `Game.Xml()` the raw stream:

```csharp
await foreach (var line in Game.Lines())
{
    if (line.Contains("coins"))
    {
        Echo("Heard: " + line);
    }
}
```

`Start` runs a second job at the same time:

```csharp
_ = Start(async () =>
{
    while (true)
    {
        await Pause(1);
        if (Me.HealthPercent < 50)
        {
            Echo("Careful!");
        }
    }
});

await Game.WaitFor("never mind");
```

## What is around you

| Name | What it has |
| --- | --- |
| `Me` | Health, mana, roundtime, stance, hands, conditions, effects, wounds |
| `Room` | Id, title, description, exits, creatures, people, loot |
| `Group` | `Members` are your characters with an Ironmantle open on this PC, with their health, wounds, room and conditions. `Names` is everyone in your in-game group |
| `GameObj` | `Npcs`, `Targets`, `Target`, `Pcs`, `Loot`, `RightHand`, `LeftHand`, `Find("ruby")` |

These are always up to date, so ask again instead of keeping an old list. Use `Ref` to name one exact thing to the game:

```csharp
foreach (var gem in GameObj.Loot.Where(item => item.IsType("gem")))
{
    await Game.Send($"get {gem.Ref}");
    await Me.WaitForRoundtime();
}
```

`IsType` uses Lich's own item lists, so it needs a character signed in through Lich.

## Right-click menus

Add an item to the right-click menu of players, and it starts a script on whoever you clicked:

```csharp
Menus.Players.Add("Raise", "raise");
```

You only need to run that once. The item stays for this character until you remove it. You can also add and remove items by hand: press **Right-click menus...** on the **Built-in scripts** tab.

The script it starts, here `raise.cs`, finds who was clicked in `Clicked`:

```csharp
if (Clicked is not Person who)
{
    Echo("Right-click somebody and pick Raise.");
    return;
}

if (!who.IsDead)
{
    Echo($"{who.Name} is not dead.");
    return;
}

await Game.Send("prepare 318");
await Game.Send($"cast {who.Ref}");
```

| Name | What it does |
| --- | --- |
| `Menus.Players`, `.Creatures`, `.Items`, `.All` | The menus. `Items` is for everything that isn't a player or a creature |
| `.Add("Heal", "heal")` | Adds an item that starts `#heal`. Adding the same text again changes its script |
| `.Remove("Heal")` | Takes it out |
| `Clicked` | A `Person`, a `Creature` or an item. It's null when the script wasn't started from a menu |

- The name is in `args` too, so a script made for `#heal Alaric` works from the menu as it is.
- Your items are in the menus of names and things in the story and other text panels, and in the Room, Battlefield and Group panels.
- Somebody in the Group panel can be in another room. Then `who.IsHere` is false.
- Picking an item while its script is still running starts the script over.

## Forms

A form is a panel of your own, with buttons, fields, lists and anything else you need. You draw it, and it's kept inside the script's own file.

1. Open your script in the editor and press **Form**.
2. Drag controls from the left onto the form. Drop one on the left or right end of another to put them side by side.
3. Click a control to change its name, text and color on the right. **Try it** lets you use the form right there.
4. Double-click a button to save the form and go to the code it runs.

![The form builder](docs/images/form-builder.png)

The form becomes a comment at the top of your script, so you can also write or change it by hand:

```csharp
/* form heal "Group Heal"
  group "Who to heal"
    field who "Name"
    toggle full "Heal scars too"
  row
    button heal "Heal"
    button stop "Stop" color=red
  list log rows=5
*/

var form = Form.Open("heal");

form["heal"].Clicked += async () =>
{
    form["heal"].Enabled = false;
    await Game.Send($"cure {form["who"].Text}");
    form["log"].Add($"Healed {form["who"].Text}, {(form["full"].Checked ? "scars too" : "wounds only")}");
    await Me.WaitForRoundtime();
    form["heal"].Enabled = true;
};

form["stop"].Clicked += () => form.Close();
```

The form is a panel like any other: dock it, put it in a tab or let it float. Your script keeps running until you close it. `await form.Closed;` waits for that if there's more to do afterwards.

### What goes in a form

One line each. What a group, row or tab holds is further to the right than the group, row or tab itself.

| Control | What it is |
| --- | --- |
| `label status "Ready"` | Text |
| `field who "Name" value="Alaric"` | Something to type in |
| `button heal "Heal"` | A button |
| `toggle full "Heal scars too" on` | A tick box. `on` ticks it at first |
| `choice spell "Spell" choices="Heal \| Cure"` | A drop-down |
| `bar mana "Mana" value=40 max=80` | A bar |
| `list log rows=5` | Lines of text. `rows` is how many show at once |
| `table people columns="Name \| Health"` | Rows and columns |
| `group "Who to heal" columns=2` | A frame around other controls, in one or more columns. The title can be left out |
| `row` | Puts what it holds side by side |
| `tabs main`, with `tab "Heal"` inside | Pages, one at a time |

- **Any of them** can have `hint="..."`, `width=2` (twice the room of the others in its row), `disabled` and `hidden`.
- **Colors** work on labels, buttons, bars and groups: `color=red`, `orange`, `amber`, `green`, `blue`, `purple`, `gold`, `gray`, `white` or `"#rrggbb"`.
- **After the form's title,** `popup` opens it over the game, and `width=500` says how wide.
- A script can have several forms, each with its own name.

### What your script can do with it

| In your script | What it does |
| --- | --- |
| `form["who"].Text` | What a field, label, button or drop-down says. Read it or change it |
| `form["full"].Checked` | Whether a tick box is ticked |
| `form["mana"].Value`, `.Max`, `.Note` | How far a bar is, when it's full, and what it says at its end |
| `form["spell"].Choices`, `.Selected` | What a drop-down offers, and what's picked |
| `form["main"].Selected = "Settings"` | Opens a tab |
| `form["log"].Add("Done")`, `.Clear()` | Adds a line to a list, or empties it |
| `form["people"].Add("Alaric", new Cell("54%", "red"))` | Adds a row to a table, with one cell in color |
| `.Enabled`, `.Visible`, `.Color`, `.Hint` | Work on any control. For a group or tab, `.Enabled` and `.Visible` go for everything in it |
| `.Clicked +=` | Runs when a button is clicked, or a row of a list or table. `.Row` is the row |
| `.Changed +=` | Runs when a field, tick box, drop-down or tab changes. A field counts when you press Enter or leave it |

A misspelled name is underlined as you type, like any other mistake.

## Asking Lich

`Lich` runs a line of Ruby in Lich and brings back the answer.

```csharp
var room = await Lich.RoomId();
var worn = await Lich.Inventory();
var level = await Lich.Eval<int>("Stats.level");
Echo($"Level {level}, room {room}, wearing {worn.Count} things.");

if (!await Lich.IsRunning("go2"))
{
    await Lich.Start("go2 bank");
}
```

## Keeping things

Anything you save is still there next time. `Store.Mine` is for this script and character, `Store.Script` is for this script on all your characters, and `Store.Everyone` is for all scripts and characters.

```csharp
var hunt = Store.Mine.Load("hunt", new Hunt())!;
hunt.Kills++;
Store.Mine.Save("hunt", hunt);

// Safe when several characters do it at once.
var total = Store.Script.Update("total", 0, kills => kills + 1);

// A list that grows.
Store.Mine.Add("log", $"{DateTime.Now}: kill {hunt.Kills}");
Echo(string.Join("\n", Store.Mine.Last<string>("log", 5)));

// A JSON file you can open and edit.
JsonFile.Save("hunt", hunt);
Echo(JsonFile.PathFor("hunt"));

class Hunt
{
    public int Kills { get; set; }
}
```

## Good to know

- Each character's C# scripts run in a process of their own, started when you first use one. It takes up to about 100 MB of memory, and much less when none of the scripts had to be compiled.
- If a stuck script can't be stopped any other way, that process is ended, and that character's other C# scripts end with it.
- Commands are held to 5 a second after the first 10.
- The Session log panel notes when a script starts and ends. What goes wrong is told in the story.
- Pausing scripts and Esc work on `.name` scripts only.
- Scripts and what they save are not part of the settings export.
