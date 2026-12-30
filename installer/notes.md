New here? Download Ironmantle-1.2.11.msi and run it. That's the only file you need. Then click "Get artwork" on the login screen to download the Battlefield art (about 1.7 GB, one time). Windows may warn about an unknown publisher: click "More info", then "Run anyway".

## New

- **Draw your own panels for scripts.** Press Form in the script editor, for a C# or Lich script.
  - Drag on buttons, fields, tick boxes, drop-downs, bars, lists and tables, and arrange them with tabs and groups. Try it lets you use the form before you save it.
  - Double-click a button to go to the code it runs.
  - The form is kept inside the script's own file, and opens as a panel you can dock, tab or float.
  - Lich scripts need the new `libironmantle.lic` from this release. The guides show how it works [in C#](https://github.com/jbholtdev/Ironmantle/blob/main/csharp-scripts.md#forms) and [in Lich scripts](https://github.com/jbholtdev/Ironmantle/blob/main/lich-scripts.md#draw-a-form).
- **An inventory window.** Menu > Inventory lists everything in the containers you carry. Typing `!im inv` opens it too, and you can put that on a key or an action button.
  - Search by name, or pick a category or a container. Alike items share a row, and you choose how many of them you want.
  - Tick what you want, then drop it, sell it, move it to another container, throw it in the bin, or give it to someone. When you give several things, the next is offered once the last is accepted.
  - A warning lists the items before anything is dropped, sold or thrown away. Items you marked as unsellable are kept.
  - Selling shows you a buyer's lower offer before you take it, and stows any note you're paid with. If there's a bin in the shop, you can throw away what the buyer didn't want.
  - Ignore the containers you never want to see there.
  - Point at an item for what `RECALL` says, or right-click it for Recall, Inspect, Analyze and Read.
  - You need one free hand. The [guide](https://github.com/jbholtdev/Ironmantle/blob/main/docs/progress.md#your-inventory) has the details.
- **Help inside Ironmantle.** Menu > Help has all the guides, with a search. Right-click a panel's tab and pick Help to read about that panel.
- **Check a C# script without running it.** Press Compile or Ctrl+B in the script editor, and it lists any mistakes. A yellow underline marks something that can be missing when the script runs, such as a target you don't have.

## Fixed

- **Text you type in a script's panel is saved when you click elsewhere.** It used to be lost if you clicked a button or tick box without pressing Enter first.
- **The Shop panel no longer sits waiting in a quiet shop.** Read the shop and Find my other rooms could take up to 24 seconds longer than they needed to.
- **The Shop panel knows when an item went into a container with hidden pockets.** It used to say it wasn't put away.
- **When C# scripts crash, you're told why.** On a busy computer it sometimes only said that they closed.
