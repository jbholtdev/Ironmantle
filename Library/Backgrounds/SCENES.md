# Reusable scenes

All 28 shared paintings are complete. They cover 130 hunting zones. Six use existing zone paintings and the other 22 live in `scenes/`.

## Original shared paintings by creature count at launch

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

The [generation prompts](scene-prompts.json) follow the style of the original seven zone paintings.

## Additional paintings

The prompts are the last twelve in [scene-prompts.json](scene-prompts.json), in this order. The Rift is a zone painting; the rest are new shared scenes.

| Scene | Save as (in `Library/Backgrounds/`) | For |
|---|---|---|
| the_rift | `the_rift.png` | The Rift |
| pinewood | `scenes/pinewood.png` | Upper Trollfang, Lysierian Hills, Slope, Emerald Forest, Teorainn Dale |
| castleyard | `scenes/castleyard.png` | The Citadel, Darkstone Castle, Moonsedge and other castles, outdoors |
| snowforest | `scenes/snowforest.png` | Pinefar Forests, Icemule Trail, Hinterwilds |
| farmland | `scenes/farmland.png` | Yander's Farm, Abandoned Farm, Graendlor Pasture, Plains of Vornavis |
| seacave | `scenes/seacave.png` | Sea Caves, Sea Caverns, Coastal Cliffs and Crawling Shore, indoors |
| shipwreck | `scenes/shipwreck.png` | Sailor's Grief |
| icecave | `scenes/icecave.png` | Glacier, Glatoph and Hinterwilds, indoors |
| rockcave | `scenes/rockcave.png` | Wolves' Den, Hidden Vale, Bowels of Thanatoph and other plain caves |
| darkruins | `scenes/darkruins.png` | Old Ta'Faendryl |
| hive | `scenes/hive.png` | The Hive |
| elemental | `scenes/elemental.png` | Elemental Confluence |

The Rift has its own entry in `zones.json`. The shared scenes are registered in `scenes.json` and assigned through zone and creature terrain tags. Sailor's Grief defaults to the wreck. Use `rooms.json` for individual stretches of beach.

## The picture

- One opaque PNG, wide 16:9. The finished paintings show the size to match.
- The ground line is at 84% of the height. The bottom 30% is one flat, level, quiet floor right across the picture, because fighters stand anywhere on it.
- Players stand on the left and creatures on the right. Keep both sides open and put the detail in the upper half.
- No people, creatures, writing, emblems, border or interface.
- Paint a *kind* of place, not a famous one. The same swamp serves every swamp in the game.
- It is often shown small. Check that it still reads at 400 px wide.

A finished shared painting can be replaced by saving a new one under the same name.

## Reused zone paintings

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
