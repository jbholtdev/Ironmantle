New here? Download Ironmantle-1.2.6.msi and run it. That's the only file you need. Then click "Get artwork" on the login screen to download the Battlefield art (about 1.7 GB, one time). Windows may warn about an unknown publisher: click "More info", then "Run anyway".

## New

- **Parameters for Script Control buttons.** Right-click a button, pick Script Control, and type them in their own box, such as `quick` for bigshot. Buttons that already had parameters after the script's name keep working.

## Fixed

- **Dropping a panel into a row no longer makes the whole row grow.** Drag Thoughts, or any other text panel, next to or on top of another panel and the row stays the height the preview showed. Drag the bar under the row to change it, or double-click the bar to fit.
- **Resizing is safer.** If a size makes Ironmantle redraw over and over, the panel goes back to the last size that worked and lets go of the mouse.

One player's Ironmantle locked up while resizing the Group panel, and we haven't found the cause yet. If yours stops answering, please send us `freezes.log` and `errors.log` from `%LOCALAPPDATA%\Ironmantle\troubleshooting`, and tell us which edge you were dragging.
