# Creature art library

Each GemStone IV creature folder contains a brief and idle, attack and prone sprites.
Ironmantle's Battlefield panel draws from this folder.

## Making art for a creature

1. Read `creatures/<id>/creature.json`. It is short, and everything needed is in it.
2. Save the picture as `creatures/<id>/idle.png`.
3. Add matching `attack.png` and `prone.png` pictures.
4. On the art computer, run `powershell -NoProfile -ExecutionPolicy Bypass -File check.ps1` to find mistakes and see what is left. (Windows blocks a plain `.\check.ps1` on this PC.)

Do not read `creatures.json` whole: it lists every creature. Search it, or use the same command with `-List`.

## The picture

| | |
|---|---|
| File | PNG with a transparent background |
| Size | 768 x 768 |
| Facing | Left, turned slightly toward the viewer (players stand on the left) |
| Feet | On the line y = 700, centred left to right. Flying creatures: lowest point no lower than y = 640 |
| Fill | As large as fits above that line, with at least 20 px clear at the sides and top, **whatever the creature's real size** |
| Leave out | Ground, shadow, background, text, border, health bar, spell effects around it |

The viewer scales by `height_ft` and `size`, so a rat and a giant are both drawn large.

Use one style throughout: painted fantasy, clear outline, light from the upper left, readable when shrunk to
130 px tall. Settle the style on five or six very different creatures before doing many.

### Optional poses

Use the same canvas and ground line for `attack.png`, `prone.png` and optional `hurt.png`.
Prone means knocked down and alive. Keep the same creature facing left, with the lowest
part of its body on y = 700. Return to idle when it stands. Remove the sprite on death.

## What the brief says

| Field | Meaning |
|---|---|
| `look` | The game's own description. Follow it over everything else. Empty for some; go by name, family and body |
| `look_from` | `Lich`, `wiki`, or null when there is no description |
| `family`, `body` | Kind of creature and its build. `body_is_a_guess` marks builds the sources do not give |
| `size`, `height_ft` | Real size; null when unknown |
| `undead`, `see_through` | See-through ones are ghostly: draw them partly transparent |
| `boss` | `boss`, `miniboss` or `pack`, if it is one |
| `carries` | Things seen on it, such as weapons and armour. Some entries are only injuries, such as a bruised eye: skip those |
| `zones` | Where it lives |

For all eight gnolls, follow the [revised art prompts](prompts-creature-review.json) for anatomy even when the brief compares them to dwarves or gnomes. Keep the spotted hyena's broad muzzle, rounded ears, bristling mane and high shoulders visible under each role's gear.

## Covering many at once

A picture for a whole family goes in `families/<family>.png`, for example `families/Troll.png`, spelled as in the brief.
The client checks `creatures/<id>/idle.png`, then any available family picture. Unknown names and entries without art use the same [hooded ghost](default.png).

## Matching creatures in the game

`name` is the full name without its article. The game may put a word in front ("a glittering barghest"), so match the
end of the name. `noun` alone is not enough: many creatures share one.

Battlefield uses a specific picture first, including for a seasoned or battle-scarred foe.
For bandits it recognises the ten names in `BanditPatrol.lic` and the races in Lich's `gameobj-data.xml`.
Halflings, half-elves and half-krolvin share pictures by race. Other bandits share the thief,
brigand or original bandit picture by job.

Grimswarm keep their own pictures even when their job is also a bandit name. When the exact
job is missing, Battlefield looks for a caster, archer or fighter of the same race, then a
skirmisher of that race, then the general Grimswarm picture.

## Files

- `creatures.json`: short index of all creatures
- `default.png` is the single fallback sprite for unknown creatures.
- [Revised creature prompts](prompts-creature-review.json) list the new pose sets and the rows used from each sheet.
- `gallery.html`, `gallery-data.js` and `check.ps1` show and check what is done. They are kept on the art computer and are not in the repository.

## Sources

Creature data comes from the files Lich ships (`lib/gemstone/creatures`), which follow the GemStone IV wiki. Missing
descriptions were looked up on the wiki. The descriptions are Simutronics' text.
