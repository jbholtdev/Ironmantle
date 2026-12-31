# Hunting

These panels show what matters in a fight, so you don't have to pick it out of the scroll.

## Battlefield

![The Battlefield panel, with your group on the left and the creatures on the right](images/battlefield.png)

The Battlefield draws the fight: your group on one side, creatures on the other, with health bars, damage, spells and weapon flares. You can see at a glance who is stunned, webbed, prone or dead.

Your party keeps its formation as creatures arrive and leave. Each side spreads into three rows once it has three or more characters or creatures. When the fight gets crowded, you can target a creature by its name or health bar even if another creature stands in front of it.

- **Click a creature** to target it. Choose [Group targeting](groups.md#group-targeting) in the ☰ menu to share clicks with the linked characters shown in Group.
- **Right-click a creature** for everything the game lets you do with it.
- **Click yourself** to pick how you look.

Its **☰** menu can **Hide friendlies** (familiars, spirits, pets, escorts and shopkeepers) and **Hide dead**. While the dead are hidden, a corner shows how many there are.

It needs the artwork. If you see no pictures, press **Get artwork** on the login screen or use **Menu > Check for updates...**.

**Want your own character in it?** Open **☰ > My look...** and press **How to make your own pictures...** for steps. If you already have a pack made for your character, press **Import a sprite pack...**.

## Combat Reports

Choose **Menu > Combat Reports** and pick **Today**, **Yesterday**, **Last 7 days**, or **Custom range**. For new hunts, turn on logging and **Raw game XML** in **Logging settings**. Reports use the XML files in your configured log folder, including those from characters who are offline.

The report opens in your browser as a local snapshot. You can keep playing while it builds. Use **Saved reports** to revisit a snapshot or **Build report** to update it. Reports contain character names and combat data.

Use **Compare** to put two characters, sessions, days or sets of held items side by side. Use the other filters to narrow both columns to the same hunting area, creature or attack. **Held gear** shows observed hand contents, with a question mark for an unknown hand. The daily chart opens a timeline when you select a day. **Export hits** saves the filtered hit log as CSV.

Only recognized first-person attacks count. Kills are estimated, DPS uses active combat time, and damage per mana uses casts with a measured cost. Open **How the numbers are calculated** in the report for details.

## Room

A list of the creatures, hazards and people here, and a count of anyone hiding. Click a creature to target it, or right-click for its menu. **Hide friendlies** is in the **☰** menu.

## Injuries

Red numbers are wounds, amber ones are scars, and the number is the rank. Point at one to read it. Click it to send `CURE` for that spot.

## Effects

![The Effects panel](images/effects.png)

Buffs, debuffs and cooldowns with the time each has left. The counts at the top filter the list: **▲** for buffs, **▼** for debuffs, the stopwatch for cooldowns. Click it again to see everything.

## Hands

What you hold, your prepared spell and your reserve slots.

- **Click a hand** to put away what's in it, or to ready something when it's empty. To begin with that's `stow` for a full hand, and `ready shield` (left) or `ready weapon` (right) for an empty one.
- **Right-click a hand** to change what it sends.
- **Right-click elsewhere** on the panel to choose which rows it shows.

## Action buttons

![Action buttons as rows and as squares](images/action-buttons.png)

There are two bars, and each character has their own.

- **Click +** to add a button.
- **Right-click a button** to change it:
  - give it a name and what it sends
  - click the key box and press a key, and that key presses the button
  - show the bar as rows or as squares, with up to 20 buttons
- **Several commands:** put `\r` between them, such as `stand\rhide`.
- **Script Control** starts a Lich script, and stops it when you click again. The button has a green border while the script runs. Options such as `quick` for bigshot go in their own box.

The second bar is off at first. Turn on **Action buttons 2** in the Panels list.

## Disarmed?

If a weapon is knocked out of your hand, the [Group panel](groups.md#who-was-disarmed) shows a crossed-out sword with the room it happened in. Click it to walk back there.

## Roundtime

Roundtime and cast time count down in the command box. The **State** panel shows stuns, webs, bleeding, poison, disease and your posture.
