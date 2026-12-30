# Playing several characters

Every character gets a window, and the windows on your computer talk to each other. Nothing has to be set up, and none of it goes through the game.

## Start the whole group

1. Save each character to **Quick play** on the login screen, with the star next to its name.
2. Press **⋮** on a character's card and type a group name under **Groups**. A character can be in more than one.
3. Press the group's button. One character plays in this window, and each of the others gets a new one.

The game allows one character per account at a time. If two in a group share an account, only the first starts, and Ironmantle tells you.

Each window opens where that character had it last.

## The Group panel

![The Group panel](images/group.png)

You only need this panel in **one** window. It shows, for each of your characters:

- health and mana
- the worst wounds
- stunned, webbed, prone, bleeding, poisoned and so on
- roundtime
- their bounty, as a **B** in a circle: blue while they work on it, and green when it's done
- the room they're in: click the number to walk there (needs Lich)

People in your in-game group who don't use Ironmantle on this computer show up too, with whether they're in the room and if they're down, stunned or webbed. The game doesn't send their health or mana.

The **☰** menu has:

- **Show me in group:** puts this window's own character at the top.
- **Show bounties:** untick it to leave out the bounty circles.
- **Show everyone**, **Show my group**, or one of your saved groups.
- **Group Assist...:** see below.

### Bounties

The circle around the **B** fills up as the count goes, such as creatures killed or gems handed in. A bounty with one thing to do, such as finding a child or an heirloom, stays empty until it's done. Grey means it was assigned but not started, and red means it failed. Point at the character to see what the bounty is.

### Who was disarmed

A crossed-out sword next to a name means that character lost a weapon, and the number is the room it happened in. Click the sword or the number to walk there. Point at the character to see what they lost. It clears when the weapon is back in their hand. If you've given up on it, right-click the character and pick **Clear disarmed**.

## Group Assist

![Group Assist's settings](images/group-assist.png)

Your characters can help each other without you switching windows. They pull up whoever is down, and cast these on whoever needs them, if they know the spell:

| Trouble | What they do |
| --- | --- |
| Lying down or asleep, or sitting | `PULL` |
| Kneeling | `PULL`, only if you turn it on. Crossbow users kneel on purpose |
| Stunned | Stun Relief (108) |
| Webbed | Untrammel (209) |
| Poisoned | Unpoison (114) |
| Diseased | Undisease (113) |
| Overexerted, or still down after two pulls | Adrenal Surge (1107) |
| Two or more stunned or webbed | Troubadour's Rally (1040), only if you turn it on |

**Turn it on:** press the green arrow at the top of the Group panel. The red square stops it. This works for all your windows at once.

**Set it up:** open **☰ > Group Assist...**. You choose what they do, how long to wait before trying the same thing again, and who never helps. Under **Who can cure** you see which of the spells each character knows.

Good to know:

- They help everyone in their in-game group who is in the same room.
- The game shows poison and disease only for your own characters.
- Log each character in once, so Ironmantle can learn their spells.
- If your group is closed and one of your own characters tries to join, it's opened for you. They have to try again.

## Send commands to your other characters

Type these in any window:

| Type | What it does |
| --- | --- |
| `!im who` | Lists the characters you can reach |
| `!im Brielle look` | Sends a command to one character. The start of the name is enough |
| `!im all stand` | Everyone, this character too |
| `!im others stand` | Everyone but this character |
| `!im current hide` | Those in your in-game group now |
| `!im currentall hide` | The same, and this character too |
| `!im inventory` | Opens this character's [Inventory window](progress.md#your-inventory). `!im inv` for short |
| `!im injured` | Who is hurt, and where |
| `!im help` | The whole list |

The command can be anything you could type there yourself, such as `look`, `;go2 bank` or `.loot`.

**Saved groups** let you name a few characters and reach them together:

| Type | What it does |
| --- | --- |
| `!im group join hunters Brielle` | Adds a character to a group. Without a name, this character |
| `!im group leave hunters Brielle` | Takes one out |
| `!im group list` | Shows your groups, and how many of each are playing |
| `!im @hunters stand` | Sends a command to that group |

Put your favorites on an [action button](hunting.md#action-buttons), a [key](customize.md#key-bindings) or an [alias](customize.md#aliases).

## Alerts

Ironmantle can flash on the taskbar when a character you aren't looking at is hurt, stunned, dead, whispered to or disconnected. See [Taskbar alerts](customize.md#taskbar-alerts).
