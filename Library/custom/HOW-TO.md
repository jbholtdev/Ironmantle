# Making sprites for one character

Everything needed to make the Battlefield pictures for a single player character. Follow it from top to bottom.

This folder holds the pictures made on this computer. Git keeps the instructions and `Example` and leaves out every other folder, so your characters stay local. `Example` is a copy of `Library/Characters/warrior/male_1`: use it to see the size, position and style.

## What you need from the player

- The character's name, spelled as in the game.
- What the character looks like: race, sex, build, skin, hair, eyes, clothing, armor, and what they hold in each hand.

If something is missing, use a plain choice that suits the profession and say what you chose. In the game, `LOOK` at the character gives the description.

## What to deliver

A folder `Library/custom/<Name>/`, laid out like `Library/custom/Example/`. Ironmantle uses it for that character automatically. No list or code needs changing.

| File | Needed | What it shows |
| --- | --- | --- |
| `idle.png` | yes | Standing ready, weapon in hand |
| `attack.png` | strongly advised | Lunging or swinging to the right |
| `cast.png` | for casters | Casting, free hand or staff raised, no magic drawn |
| `hurt.png` | optional | Recoiling to the left from a blow |
| `sit.png` | advised | Sitting on the ground |
| `kneel.png` | advised | Down on one knee |
| `prone.png` | advised | Lying on their back, head to the left, feet to the right, eyes open |
| `dead.png` | optional | Lying lifeless, same direction |

File names are lower case. A missing pose is covered: casting uses attack, attacking, sitting and kneeling use idle, and lying down tips the idle picture over.

For smoother movement add numbered frames: `idle_2.png`, `attack_2.png`, `attack_3.png`. Idle frames change every 350 ms. All attack frames together last about half a second.

## Rules for every picture

1. PNG, exactly 768 by 768 pixels, 32-bit with real transparency. No white, black or checkered background.
2. One figure, whole. Nothing is cut off, and nothing touches the edge of the canvas.
3. **Facing right:** head in profile, body in three-quarter view. Creatures stand on the right and face left.
4. **Feet at y = 700**, body centred on x = 384. For sitting, kneeling and lying down, the lowest part of the body is at y = 700.
5. A standing figure reaches from about y = 33 to y = 700. Dwarves, halflings and gnomes fill the same height: show their race by proportions, not by drawing them smaller.
6. The body is the same size in every pose: same head size, same limb thickness.
7. The same person in every pose: face, hair, clothing, colors and equipment do not change, and each item stays in the same hand.
8. Leave these out: ground, shadow, glow, spell effects, blood, stars, webs, text, borders and logos. Ironmantle draws shadows and conditions itself.
9. It must read clearly at 130 pixels tall. Prefer bold shapes to fine detail.

## Style

It should match the other characters. Look at `Library/custom/Example/idle.png` and `Library/Characters/bard/female_1/idle.png` first. If you generate the picture, start from this prompt and fill in the brackets:

> Original tactical RPG character art. A fusion of Nordic saga ink illustration and elegant high fantasy JRPG character design. Bold hand-inked dark outer contours, expressive angular shapes, hard-edged two-tone cel shading, broad planes of rich mineral color, finely tapered inner lines, restrained hand-painted highlights. Strong light from the upper left. Readable silhouette even at 130 px. One full-body figure, fully visible, wide empty margin on all sides, genuine transparent background. Facing RIGHT, head in profile, torso in three-quarter view, believable anatomy, feet planted, hair and cloth blown toward the left. No ground, shadow, glow, magic effects, text or frame. [RACE, SEX, AGE, BUILD, SKIN, HAIR, EYES]. [CLOTHING AND ARMOR]. [RIGHT HAND: ITEM. LEFT HAND: ITEM]. Neutral battle-ready standing pose.

Make `idle` first and get it right. For every other pose, give the finished `idle.png` as the reference image and use:

> Redraw this exact same character in a new pose: [POSE FROM THE TABLE]. Keep the identity, face, hair, clothing, colors, equipment, hands, art style, lighting and body scale identical. Still facing RIGHT. Whole figure visible with a wide empty margin, genuine transparent background, no ground, shadow, effects or text.

Do not copy a character from a film, game or book, or draw a real person.

## Size it and check it

Run these from the Ironmantle folder. The first trims a transparent picture, scales it, puts the feet at y = 700 and saves it in the right place. If that pose already exists, the earlier one is kept as `<pose>.png.old`. Do `idle` first, since the others take their size from it.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Library/custom/sprite.ps1 -Name YourName -Pose idle -From C:\art\idle.png
powershell -NoProfile -ExecutionPolicy Bypass -File Library/custom/sprite.ps1 -Name YourName
```

The second checks every pose and prints `OK` or `FAIL` with the reason. The tool cannot see what is drawn, so also open each picture and confirm:

- It faces right and is the same person as `idle.png`.
- Both hands have the right items, with no extra fingers, limbs or weapons.
- On a dark background there is no pale halo around the outline.

A `NOTE` is a hint, not a failure.

The work is finished when every line says `OK` and those three points hold. Restart Ironmantle to see new pictures. Do not change anything outside `Library/custom/<Name>/`.

## Share it as a pack

Zip the `<Name>` folder. In Ironmantle, open the Battlefield panel's menu (☰), then **My look... > Import a sprite pack...**, choose the zip and check the name. The folders above the pictures do not matter, but the picture names and sizes do.
