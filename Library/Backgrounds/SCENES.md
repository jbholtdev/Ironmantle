# Reusable scenes

Every fight gets its background from a short list of scene types, so 17 paintings cover all 130 hunting zones. Six are done: they reuse existing zone paintings. **11 are left to paint.**

## To paint

In this order, because the first ones are seen by the most creatures:

| Scene | Save as (in `Library/Backgrounds/`) | Creatures found there |
|---|---|---|
| tunnels | `scenes/tunnels.png` | 112 |
| grassland | `scenes/grassland.png` | 94 |
| castle | `scenes/castle.png` | 75 |
| temple | `scenes/temple.png` | 71 |
| desert | `scenes/desert.png` | 39 |
| swamp | `scenes/swamp.png` | 33 |
| rift | `scenes/rift.png` | 26 |
| darkwood | `scenes/darkwood.png` | 22 |
| jungle | `scenes/jungle.png` | 20 |
| volcano | `scenes/volcano.png` | 17 |
| town | `scenes/town.png` | 16 |

The full prompt for each is in [scene-prompts.json](scene-prompts.json). They use the same style wording as the seven finished paintings, so the set will match.

## The picture

- One opaque PNG, wide 16:9. The finished paintings show the size to match.
- The ground line is at 84% of the height. The bottom 30% is one flat, level, quiet floor right across the picture, because fighters stand anywhere on it.
- Players stand on the left and creatures on the right. Keep both sides open and put the detail in the upper half.
- No people, creatures, writing, emblems, border or interface.
- Paint a *kind* of place, not a famous one. The same swamp serves every swamp in the game.
- It is often shown small. Check that it still reads at 400 px wide.

Save the file under the name in the table and it is in use the next time a fight starts. Nothing else needs editing.

## Already covered

| Scene | Painting |
|---|---|
| graveyard | `the_graveyard.png` |
| forest | `lower_dragonsclaw.png` |
| coast | `vornavian_coast.png` |
| cave | `dark_caverns.png` |
| mountain | `stormpeak.png` |
| snow | `southern_snowfields.png` |

## How the client chooses

1. A room listed in `rooms.json` always uses its own scene.
2. A zone with its own painting in `zones.json` uses that, except indoors when the painting shows the outdoors.
3. Otherwise the client picks a scene type from the creatures' `terrain`, together with what the game says about the room: indoors or out, kind of ground, and climate. A creature that lives in both a graveyard and its crypts gets `graveyard` outside and `tunnels` inside.
4. If that painting is missing, the `until` picture stands in, then the next best scene that has one.

## The files

- `scenes.json`: the scene types. `inside`, `terrain` and `climate` say which rooms suit it; the numbers are the game's own.
- `zone-terrain.json`: the scene types of every zone, the most typical first. To move a zone to another scene, change it here.
- `terrain` in each `creature.json`, and in `creatures.json`: worked out from the creature's zones. Keep the field when editing a creature.

A zone can still have a painting of its own later: add it to `zones.json` and it takes over from the shared scene.
