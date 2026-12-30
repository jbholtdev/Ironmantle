# Logs, backups and updates

## Keep a log

**Menu > Game menu > Logging** saves your story as you play. Each character gets a folder, with one file per day.

- **Formats:** plain text, a web page in full color, or the raw XML the game sends (for other programs). Tick as many as you like.
- **What goes in:** everything in the Story window. You can add the time, your commands, room numbers, thoughts, and arrivals and deaths.
- **Files of their own** for Thoughts, and for speech and whispers.

**Log the Unified Story panel**, under Troubleshooting there, keeps what that panel shows, with the exact time on every line. `!im log unified_window true` and `false` do the same. It's off at first.

The files go to `Documents\Ironmantle Logs` unless you pick another folder. The XML includes whispers, so look before you share one.

## Back up automatically

**Menu > Game menu > Backups** keeps dated copies while Ironmantle is open. Choose how often, how many to keep, and where.

- **Ironmantle settings** and your own character pictures.
- **Your Lich folder:** Lich, scripts, their settings and maps.
- **Lich's saved logins** are left out unless you tick them, because they can hold passwords.

**Back up now** makes one right away. To get something back:

- **Restore settings...** shows what's in a copy, and you tick what comes back.
- For a script or another Lich file, **Open** the copy and drag the file out.

Turn this on before you need it. It's off at first.

## Move to another computer

1. On the old one: **Menu > Game menu > Advanced > Export all...**
2. Copy the file over.
3. On the new one: **Import...** on the same page, and tick what you want.

You can also use this to give one character's setup to another. An export never holds passwords. Quick play has account names in it, so leave that out if you share the file. C# scripts and what they save aren't part of it yet.

## Updates

When there's a new version, the login screen tells you. You can also look with **Menu > Check for updates...**.

Close your other Ironmantle windows first, then install it from there. Ironmantle closes, updates and opens again. Your settings are kept.

New artwork for the Battlefield is offered in the same place.

## Where everything is

| What | Where |
| --- | --- |
| Your settings | `%LOCALAPPDATA%\Ironmantle` |
| Your built-in and C# scripts | `%LOCALAPPDATA%\Ironmantle\scripts` |
| Copies of scripts you changed or deleted | `%LOCALAPPDATA%\Ironmantle\script-backups` |
| Files for reporting a problem | `%LOCALAPPDATA%\Ironmantle\troubleshooting` |
| Logs | `Documents\Ironmantle Logs` |
| Backups | `Documents\Ironmantle Backups` |

Paste an address like `%LOCALAPPDATA%\Ironmantle` into the Windows File Explorer to go there.
