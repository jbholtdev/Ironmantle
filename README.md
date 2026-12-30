# Ironmantle

A Windows front end for GemStone IV. It draws the fight, shows your whole group in one place, and works with or without Lich.

![Ironmantle during a hunt, with the Battlefield above the story](docs/images/ironmantle.png)

**[Download the latest version](https://github.com/jbholtdev/Ironmantle/releases/latest)** · **[Getting started](docs/getting-started.md)** · **[All guides](docs/README.md)**

**I'm looking for testers!** It's still in active development, so expect some rough edges. If something breaks, or you miss a feature from your current front end, [let me know](#help-me-test).

## Get started

1. Download the `.msi` from the [latest release](https://github.com/jbholtdev/Ironmantle/releases/latest) and run it. It isn't code signed yet, so Windows will probably warn you about an unknown publisher. Click **More info**, then **Run anyway**.
2. Log in with your GemStone IV account and pick a character. Tick **Log in through Lich** if you want your Lich scripts.
3. For the Battlefield pictures, press **Get artwork** on the login screen. It's one download of about 1.7 GB, and everything else works without it.

**Coming from Wrayth?** You can [bring your highlights, macros and scripts](docs/from-wrayth.md).

If you save your password, it's encrypted and stays on your computer.

## See the fight

- **[Battlefield](docs/hunting.md#battlefield).** Your group, the creatures and their health, damage and spells, and who is stunned, webbed, prone or dead. You can even put your own character in it.
- **[Wounds, buffs, debuffs and cooldowns](docs/hunting.md#injuries)** on screen all the time. Click a wound to `CURE` it.
- **[Action buttons](docs/hunting.md#action-buttons).** Two bars of up to 20 buttons for your own commands and scripts, each with a key if you like.

## Play several characters

![The Group panel](docs/images/group.png)

- **[Group panel](docs/groups.md#the-group-panel).** Health, mana, wounds, roundtime and location for every character you're running, and who else is in your group. It also shows [who was disarmed](docs/groups.md#who-was-disarmed), and in which room.
- **[Group Assist](docs/groups.md#group-assist).** Your characters pull each other to their feet, and cure stuns, webs, poison and disease with the spells they know. It's off until you turn it on.
- **[Quick play](docs/groups.md#start-the-whole-group).** Log in one character or a whole group with one click.
- **[Commands between windows](docs/groups.md#send-commands-to-your-other-characters).** Tell one character, or all of them, what to do from any window.

## Make it yours

- **[Panels](docs/panels.md).** More than 35 of them to drag, stack, float and dock. Every character has their own layout.
- **[Themes](docs/customize.md#themes).** Pick one of seven looks, or make your own and share it.
- **[Highlights, keys and aliases](docs/customize.md)** for all characters or just one. Highlights can play sounds.
- **[Web pages as panels](docs/panels.md#from-scripts-and-web-pages).** Keep the wiki next to the story.
- **Help** with all the guides and a search, under **Menu > Help**.

## Get around and get things done

- **[Map](docs/map.md).** Double-click a room to walk there (uses Lich's `go2`), search for places, and save favorites.
- **[Quests](docs/progress.md#quests).** Bounty, society task and quests with their progress, and how much Voln favor your next step takes.
- **[Experience](docs/progress.md#experience)** per minute and for the session.
- **[Your inventory](docs/progress.md#your-inventory).** New: find anything in any container, then move, sell, drop or give away many things at once.
- **[Your player shop](docs/progress.md#your-player-shop).** Sell, price and pull items without typing the `SHOP` commands.

## Run your scripts

- **[Lich scripts](docs/scripts.md#lich-scripts)** run the way they always have. You can also edit and update them from the menu, and their windows become panels.
- **[Wrayth and Wizard scripts](docs/scripts.md#built-in-scripts)** run without Lich.
- **[C# scripts](csharp-scripts.md).** New: write your own, with word suggestions in the editor. Off until you turn them on.
- **[Form builder](docs/scripts.md#forms-for-your-scripts).** New: draw a panel for your script with the mouse, for C# and Lich scripts.
- **[For Lich script writers](lich-scripts.md).** Add your own panels, read the health and wounds of all your characters, and send messages between them.

![A panel made by a Lich script](docs/images/script-panel.png)

## Keep what's yours

- **[Logs](docs/saving.md#keep-a-log)** as text, as a web page in color, or as the raw XML.
- **[Automatic backups](docs/saving.md#back-up-automatically)** of your settings and your Lich folder.
- **[Import and export](docs/saving.md#move-to-another-computer)** to move to another computer.

## Playing without Lich

Lich is optional. Leave **Log in through Lich** unticked and you connect straight to the game. You won't have `;` scripts or walking from the map. The map pictures are Lich's too, but you can [use a copy of them](docs/map.md#without-lich).

## Help me test

Just play the way you normally do. If you find a bug or have an idea, [open an issue](https://github.com/jbholtdev/Ironmantle/issues) and include:

- what you were doing and what happened
- your Ironmantle version (it's on the login screen)
- a screenshot, if you can

Issues are public, so check your screenshots for account names or private conversations first. [Problems and answers](docs/troubleshooting.md) may already have what you need.

## Build it yourself

The source code is here too. See [BUILDING.md](BUILDING.md).

## License

The code is under the [MIT license](LICENSE). The fonts in `Assets/Fonts` have their own license, included next to them. Creature descriptions in `Library` come from the game and its wiki, and aren't covered by the MIT license.
