# Ironmantle

**A Windows client for GemStone IV.** Watch a fight unfold, follow several characters in one story, and compare hunts using your own logs. Play directly or connect through Lich.

**[Download for Windows](https://github.com/jbholtdev/Ironmantle/releases/latest)** · [First login](docs/getting-started.md) · [Moving from Wrayth](docs/from-wrayth.md) · [All guides](docs/README.md) · [Report a problem](https://github.com/jbholtdev/Ironmantle/issues)

![Ironmantle during a hunt, with Battlefield above Story and character panels alongside](docs/images/ironmantle.png)

## Your first login

1. **Install Ironmantle.** Download the `.msi` from the [latest release](https://github.com/jbholtdev/Ironmantle/releases/latest) for 64-bit Windows 10 or 11. The installer is unsigned, so Windows may show an unknown publisher warning.
2. **Choose how to connect.** Sign in with your GemStone IV account and select a character. Check **Log in through Lich** to run Lich scripts and walk by double-clicking the [map](docs/map.md). Leave it unchecked to connect directly.
3. **Get the Battlefield artwork.** Choose **Get artwork** on the login screen for the one-time download of about 1.7 GB. You can play without the pictures.

Already have a setup you like? [Import your Wrayth highlights, macros and scripts](docs/from-wrayth.md). Press the star beside a character to add it to **Quick play**.

## Set up your screen

> **Version 1.2.15** adds dock splits, timestamps, Bound and Rooted icons, and fractional Group Assist waits. Check the [latest release](https://github.com/jbholtdev/Ironmantle/releases/latest) for the installer version.

Drag a tab onto another panel to share the space. Drag it away from the window to float it. Save a layout under **Panels > Layout** and give each character a copy to adjust independently.

**Try the new splits.** Drag **Story** to the bottom center of **Battlefield**. Release when the gold preview covers just the lower part of Battlefield. Your Group panel can stay full height alongside it. Hold **Shift** while dragging to span the entire row instead.

| To do this | How |
| --- | --- |
| Put two panels side by side in a dock | Drag to the left or right edge of a panel, halfway down. Widen the dock if the preview doesn't fit. |
| Read several characters in one tab | **Panels > Unified Story** combines their stories and shows shared lines once. |
| Follow a conversation while its tab is hidden | New **Thoughts**, **Arrivals** and **Deaths** messages also appear in **Story** when their panels aren't visible. |
| Show local times on new messages | Right-click the tab or grip of any of those three panels and choose **Timestamps**. |

[Panel guide](docs/panels.md#move-and-stack) · [Themes, keys and aliases](docs/customize.md) · [Settings and backups](docs/saving.md)

## Hunt with your group

[Battlefield](docs/hunting.md#battlefield) shows your party facing the creatures, with health bars, spell effects, damage and weapon flares. When a creature is hard to reach, click its name or health bar to target it. A chain means **Bound** and a tree means **Rooted**.

![Expanded Group showing portraits, vital bars and active effects](docs/images/portraits.png)

- **Watch the party.** Under [Group layout](docs/groups.md#group-layout), choose a compressed list or a narrow or wide portrait view. See who's low on mana, which debuff expires next, and [where someone lost a weapon](docs/groups.md#who-was-disarmed).
- **Share a target.** Choose [Group targeting](docs/groups.md#group-targeting) to send your target to the linked characters listed by Group's **Show** filter. That includes characters in other rooms. Targeting alone doesn't attack.
- **Help a teammate.** [Group Assist](docs/groups.md#group-assist) can pull characters to their feet or use known cures. It's off by default. Set **Seconds before trying again** to `.5` for a half-second retry wait. Roundtime and spell limits still apply.

## Compare two hunts

Before heading out, open **Menu > Combat Reports** and choose **Logging settings**. Enable **Keep a log of the game** and **Raw game XML**. Afterward, choose **Today** and build a [local report](docs/hunting.md#combat-reports) in your browser.

Use **Compare** to put two characters, sessions or sets of gear side by side. Filter both by the same creature or attack to compare damage per mana and active combat DPS. Kills are estimates. Select a day to see its timeline, or export the filtered hits as CSV.

To find a particular line of dialogue or a script message, open **Menu > Search Logs** and select the local logs to search.

## Scripts and commands

| If you use | Try |
| --- | --- |
| [Lich](docs/scripts.md#lich-scripts) | Run `;` commands and dock script windows as panels. |
| [Wrayth or Wizard scripts](docs/scripts.md#built-in-scripts) | Type `.name` to run a built-in script without Lich. |
| [C# scripts](csharp-scripts.md) | Enable **C# scripts** under **Menu > Game menu > Advanced**. Type `#invdb katana` to [search Lich's saved inventory](csharp-scripts.md#search-saved-inventory). |
| Commands shared across characters | Open **Menu > Variables**. Give `$container` a default and override it for characters who carry a different bag. |

Writing a script? [Build a form](docs/scripts.md#forms-for-your-scripts), [add a panel from Lich](lich-scripts.md), or [send a command to another window](docs/groups.md#send-commands-to-your-other-characters).

## Help and development

Open **Menu > Help** to search the guides in the client. For common issues, see [Troubleshooting](docs/troubleshooting.md). If something breaks, [open an issue](https://github.com/jbholtdev/Ironmantle/issues) with the version on the login screen, what you did and what happened. Issues are public. Remove account names and private conversations from screenshots and logs first.

[Build from source](BUILDING.md) · [Inventory, quests and shops](docs/progress.md) · [Logs, backups and updates](docs/saving.md)

The code is available under the [MIT license](LICENSE). Fonts in `Assets/Fonts` have their own licenses. Creature descriptions in `Library` come from the game and its wiki and are outside the MIT license.
