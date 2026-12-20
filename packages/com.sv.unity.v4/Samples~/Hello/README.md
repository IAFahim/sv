# Hello sv (Unity)

A hero and a knight take the same hits from a goblin and a dragon. The knight starts with a shield and a fire ward. The Game view shows their live health and shield values. When the hits land, the hero falls to 25 health and the knight spends its shield and stays at 85. The hero then takes a heal and returns to 75 health. The Console prints a snapshot and digest after each action.

```
frame 1: hero health 25, knight health 85 shield 0, hero low health True, digest D0391ABCE50C62DB
frame 2: hero health 75, knight health 85 shield 0, hero low health False, digest 9078B3C66F1DD3FE
```

The state values match the .NET program `samples/Sv.Hello`. The sample's `HelloSv.Run()` test checks these exact digests when there are two consecutive steps. In the built scene, the authored world also steps on the intervening render frames, so its log shows the actual frame numbers and digests for that run.

## Run it

1. Package Manager > **sv Unity Adapter v4** > **Samples** > **Hello sv** > **Import**.
2. Choose **sv > Samples > Build Hello sv** and press **Play**. Watch the starting values, the hits, and the heal. Return to Edit mode and press **Play** again to reset. The builder saves `Hello sv.unity` and the **Hello sv Objects** SubScene beside this sample's files and reopens the main scene on later runs.
3. In Edit mode, open **Hello sv Objects** in the Hierarchy to inspect **Hello sv World**, the two defenders and the two attackers. **Sv World Authoring** runs the `Hello.Sv` pack. Each participant uses **Sv Slot Authoring** to spawn from its template in that world.

You can also add **Hello Sv** to an empty GameObject in a scene of your own. With **Use Baked World** off, the component creates its own world and exposes a **Replay** button. **Seconds Before Hits** and **Seconds Before Healing** set the display timing. The defaults show the hits 1.5 seconds after the world is ready and the heal about 2.75 seconds later.

## Change it without code (for designers)

Everything a designer touches is in `Pack/`:

| File | What you change there |
|---|---|
| `values.sv.json` | the values every character has (Health, MaxHealth, Shield), the damage types (Physical, Fire, Healing), who attacks (Goblin, Dragon) |
| `templates.sv.json` | starting values per character: try the knight's `"Shield":15` |
| `cards.sv.json` | things a character can hold: the fire ward |
| `rules.sv.json` | what happens: the shield soaks damage, the fire ward blocks fire, health stays between 0 and MaxHealth, "low health" starts under 30 % and ends above 40 % |

Try it:

1. Open **Window > sv > Pack Authoring**. Set **Pack folder** to this sample's `Pack` folder and press **Load**.
2. In `templates.sv.json`, change the knight's `"Shield":15` to `"Shield":30`. **Validate**, then **Save**.
3. Set the namespace to `Hello.Sv` and the output folder to this sample's `Generated` folder, press **Regenerate**.
4. Press **Play**. The knight now ends frame 1 with health 100 and shield 0: the shield soaked all 30. The digest changes too, which is how you know two machines disagree.

You never edit C#. The generated code in `Generated/` comes from the four files.

## Words

| Designer word | sv word |
|---|---|
| stat (MaxHealth) | `stat`: changed by cards and modifiers |
| current value (Health, Shield) | `intrinsic`: changed by rules each frame |
| damage type, healing | `channel` |
| who hit you | `kind` |
| a thing a character holds | `card` |
| a character type | `template` |
| "low health" | `event` (with enter and stay limits) |

The rules language is described in the repository README, chapter 3.
