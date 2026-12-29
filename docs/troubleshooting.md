# Problems and answers

## Installing and logging in

**Windows says the publisher is unknown.**
The installer isn't signed yet. Click **More info**, then **Run anyway**.

**My `;` scripts don't work.**
You're probably connected without Lich. On the login screen, tick **Log in through Lich**. If it's missing or grayed out, click **Find Lich...** and pick `lich.rbw` in your Lich folder.

**One character of my group didn't start.**
The game allows one character per account at a time. Ironmantle says who was skipped.

**The connection dropped.**
Press **Reconnect** on the login screen.

## Panels and windows

**A panel is gone.**
Click **Panels** at the top and click its name. If a whole side is missing, press the dock icon at the top right.

**My layout is a mess.**
Click **Panels** and pick one under **Start over with**.

**My window doesn't open where I left it.**
The first time a character logs in there's nothing saved yet. Put the window in place once, and it comes back there. Also check **Remember window positions** under **Menu > Game menu > Advanced**. If the screen it was on is no longer connected, it isn't used.

**The text stopped scrolling.**
You're scrolled up. Click the round arrow, or scroll to the bottom.

**The round arrow isn't there.**
Right-click the panel's tab and tick **Jump to Newest**.

## Hunting

**The Battlefield has no pictures.**
Press **Get artwork** on the login screen, or use **Menu > Check for updates...**. If you just downloaded them, close and open your other windows.

**Group Assist does nothing.**
- Is it on? The Group panel shows a red square when it is.
- Are your characters in the same in-game group, and in the same room?
- Does somebody know the spell? Look under **☰ > Group Assist... > Who can cure**. If a character is missing spells, log them in again.
- Is the helper on the **Exclude** list?

**Double-clicking the map does nothing.**
Walking needs Lich and its `go2` script. Also check that **Double-click walks there** is ticked in the map's **☰** menu.

## Scripts

**How do I stop a script?**
Esc for a `.name` script, `;kill name` for a Lich script, `#kill name` for a C# script. The **Running scripts** panel stops any of them.

**A script's window is in a panel and I want it separate.**
Press the **Let go** icon on the panel.

**Typing `#name` just sends it to the game.**
C# scripts are turned off. See [C# scripts](scripts.md#c-scripts).

## Report a problem

[Open an issue](https://github.com/jbholtdev/Ironmantle/issues) and tell us:

- what you were doing, and what happened
- your version, which is on the login screen
- a screenshot, if you can

If Ironmantle closed by itself or stopped answering, add `errors.log` and `freezes.log` from `%LOCALAPPDATA%\Ironmantle\troubleshooting`.

Issues are public. Check your pictures and files for account names and private conversations first.
