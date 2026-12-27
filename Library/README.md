# Ironmantle combat art

Ironmantle reads these files for its Battlefield panel (Panels > Combat > Battlefield).

## Assets

- [Characters](Characters/characters.json) lists three male and three female designs for each of the [ten playable professions](https://gswiki.play.net/Category:Professions). Resolve each path relative to Characters and append `/idle.png` or `/attack.png`. Players face right.
- [Creatures](Creatures/README.md) face left. All entries have idle, attack and prone poses inside `Creatures/creatures/<id>/`. Unknown creatures use [one ghost](Creatures/default.png). A knocked-down creature stays visible until it gets up or dies. Remove it on death. The [level 11–22 prompts](Creatures/prompts-levels-11-22.json) and [remaining creature prompts](Creatures/prompts-remaining.json) cover the later batches. In the final batch, each row shows one creature in idle, attack and prone poses from left to right.
- Each pose uses a transparent 768 by 768 PNG anchored at (384, 700). Flying creatures hover at y = 640 and fall to y = 700 when prone. Play idle, briefly switch to attack, then return to idle. A spellcaster can use the attack pose for casting.
- [Backgrounds](Backgrounds/zones.json) maps exact zone names to wide paintings. Place the ground line at 84% of the stage height. These are original interpretations of the zones in the creature briefs. Every other zone shares one of 28 [scene types](Backgrounds/SCENES.md). The [Glatoph description](https://gswiki.play.net/Glatoph) informed the glacier and steel doors.
- [Spells](Spells/spells.json) lists 307 named entries with 306 numbered sheets. `arcane.png` is used for any spell without its own sheet. Heal and Harm share 1101. Preserve both name and number to determine who receives the effect.

The built-in image generator produced the original artwork from the [initial prompts](prompts.json) and [level 1–10 creature prompts](Creatures/prompts-levels-1-10.json). Each attack and prone sheet uses its idle sheet as reference. The bard and paladin idle sheets include a second pass for transparency. Character sheets use male variants 1 through 3 across the top and female variants 1 through 3 below. Creature sheets follow the order in the prompts.

## Weapon flares and combat abilities

[Flares/triggers.json](Flares/triggers.json) maps combat messages to 100 flare sheets and 43 ability sheets in `Flares/`. These animations play over an actor without starting another swing or cast. Flare frames last 32 ms and ability frames last 55 ms. The messages follow Lich's `lib/gemstone/combat/defs/flares.rb`, `scripts/flare_patterns.rb` and the start messages in `data/effect-list.xml`.

Each rule names its PNG without the extension. Use `target` for the victim, `source` for the wielder or `me` for the player. Each pattern needs at least one literal word in `hints` to pass the fast text filter. Holy Fire uses the named damage line when present. Rusalkan armor can knock down several enemies with one wave.

The [combat ability prompts](prompts-combat-abilities.json) list the painted layers for all 43 `proc` sheets. Each file uses the ability number from the trigger list. For example, [Griffin's Voice](Flares/proc9628.png) combines a spectral griffin with a shock wave.

## Spell-specific effects

The [spell and flare prompts](prompts-spell-effects.json) describe the painted animations and list the layers used for each spell number. Xazkruvrixis and death flares share the black-and-green skull. The Rusalkan wave travels left to right as it crests and breaks.

The [weapon flare prompts](prompts-weapon-flares.json) cover the other 98 flare sheets. Starsong uses [Vethinye](Flares/flarevethinye.png) for every weapon that produces the resonating song and star-sparked pressure message.

The optional `scale` in [spells.json](Spells/spells.json) multiplies the displayed width and height around the target. It defaults to 1. The sheet dimensions stay the same.

Ironmantle knows exactly which spell was cast, so any spell can have its own animation. Save it as `Spells/<id>.png`, for example `Spells/908.png` for Major Fire. Nothing else needs changing: a spell without its own file uses `Spells/arcane.png`. The `effect` in [spells.json](Spells/spells.json) only names its kind.

- **Brief:** read `Spells/briefs/<id>.json`. `messaging` is the text the game shows for the spell, so follow it first for colour, shape and what happens. `description` says what the spell does, `type` who it lands on. Some briefs have no messaging or description: use the name, circle and `effect`.
- **Format:** a 1024 by 1024 transparent PNG holding 16 frames of 256 by 256, four across and four down, read row by row at 55 ms each (0.9 seconds in all). Start small, peak around frames 5 to 9, and fade to nothing by frame 16. It plays once.
- **Placement:** each frame is centred on the body of whoever the spell lands on, and drawn about as wide as they are tall. Attack spells land on the target, the rest on the person helped. Do not draw the caster, the target or the ground. Keep the middle partly see-through so the creature still shows.
- **Several forms:** where the messaging differs by deity, element or version, draw the most general one. One file per spell.
- **Order:** attack spells first, since those are seen most.

`Spells/bind.png` and `Spells/vines.png` are also held on a creature for as long as it is bound or rooted, using frame 9 as a still. Keep frame 9 readable by itself.

## Poses the client uses

`idle.png` is required. `attack.png`, `prone.png`, `cast.png`, `hurt.png`, `sit.png`, `kneel.png` and `dead.png` are used when they exist, for characters and creatures alike. For smoother movement add frames as `attack_2.png`, `attack_3.png` and so on; idle frames change every 350 ms, attack frames share about half a second. Without `prone.png` the client tips the standing picture over, which is what characters do now. The client draws stun stars, webs and similar signs itself, so leave those out of the art.

**A character's own pictures:** a folder named after a character, `custom/<Name>/`, is used for that character automatically, instead of the look picked in the client. It needs at least `idle.png`: a 768 by 768 transparent PNG, facing right, feet at y = 700. [HOW-TO.md](custom/HOW-TO.md) has the full rules, prompts and a sizing tool, and [Example](custom/Example) shows a finished folder. Git leaves out every other folder in `custom`.

## Scenes for particular rooms

`Backgrounds/rooms.json` gives single rooms their own background and extras. It starts empty. An entry looks like this:

```json
[
  {
    "room": "Tykel's Arms",
    "file": "rooms/tykels_arms.png",
    "sprites": [
      { "art": "Rooms/barkeep", "x": 0.7, "height": 1 }
    ]
  }
]
```

- `room`: part of the room's title, or the room's number in quotes. The longest match wins.
- `file`: a picture in `Backgrounds`, like the zone paintings. Leave it out to keep the background that was showing.
- `sprites`: optional extras drawn behind the player. `art` is a picture or a folder of poses, counted from `Library`. `x` runs from 0 (left edge) to 1 (right edge). `height` 1 is as tall as a player. Several idle frames (`idle.png`, `idle_2.png`) make it move.

A room scene appears on entering the room. Zone paintings change only when a fight starts.

## Spell references

Names, numbers, circles and types come from the [GemStone IV Wiki spell circles](https://gswiki.play.net/Spell_circle). The effect choices are visual interpretations. Unannounced slots and unreleased circles are excluded.

- [Minor Spiritual](https://gswiki.play.net/Minor_Spiritual)
- [Major Spiritual](https://gswiki.play.net/Major_Spiritual)
- [Cleric Base](https://gswiki.play.net/Cleric_Base)
- [Minor Elemental](https://gswiki.play.net/Minor_Elemental)
- [Major Elemental](https://gswiki.play.net/Major_Elemental)
- [Ranger Base](https://gswiki.play.net/Ranger_Base)
- [Sorcerer Base](https://gswiki.play.net/Sorcerer_Base)
- [Wizard Base](https://gswiki.play.net/Wizard_Base)
- [Bard Base](https://gswiki.play.net/Bard_Base)
- [Empath Base](https://gswiki.play.net/Empath_Base)
- [Minor Mental](https://gswiki.play.net/Minor_Mental)
- [Paladin Base](https://gswiki.play.net/Paladin_Base)
- [Arcane](https://gswiki.play.net/Arcane)
