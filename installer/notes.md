New here? Download Ironmantle-1.2.12.msi and run it. That's the only file you need. Then click "Get artwork" on the login screen to download the Battlefield art (about 1.7 GB, one time). Windows may warn about an unknown publisher: click "More info", then "Run anyway".

## New

- **See everyone's bounty in the Group panel.** Each of your characters with a bounty gets a **B** in a circle.
  - Blue means they're working on it, and the circle fills up as the count goes. Green is done, grey is not started yet, and red is failed.
  - Point at the character to see what the bounty is.
  - Don't want them? Untick **Show bounties** in the panel's ☰ menu.
- **Search your loot.** Type at the top of the Loot panel to show only the lines with those words. Esc clears it.
- **Add your own right-click menu items.** Each one starts one of your C# scripts on the player, creature or item you clicked.
  - Press **Right-click menus...** on the Built-in scripts tab to add one, or let a script do it.
  - They show up in the story, and in the Room, Battlefield and Group panels.
  - The [guide](https://github.com/jbholtdev/Ironmantle/blob/main/csharp-scripts.md#right-click-menus) has an example.

## Fixed

- **The Voln bar moves while you hunt.** It used to change only when you logged in. Now it moves with every undead you release, and your next login corrects it. In a group it's an estimate that gets better as it learns your usual share.
- **Script windows get their title bar back when you let them go.** Sometimes a window stayed without one, and then it couldn't be moved or resized.
- **Forms in Lich scripts open on a busy computer.** They could give up when Ironmantle was slow to answer. This needs the new `libironmantle.lic` from this release.
