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
| `Group` | Your group, with their health, room and conditions |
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
