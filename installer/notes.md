New here? Download Ironmantle-1.2.13.msi and run it. That's the only file you need. Then click "Get artwork" on the login screen to download the Battlefield art (about 1.7 GB, one time). Windows may warn about an unknown publisher: click "More info", then "Run anyway".

**Playing several characters?** Run the same build in every linked window so script output with dollar signs reaches each character exactly as written.

## New

- **Menu > Variables** lets you use names like `$container` in commands and aliases. Set a default under **All characters** and override it for individual characters. Each window uses its own value, even for group commands.
- **Panels > Layout** lets you save, import and export panel arrangements. All your characters can use a saved layout and rearrange their own copy. Adjust **UI Scale** for each character under **Panels** or **Game settings**.
- **Story** can open in its own window. Choose **Panels > Story** to bring it back. Open **Panels > Unified Story** to play from one tab that combines your characters' stories and shows shared lines once. Set how far you can scroll back under **Game settings > Story history**.
- **Battlefield** shows room hazards, counts of other and hidden players, and icons for creature conditions. Turn on **Show compass** in its ☰ menu. In a crowd, click a creature's name or health bar to target it.
- **Group > ☰ > Group layout** offers two new portrait views with vital bars. Turn on **Group targeting** in Group, Room or Battlefield to share target clicks with linked characters shown in Group, even in other rooms.
- **Menu > Search Logs** finds text across the local log files you select.
- **Menu > Combat Reports** opens a local report in your browser. Compare hunts, characters or gear. Before your next hunt, open **Logging settings** in that menu and turn on **Keep a log of the game** and **Raw game XML**.
- **Search saved inventory.** With C# scripts enabled, type `#invdb` to browse Lich's saved inventory across characters or `#invdb katana` to find an item.
- Lich script authors can download `libironmantle.lic` 0.7 from this release to set a new pop-up's initial width with the optional `width:` argument to `Ironmantle.panel`.

## Fixed

- Group tracks items lost from both hands when you're disarmed. The warning stays until you recover both items or clear it.
- Battlefield shows targeted buffs on the character who received them and clears the tooltip when a creature leaves.
- Closed panels reopen where you left them. Story returns to the center if its saved position is gone.
