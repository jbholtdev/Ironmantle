# Combat reports

In Ironmantle use **Menu > Combat Reports**. Choose Today, Yesterday, Last 7 days or Custom range. The client uses the configured XML log folder and Lich's Ruby. Reports are saved under `%LOCALAPPDATA%\Ironmantle\CombatReports`. Rebuilding the same range replaces its saved snapshot.

## Standalone use

Double-click **Today.cmd** on Windows to rebuild today's report and open it in your default browser. This uses Ruby on your PATH, including Ruby4Lich, and the XML logs in Documents\Ironmantle Logs. Enable raw XML logging on each character you want to analyze. The report runs locally, independently of the client.

For a different date or custom log location, run this from the repository root.

```powershell
ruby CombatReport/report.rb 'D:\Ironmantle Logs' 2026-12-31
ruby CombatReport/report.rb 'D:\Ironmantle Logs' 2026-12-25 2026-12-31
```

The generated `output/YYYY-MM-DD.html` is a self-contained snapshot. Opening it again shows the same numbers until you rebuild. It includes character names and derived combat data. Keep it private. The output folder is ignored by Git.

Click a day to open its timeline, a timeline bar to zoom, or a row name to filter. Click a column heading to sort. **Compare** shows two characters, sessions, held gear combinations or other selections side by side. **Reset** restores the full range. **Export hits** saves the current selection as CSV.

## Coverage

This prototype recognizes the first-person melee, archery, shield, blade and casting messages in the sample hunts. It skips attacks it can't identify. New maneuvers can be added to `ACTIONS` in `report.rb`. A prompt may contain several strikes, attacks by other characters, delayed effects or multiple targets, so attribution is approximate. The report's calculation notes explain the handling of mana samples, active time, kills and damaging flares.

Run `ruby CombatReport/check.rb` to check the parser with synthetic logs. No game connection or player data is needed.
