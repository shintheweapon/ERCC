# The checks

Every FLVER check looks at one mesh at a time and gives one result (normal maps are checked as a whole: see
[Normal maps](#normal-maps)): Pass, Need User Review (unusual, but seen in the game's
own files), Fail (a real deviation), Inconclusive (nothing could be counted) or Info (a value with no right or
wrong). The conventions, and how widely they hold on the game's own files, are in
er_conventions' table of conventions. The code is in `src/Core/Checks`.

## Which triangles are counted
- **Tangent direction, the W rule and W on _cloth meshes** use the corners of the first face set of the most
  detailed level of detail (LOD0), without the motion-blur copies, as er_conventions' dumper does.
- **Winding order (front face)** counts every such face set.
- **Skipped by the tangent direction, W rule and W on _cloth meshes checks:** a triangle with a repeated corner or
  no UV area, and a corner whose tangent or normal has no length.
- **Skipped by the winding order (front face) check:** a triangle with a repeated corner, no area, or normals that
  cancel out.
- **Left out** before any check (`MeshGuard` in `src/Core/Flver`), as data the game's own files never have:
  - a face set with an index below 0 or at or past the vertex count: none of its triangles is counted, and when it is
    the face set the frame checks use, they have nothing to count;
  - a triangle on a vertex with a value that isn't a finite number (NaN or infinity) in its first position, normal,
    tangent or UV.

  A mesh with anything left out gets a Data left out row (Info) with the counts, and the fixes skip it. Shares and
  cosines are computed from the triangles left in, and a mesh with none left gives Inconclusive.

## Checks and thresholds
Results are listed mesh by mesh. For each mesh, the Data left out row comes first when there is one, then the rows of
this table, in the order of er_conventions' table of conventions. A result between the Pass limit and the Fail limit
is Need User Review.

| Check | Passes when | Fails when | Source in er_conventions |
| --- | --- | --- | --- |
| Tangent direction | the median cosine between T and +V (in the surface plane) is at least 0.9 (an angle of at most 25.8°) | the median cosine is under 0.5 (over 60°) | `checks/frame_checks.py` (`v_cos`); the median on each of the game's own parts is at least 0.92 |
| W rule | every W is exactly +1 or −1, and W = −sign(N · (dp/du × dp/dv)) on at least 95% of corners | a W is not +1 or −1, or W follows the rule on under 50% of corners | `checks/frame_checks.py` (`w_rule`) |
| W on _cloth meshes | W = −1 on at least 95% of corners | W = −1 on under 50% of corners | the table's "W on _cloth meshes" row |
| Winding order (front face) | at least 95% of the counted triangles have (p1 − p0) × (p2 − p0) against the sum of their corner normals | under 50% of them do | `checks/winding.py` (`triangle_winding`); the share is `CLOTH_RULE_SHARE` in `checks/frame_survey.py` |
| Backface culling, UseBoneWeights | Info only | | |
| NormalW | NormalW is 0 on at least 95% of the vertices of a mesh with UseBoneWeights on; a mesh that doesn't store NormalW (its normal stored as three values, or not at all) gets an Info row | NormalW is 0 on under 50% of them | `checks/winding.py` (`vertex_fields`) |

Two more rows come from the tool's guard rails, not from er_conventions' table:
- **FLVER version**, one row for the whole file, listed first: Need User Review (High confidence) when the version is
  not one of the two in the game's own part files, 0x2001A and 0x20014. The checks still run, and fixes ask first. The
  row has no mesh index and can't be ticked.
- **Data left out**, Info, first in a mesh's rows when its data was left out
  ([Which triangles are counted](#which-triangles-are-counted)).

**The Fail limits are the tool's own**, not er_conventions': the midpoint between following the convention (a share
or cosine of 1) and the deviation the check looks for (0). On the game's own parts, every result under a Pass limit
is at 0.66 or more, except one _cloth mesh at 0, so near-misses there are Need User Review and not Fail.

A mesh is a _cloth mesh when its material file name contains "_cloth" (any case). The W rule applies to the other
meshes.

## Confidence
Each Pass, Need User Review or Fail gets the lowest of three levels:
- **How reliable the check is:** High for tangent direction, W rule, winding order (front face) and NormalW. Medium
  for W on _cloth meshes, because some of the game's own _cloth meshes follow the W rule instead.
- **How many items were counted:** under 30 gives Low, 30 to 299 gives Medium, and 300 or more puts no cap. These are
  `SMALL_MESH` and `LARGE_MESH` in er_conventions' `checks/frame_survey.py`.
- **How far the result is from its limit:** the Pass limit (95%, or a cosine of 0.9) for Pass and Need User Review,
  the Fail limit (50%, or 0.5) for Fail:
  - for a share, under 1 percentage point from the limit gives Low, 1 to 4 points gives Medium, and 4 or more puts no
    cap;
  - for the tangent median cosine, under 0.02 from the limit gives Low, 0.02 to 0.05 gives Medium, and 0.05 or more
    puts no cap.

Inconclusive and Info results have no confidence.

## Normal maps
`ercc check` checks normal maps too: `*_n.dds` files in the folders it is given, and `.dds`, `.png`, `.tga`, `.tif`
or `.tiff` files named directly. texconv (not included) decodes each map's top level; the checks read the stored
values, 8 or 16 bits per channel, as numbers from 0 to 1. The code is in `src/Core/Maps`. Each map gets three rows,
with no mesh index:

| Check | Result |
| --- | --- |
| Normal-map layout | Pass when the map reads as DirectX (red along +U, green along +V). Another layout read strongly is Fail, at most Medium; read weakly, Need User Review, Low. Inconclusive when the map is too flat to test, or when red and green change together so the two pairings can't be told apart. |
| Texture format | Info naming a DDS's format, or an image's file type and bits per channel. Fail, at most Medium, for a DDS stored as sRGB: the game likely reads it through a gamma curve, which bends the normals (not verified in game). Inconclusive for a signed format, which isn't supported; the other two rows aren't given. |
| Looks like a normal map | Need User Review, Low, when the map is tilted enough to tell (a mean tilt of 0.05 or more, about 2.9°) and red and green change together (a correlation of 0.6 or more, or one of them doesn't vary), as in a colour map or a mask. Pass otherwise. |

**The layout test** is a port of er_conventions' `checks/layout.py`. For a height field, the partial derivative of
red along V equals that of green along U in the DirectX layout. The test compares two pairings over the pixels with
the most detail: the DirectX pairing (red along V with green along U) and the swapped pairing (red along U with green
along V). The stronger correlation wins, and its sign says whether green runs along +V or is inverted. The whole map
gives the reading, and tiles of 256 x 256 pixels are tested the same way; a tile whose two channels are both nearly
flat (standard deviation under 0.03), or that is under 2 pixels across, is skipped.

A reading other than DirectX is strong when the margin between the two pairings' correlations (as sizes) is at
least 0.10 and at least 90% of the tested tiles agree with the whole map. Some of the game's own maps read strongly
as another layout, so a Fail here is worth a look in game before a fix.

**Layout confidence** is the lowest of three caps, set on the game's own maps:
- **Tiles tested:** under 2 gives Low, 2 to 7 gives Medium.
- **The margin:** under 0.05 gives Low, 0.05 to under 0.10 gives Medium.
- **Tiles agreeing with the whole map:** under 75% gives Low, 75% to under 90% gives Medium.

A Fail is capped at Medium.

The fixes for these rows are under [Normal-map fixes](#normal-map-fixes).

## Select buttons
In the window, each tab has these buttons for its own list. Each button replaces the ticks with the rows it names,
among the rows the filters show; rows the filters hide keep their ticks, and the tick count says how many of them are
ticked. Info rows and rows for the whole file are never ticked. On the Normal maps tab a map is ticked as a whole (one
box on its header), so each button ticks every map shown that has a row it names, and unticks the other maps shown.

| Button | Ticks |
| --- | --- |
| Select all | every Pass, Need User Review, Fail and Inconclusive row |
| Select failing | every Fail |
| Select failing (high confidence) | each Fail with High confidence |
| Select failing (high and medium confidence) | each Fail with High or Medium confidence |
| Select low confidence or inconclusive | each Fail with Low confidence, and every Inconclusive row |
| Clear selection | no row |

The rules are `Selection.Rules` in `src/Core/Checks/Selection.cs`. `ercc fix --select` uses the same rules, written
with hyphens (`failing-high` for "Select failing (high confidence)"); Clear selection has no rule there. A normal map's
layout read weakly is Need User Review, which only `all` ticks, so `ercc fix` fixes it only with `--select all`.

## Fixes
`ercc fix` fixes the results a rule picks, and the window's Fix selected the rows ticked (on the Normal maps tab, the
rows of each ticked map). Each fixable check has one
fix (`src/Core/Fixes`), and on each mesh they run in this order:

| Fix | What it changes |
| --- | --- |
| Winding order (front face) | when the triangles the check counts mostly point with the normals, it swaps every triangle's second and third index in every face set of the mesh; when as many point each way, or none is counted, it changes nothing; a triangle strip in a mesh that needs this makes the mesh not fixable |
| Tangent direction | each vertex's tangent becomes +V: the angle-weighted sum of the in-plane +V of the vertex's corners, made orthogonal to the normal and of unit length; W comes from the W rule, or is −1 on a _cloth mesh. A vertex in no counted triangle keeps its tangent |
| W rule | each vertex's W becomes the W rule's majority over its corners, counted one each as the check counts them, so the check's share can't fall |
| W on _cloth meshes | W becomes −1 on every vertex |
| NormalW | NormalW becomes 0 on every vertex of a mesh with UseBoneWeights on |

The tangent and W fixes count the same corners as their checks
([Which triangles are counted](#which-triangles-are-counted)). The winding fix judges the mesh by the check's count
and reverses all its face sets together, lower levels of detail and motion blur included. A mesh with data left out of its checks is not fixable ("the mesh
has data left out of the checks"); the file's other meshes are fixed as chosen. A file at a FLVER version not seen in
the game's own files is fixed only when confirmed: `--confirm-version` for `ercc fix`, or its tick in the window's
dialog; otherwise it is refused before anything is written.

**The second tangent.** Some meshes store a second tangent per vertex, which the checks don't read. In most of the
game's meshes that store one, it is a copy of the first. `--second-tangent` chooses what happens to it:
- `always` (the default): wherever a fix changes the first tangent, the second becomes the same, or takes the same W
  for the W fixes;
- `copy-where-matched`: the same, but only on meshes where the second tangent matched the first tangent before the
  fix, which is when the median cosine between the two is at least 0.99;
- `leave`: the second tangent never changes.

With `always`, a second tangent that differs from the first is overwritten; what such a second tangent is for is not
known.

**Backups and the replace.** For each file:
1. A file whose bytes are not the ones its check read (compared by SHA-256), a read-only file, a file over 512 MiB, a
   file that can't be read, and a file at a FLVER version not seen in the game's own files that wasn't confirmed are
   left alone.
2. When no chosen fix changes anything, nothing is written. Otherwise the new bytes are read back in memory: they must
   read with the same meshes, vertex counts, face sets and face indices as the fixed file, and write back to the same
   bytes, or the file is left alone ("the fixed file didn't read back the same").
3. The original is copied to `_backup\<yyyyMMdd-HHmmss>\` next to the file, named by the time the run started
   (`-2`, `-3` and so on when that folder exists already), and the copy is compared byte for byte.
4. The new file is written next to the original as `<name>.<random>.ercc-tmp` and read back. The file is read once
   more: if something else moved, deleted or saved a new version of it since the backup copy, it is left as it is,
   nothing is written, and the report says so (as below). Windows' ReplaceFile
   then puts the new file in place and keeps the original as `<name>.<random>.ercc-old` until the new file has been read back;
   then the old file is deleted, tried up to three times a tenth of a second apart, since another program (a virus
   scan, for example) can hold a file that was just renamed. Whichever step fails, the original is put back under its
   own name, with the backup copied back as the last resort. The one exception is a file that something else moved,
   deleted or changed after the backup copy, so that ReplaceFile failed: it is left as it was found, nothing is
   written, and the report says so ("the file was moved or deleted during the fix", "the file changed during the
   fix"); the original stays in the backup folder. A new version saved in the instant between that last read and
   ReplaceFile is kept as the `.ercc-old` file, never deleted, and the report names it ("set aside").
5. The file is checked again. When it can't be read again (another program holds it, or it is gone), the fix still
   stands and the report says the file could not be checked again, with the reason: the window shows it as can't be
   read, and `ercc` prints "after the fix: the file could not be checked again" and exits with 2.

Temp and old files that an earlier run left are reported and never deleted.

**The face count.** The file header holds a count of the faces outside motion-blur face sets. SoulsFormatsNEXT, which
writes the file, counts every face there, so the fix sets it by the game's rule. A game part written with no fix then
comes back byte for byte, except where two materials' GX lists share their last bytes in the game's file: such lists
are written in full, with the same content.

## Normal-map fixes
`ercc fix` fixes a map's layout and an sRGB format (`src/Core/Maps`); `ercc to-dds` saves an image as a DDS, fixing its
layout in the DDS. The Looks like a normal map row has no fix of its own: when it isn't Pass, every fix of that map
asks first (`--confirm-not-normal`).

| Row | Fix |
| --- | --- |
| Normal-map layout, green inverted | green becomes 65,535 minus green, at 16 bits per channel |
| Normal-map layout, red and green swapped | red and green are exchanged |
| Normal-map layout, red and green swapped and inverted | green is inverted, then red and green are exchanged: this undoes a quarter turn of the normals |
| Texture format, sRGB | the DDS's format number is changed to its UNORM counterpart; no pixel changes |

A Pass, Inconclusive or Info row has no fix. A map turned by half a turn (both channels inverted) reads as DirectX before
and after, so no fix is offered for it; in the window, the lit preview shows it: its raised details look dented, lit the
other way round from the bump beside it.

**Every layout fix asks first** (`--confirm-layout`, once for the run), whatever its confidence: some of the game's own
maps read strongly as another layout, so a wrong reading isn't proof of a wrong map.

**In the window**, the Normal maps tab's Fix selected asks every question of one click in one dialog: a tick for each
layout fix (for a DDS without a source image, the tick is the yes to fixing it by itself, as `--dds-only` is), a tick
for each map that may not be a normal map, the choice for each pair that differs, and a tick for each 16-bit RGB source
image. A layout fix left unticked is left out, and the map's other fixes still go, as in `ercc`. The dialog is built
before any texconv call from a forecast of the fix runner (`MapFixForecast`), which follows its steps and refusals; a
source image whose header gives no size counts as one that may differ, so the choice is asked. The tab's Save selected
as DDS asks the same way for `ercc to-dds`'s two yeses, the layout fix and an image that may not be a normal map
(`MapToDds.Needs`); two images that name one DDS save the earlier one in the list (`ercc to-dds`: the earlier in sorted
order).

**A DDS and its source image.** A DDS is fixed through its source image (the image is fixed, then the DDS is rebuilt
from it with the DDS's own size and number of levels), or by itself. When the two differ, in their layout readings
(their detail keys) or their sizes, nothing is written for the pair until one is chosen. Through the source, an image
of another size is scaled by texconv to the DDS's size.

**Writing an image back**, by the image's own header: RGB stays RGB (texconv's `B8G8R8X8_UNORM`), RGBA keeps the format
it was read as, and 16-bit RGB gains a solid alpha channel only when accepted (`--accept-alpha`), since texconv has no
16-bit format without one. Grey and palette images are never written.

**Making and verifying the new file.** The fix is made in a temporary folder:
1. Every level of the DDS is decoded to 16 bits per channel, the layout is undone on each, and the levels are written
   again: at 32 bpp by the tool itself, or as BC7 by texconv. A DDS rebuilt from its source image, or saved from an
   image, gets a chain of levels that texconv makes from the image (scaled to the DDS's size when the two differ). For
   a DDS saved from an image, the chain's top level must equal the image's own values in every channel.
2. The new file is decoded again and compared with the intended values: exactly at 32 bpp and for images; for BC7,
   within a mean error of 3.5 and a 99th percentile of 40 (out of 255) at the top level, and 9 and 86 at the smaller
   levels, over all four channels.
3. Its top level must read as DirectX, or as the same Inconclusive reading as the file it was made from (a tie, or
   too flat to test), and never as another layout.

Only then is the original backed up and replaced, as for FLVER files ([Backups and the replace](#fixes)), or the new
DDS created beside its image, and the map checked again. A file that fails any step is left as it was, with the reason.

## Numbers
The checks read the stored 32-bit floats exactly and compute in double precision. A normal map's values are decoded to 16 bits per channel (an 8-bit value v as v x 257, exactly v / 255 once divided by 65,535) and computed in double precision. A fixed map written at 32 bpp stores each 16-bit value v as round(v / 257), so an 8-bit map comes back exactly.
