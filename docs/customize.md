# Making it yours

All of this is under **Menu > Game menu**. Key bindings, aliases and scripts are on the main menu too.

## Highlights

Color names, words or whole lines, and play a sound when they appear.

1. Open **Highlights** and press **New**.
2. Type the text, and pick a color. A background color is optional.
3. Tick what fits:
   - **Color the whole line** instead of only the words
   - **Character name** matches only whole words that start with a capital, so *Tre* never colors a *tree*
   - **Ignore case**, or **Whole words only**
4. For a sound, choose a `.wav` file or one of the **Windows sounds**. **Play** tries it out.
5. Press **Save**.

A highlight can be for all characters or just one. **Mute highlight sounds, all windows** turns off every sound at once.

## Key bindings

Make any key send a command, or several.

1. Open **Key bindings** and choose who it's for: **Global** is every character. A character's own key beats a Global one.
2. Press **Add binding** and press the key, with Ctrl, Alt or Shift if you like.
3. Type what it should send, and save it.

| Code | What it does |
| --- | --- |
| `\x` | Clears the command box |
| `\r` | Sends what comes before it |
| `@` | Leaves the cursor there |
| `[north]` | Short for `\xnorth\r` |

For example, `\xstow right\rget @\rstow right` stows your right hand, waits for you to finish typing the *get*, and then stows again.

**A key that starts a script** works too: `[;bigshot quick]`, `[.loot]`.

## Aliases

Short words for longer commands. Open **Aliases**, press **New**, type the short word and what to send, with one command per line.

- `\?` is replaced by whatever you type after the alias. An alias `gt` for `get \? from my cloak` turns `gt gem` into `get gem from my cloak`.
- Without `\?`, what you type after it is added to the end of a one-line alias.
- **Copy from Lich** brings over your Lich aliases. Nothing changes in Lich.

## Themes

![Choosing a theme](images/themes.png)

There are seven looks: Iron and brass, Graphite, Midnight blue, Deep forest, Ember, Amethyst and High contrast.

To make your own, press **Make a copy to change** and pick a color for each part. **Export...** saves your theme as a file for a friend, and **Import...** loads one. Your highlights and story colors stay the way you set them.

## Fonts and story colors

Under **Game settings**:

- **Fonts** for the story, the other tabs and the room text, and their size.
- **Story history**: how many lines the Story and the Unified Story keep for scrolling back, from 1,500 to 50,000.
- **Story colors** for speech, whispers, room names, directions and more. Your highlights go on top.

To change the text size for one character only, use **Text size** in the **Panels** list.

## Taskbar alerts

Also under **Game settings**. Ironmantle can flash on the taskbar when it's behind another window and:

- your health drops under a number you pick
- you're stunned, or you die
- someone whispers to you
- the connection drops

## Flags

**Flags** shows this character's own settings in the game, which you'd otherwise change with the `FLAG` command. Click one to switch it.

## Advanced

- **Clickable links** in the game text.
- **Remember window positions.**
- **C# scripts.** Off unless you turn them on. See [Scripts](scripts.md#c-scripts).
- **Export and import** of your settings. See [Logs, backups and updates](saving.md#move-to-another-computer).
