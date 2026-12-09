# Motion and optical filters

These are original GMPDT filters for workflows also found in the
[FireAlpaca SE filter catalog](https://firealpaca.com/fase/filter/).
They are not an implementation of the MFG filter language.

| Menu | What it does |
| --- | --- |
| **Effects → Artistic → Radial Chromatic Aberration** | Moves red and blue channels in opposite directions, leaving green and the original opacity unchanged. The split increases away from the chosen center. Use a negative **Edge offset** to reverse it. |
| **Effects → Blurs → Concentric Blur** | Smears along circular arcs. Set **Center X/Y** separately to position the center of the spin, then set the **Arc angle**. |
| **Effects → Blurs → Radial Streak Blur** | Samples outward along rays from **Center X/Y**. **Length** controls the outward reach and **Edge falloff** concentrates the effect farther from the center. This is separate from the existing **Radial Blur** and **Zoom Blur** filters. |
| **Effects → Comic → Spiral Speed Lines** | Generates curved lines with an open center for the subject. Try it on a transparent layer so you can adjust the line layer independently. Use negative **Twist** for the opposite direction, or zero for straight lines. |

Center coordinates are percentages measured from the top-left. The dialogs
preview the result without changing the layer until you select **Apply**.
Higher blur **Samples** can smooth a wide blur, at the cost of more work.
If you have a selection, the effect is applied only inside it. Use **Undo**
to return to the original pixels after applying.
