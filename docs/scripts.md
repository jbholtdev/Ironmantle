# Scripts

There are three kinds. You can use them all at once.

| Kind | You type | Good for |
| --- | --- | --- |
| Lich scripts | `;name` | Everything the Lich community has made. Needs Lich |
| Built-in `.name` scripts | `.name` | Your old Wrayth and Wizard scripts, and simple lists of commands |
| C# scripts | `#name` | Writing your own with full access to the game's data. Off until you turn them on |

Open **Menu > Scripts...** to see, edit, run and add them. The tabs at the top switch between **Lich scripts** and **Built-in scripts**. The built-in tab has both `.name` and C# scripts.

Ironmantle includes [InvDB](../csharp-scripts.md#search-saved-inventory). With C# scripts enabled, type `#invdb` to browse Lich's saved inventory or `#invdb katana` to search for an item.

## Lich scripts

They run the way they always have. The Scripts page can also:

- **Edit** a script. The first save keeps a copy of the version you opened.
- **Update** one, or **every** script that has a newer version. Copies of the old ones are kept, and your `custom` folder is left alone.
- **Add** and **Delete**.

The **Lich** menu at the top of the window has more: pause or kill everything, find new scripts in the repository or Jinx, get the newest map, and update or back up Lich itself.

### Running scripts

The **Running scripts** panel lists what's running, with **Restart** and **Kill** for each. **Show hidden scripts** is in its **☰** menu.

You can also make an [action button](hunting.md#action-buttons) that starts and stops a script.

### Windows that scripts open

If a Lich script opens a window of its own, Ironmantle turns it into a panel. You can dock it, stack it or float it like any other.

- **Let go**, the icon at its top right, makes it an ordinary window again.
- To keep them all separate, click **Panels** and choose **On their own** under **Lich windows**.

## Built-in scripts

These understand the Wrayth and Wizard commands: `PUT`, `ECHO`, `PAUSE`, `WAIT`, `WAITFOR`, `WAITFORRE`, `MATCH`, `MATCHRE`, `MATCHWAIT`, `GOTO`, `MOVE`, `NEXTROOM`, `COUNTER`, `SAVE`, `SHIFT`, `SETVARIABLE`, `DELETEVARIABLE` and `EXIT`.

A small one that searches until it finds something:

```
# Searches until something turns up
start:
  MATCH start don't find anything
  MATCH done You find
  PUT search
  MATCHWAIT

done:
  ECHO Found it!
```

**Esc** stops it, and **Shift+Esc** pauses it. One runs at a time.

## C# scripts

They're new, and off until you want them:

1. Tick **C# scripts** under **Menu > Game menu > Advanced**.
2. Press **Add a C# script...** right below it, type a name and press **Create**.
3. Save it, then type `#name` in the game. `#kill name` stops it.

```csharp
foreach (var gem in GameObj.Loot.Where(item => item.IsType("gem")))
{
    await Game.Send($"get {gem.Ref}");
    await Me.WaitForRoundtime();
}
```

![The script editor suggesting words](images/script-editor.png)

The editor suggests words as you type, underlines mistakes, and lists every error when you press **Compile**.

**A C# script can do anything on your PC that you can. Only run ones you trust.**

The [C# guide](../csharp-scripts.md) covers the rest.

## Forms for your scripts

Press **Form** in the script editor to draw a panel for your script: drag on buttons, fields, lists, tabs and groups, then double-click a button to write what it does. It works for C# and Lich scripts, and the form is kept inside the script's own file.

![The form builder](images/form-builder.png)

How to use it: [in C#](../csharp-scripts.md#forms), [in Lich scripts](../lich-scripts.md#draw-a-form).

## Write Lich scripts that use Ironmantle

With `libironmantle.lic`, a Lich script can add its own panel, read the health and wounds of all your characters, and send messages to scripts on the others.

![A panel made by a Lich script](images/script-panel.png)

See [Lich scripts and Ironmantle](../lich-scripts.md).
