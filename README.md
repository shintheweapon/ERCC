# ER Convention Checker

Chinese name: 法环约定检查器（ERCC）.

Checks Elden Ring FLVER models and their normal maps against the conventions measured on the game's own files in
er_conventions, says how sure each result is, and fixes what it can, with backups, in a window or from the command
line. Normal maps are read as DDS files, or as PNG, TGA and TIF source images, through Microsoft's texconv, which is
not included; their checks are in [`docs/CHECKS.md`](docs/CHECKS.md#normal-maps).

## What it checks
Per mesh, for every `.flver` given:
- **tangent direction:** T runs along +V;
- **W rule:** W is +1 or -1 and follows the W rule, on meshes without "_cloth" in the material file name;
- **W on _cloth meshes:** W = -1 on every corner;
- **winding order (front face):** the LOD0 triangles are wound the game's way;
- backface culling and UseBoneWeights, listed for information;
- **NormalW:** 0 when UseBoneWeights is on.

Data the game's own files never have (a face index past the vertex list, a value that isn't a finite number) is left
out of the checks and counted in a Data left out row, and the fixes skip that mesh. A file whose FLVER version is not
one of the game's own (0x2001A and 0x20014) gets a Need User Review row for the whole file, and its fixes ask first.

Each mesh and check gets Pass, Need User Review (unusual, but seen in the game's own files) or Fail (a real
deviation), with a confidence of High, Medium or Low. [`docs/CHECKS.md`](docs/CHECKS.md) gives each check's limits,
the confidence rules and their sources in er_conventions.

## Build
You need the .NET 9 SDK and git.

```
git clone --recurse-submodules <repository URL>
dotnet build -c Release
```

In a clone made without `--recurse-submodules`, run `git submodule update --init` first. SoulsFormatsNEXT, which reads
the FLVER files, is included as a submodule at a fixed commit of a fork, on its branch `ercc/count-guards`. That
commit adds one check to the reader: a count in a file that its data can't hold makes the file unreadable before any
list is sized by it, so a damaged file can't make the reader set aside gigabytes of memory.

The window app and `ercc` take their icon from `assets/icon/app.ico`. It holds 16 to 256 pixel images: 48 pixels and
up are drawn from `app.svg`, and 16, 24 and 32 pixels are drawn pixel by pixel (`app-16.svg`, `app-24.svg`,
`app-32.svg`).

## Use

### The window
Start `ERConventionChecker.exe` (built in `src/Gui/bin`). Drop `.flver` files, normal maps (`.dds`, `.png`, `.tga`,
`.tif`, `.tiff`) or folders anywhere on the window, or use Add files: they are checked as soon as they are added. Folders are
searched the same way as by `ercc` (`.flver` files, and `*_n.dds` maps), and other files in them are left out. A
folder that can't be searched (Windows refuses to open a folder in it) stops the check with a message naming it, and
the files listed before stay listed. A file
of another type dropped or added directly (a `.jpg`, for example) gets a message naming it, and the other files are
checked after the message. FLVER files are listed on the FLVER tab and maps on the Normal maps tab; a check that adds only one kind shows its tab, and the status
line counts both tabs. Check again checks every listed file again, and each map's source image, for example after
editing them in another tool; files that no longer exist are taken off the list. The window uses the Fluent theme of WPF and follows Windows' light or dark mode
unless Settings sets a theme. Its title bar shows the version (set in `src/Directory.Build.props`), which crash logs
name too. At the window's smallest size (820 × 460), while the texconv band shows, the Normal maps list has room only
for its column header in English and for about one row in Chinese, as the buttons above it take more lines. Make the
window larger to see more.
- The FLVER tab lists the results file by file: each file has a header row with its name and its counts by result
  (double-click it, or use Expand all and Collapse all, to show or hide its rows; a single click highlights it, as a
  click on a row does), and the files are shaded by turns. Under
  it, one row per mesh and check: a tick box, the mesh index with the mesh's material name, the check, the result, the
  confidence and the detail. Info rows, rows for the whole file (FLVER version, with no mesh index), files that can't
  be read and files with no meshes have no tick box; a file that
  can't be read says why in the window's language, with the reader's own message on hover, and a file with no meshes
  (only bones) says "no meshes, nothing to check". The Mesh index, Check and Detail columns are as wide as their
  longest text, so nothing is cut, and the list scrolls sideways when they are wider than the window (a click on a
  row and the arrow keys scroll it up or down only); a mesh index or detail also shows in full when the pointer rests
  on it.
- Filters work like Excel's: the funnel in a column header opens a tick list (the tick boxes' column, Check, Result,
  Confidence) or a search (Mesh index, Detail; matched as shown, in the window's language), and Filter files above
  the list searches the file names as shown (with the folder for files listed with the same name). The tick boxes'
  column filters by Selected, Not selected and Can't be selected (on the Normal maps tab, by map); a row ticked or
  unticked while it is on stays in view
  until the list next refreshes (a filter change, Expand all or Collapse all, a file opened or closed). Files without
  a matching row are hidden, "N of M rows shown" counts the rest, and Clear filters turns them all off.
- Above the list, after Filter files and the Remove buttons, the select buttons tick rows by result and confidence,
  among the rows the filters show ([`docs/CHECKS.md`](docs/CHECKS.md#select-buttons)). The row wraps onto more lines
  in a narrow window. Each tab's own buttons (Fix selected; on the Normal maps tab also Pick source image..., Lit
  preview and Save selected as DDS) are on the row above the tick count.
- Files with the same name from different folders are all listed, whether they come in one drop or folder or in
  several, each with its folder after its name, for example `part.flver (<folder>)`. A file's full path shows when
  the pointer rests on its name in its header row, and a source image's when it rests on the Source line.
- Fix selected fixes the ticked rows, in the files they belong to. It first shows what would change, in parts:
  - will be fixed;
  - files at a FLVER version not seen in the game's own files, each fixed only if you tick it there;
  - Inconclusive items, each fixed only if you tick it there;
  - won't be fixed, with the reason.

  Nothing is written until you click Fix. Then each original is backed up to `_backup\<date and time>\` next to it,
  the file is replaced, and its rows show the check after the fix ([`docs/CHECKS.md`](docs/CHECKS.md#fixes)); a
  file that can't be read again right after its fix shows one row saying why.
- A file that hits an unexpected error shows one row, "could not be checked: something went wrong", and a message
  names its crash log; the other files are checked as usual. If a whole check or fix fails unexpectedly, a message
  says so and names the log, and the window stays usable.
- A check runs in the background; the status line and a progress bar show how far it is (the bar runs without an
  end while the files are being found), and Cancel stops it and keeps the list as it was. Cancel stops a check or
  fix after the file in hand, never halfway through a file. A file that has taken over a minute is named in the
  status line: it may be very large or damaged.
- The Normal maps tab lists each map's results as the FLVER tab does, with the same filters and buttons, without the
  mesh index ([`docs/CHECKS.md`](docs/CHECKS.md#normal-maps)). A map is ticked as a whole, by one box on its header;
  its rows have none. A DDS's box covers the source image picked for it. The select buttons tick whole maps (each map
  with a row the button names), and the first column's filter works by map. A map with nothing to fix or save (one
  that couldn't be read or checked) has no box. The maps need texconv, which is not included: until its
  path is set in Settings, a band says so and each map added is listed as "could not be checked: texconv is not set";
  Check again checks them once it is set.
- Remove highlighted files, after the file filter on each tab, takes the files of the highlighted rows and headers
  (clicked, or Ctrl+clicked for more) off that tab's list; nothing on disk changes, and Add files brings a file back. A DDS goes
  with its source; the "Source:" line or rows of a source alone take only the source off, as Remove source does. The
  files left keep their ticks and whether they are open or closed. Remove all files, next to it, takes every file off
  that tab's list at once; nothing on disk changes either.
- Pick source image... names the image a DDS was made from: select a row of the DDS, click it and pick the image, a
  `.png`, `.tga`, `.tif` or `.tiff` file (any other file gets a message, and nothing changes). The image is checked and shown under the DDS (its rows indented under "Source: name"), and Remove source takes it off.
  Picking again replaces it. An image listed on its own, or picked for two DDS files, shows in each place.
- The lit preview shows the selected map lit as the game reads it, in a window of its own beside the main window: lit
  from the top left (the spotlight), next to a raised bump lit the same way, with short notes on how to compare them. A map
  with a layout fix shows two pictures, before and after the fix; a map whose layout check passed says its layout is
  correct and needs no fix; one the check couldn't tell says so. It opens by itself the first time one map is selected,
  then follows the selection; once closed, Lit preview (next to Pick source image...) opens it again. A map changed since
  its check shows as it is, with a note to check it again. To look closer, scroll the mouse wheel over a picture to zoom
  around the pointer (up to 8x), drag to move it, and double-click to see the whole map again; before and after zoom
  together. Maps are read at up to 2048 pixels on the longer side, which is the full size of the game's maps but one 4096-wide strip.
- The Normal maps tab's Fix selected fixes the ticked maps as `ercc fix` does (below). A DDS's tick covers its source
  image, and a tick on an image listed on its own that is also a DDS's source brings the pair in. Before anything is written, one dialog shows every question at once:
  - will be fixed, with what changes;
  - each layout fix, fixed only if you tick it (Tick all ticks them all); for a DDS without a source image, the tick
    is the yes to fixing the DDS by itself;
  - maps that may not be normal maps, each fixed only if you tick it;
  - for a DDS and source image that differ, how they differ, and which to use: the source image, the DDS, or Skip
    (the start);
  - for a 16-bit RGB source image, whether to write it back with a solid Alpha channel added;
  - the DDS warning and the large-map warning, each with "Don't show this again" (saved when you click Fix; Settings
    turns it back on);
  - won't be fixed, with the reason. One image under two ticked DDS files goes with the first; the second waits for
    the next click.

  The dialog is built from the files' rows and headers, without texconv, so it opens at once; a failure only texconv
  can show (a time limit, a failed verify) is listed after the fix. Cancel stops after the map in hand.
- Save selected as DDS saves each ticked image, and the source image of each ticked DDS, beside it as
  `<image name>.dds`, as `ercc to-dds` does (below). Its dialog shows what will be saved; each layout fix, made in the
  new DDS only (the image is never changed), and each image that may not be a normal map, saved only if you tick it;
  the large-map warning with "Don't show this again"; and what won't be saved: a ticked DDS (already a DDS), and an
  image whose DDS an image earlier in the list already names. Each new DDS is then listed and checked, with its image
  as its source; a DDS of that name is backed up and replaced.
- Settings has three tabs:
  - **General:** the language (System, English or 中文) and the theme (System, Light or Dark), both shown at once,
    the memory limit and a note on backups;
  - **FLVER fixes:** what fixes do with the second tangent (the three choices of `--second-tangent`, below);
  - **Normal maps:** the texconv path, with the version texconv reports (or why there is none); the format fixed maps
    are written in; the BC7 encoder; the time limits to read and to write a map; and the two warnings (see
    [Settings](#settings)).

### The command line

```
ercc check <files or folders>... [--json] [--lang en|zh-CN] [--memory-limit 2|4|8|16|32|unlimited]
           [--texconv <path>] [--decode-timeout 1|2|5|10|30|unlimited]
ercc fix <files or folders>... [--select <rule>] [--checks <id,...>] [--confirm-inconclusive] [--confirm-version]
         [--second-tangent always|copy-where-matched|leave] [--dry-run] [--lang en|zh-CN]
         [--memory-limit 2|4|8|16|32|unlimited]
         for maps: [--texconv <path>] [--source <dds> <image>]... [--use-source <dds>]... [--use-dds <dds>]...
         [--dds-only] [--confirm-layout] [--confirm-not-normal] [--accept-alpha] [--dds-format r8g8b8a8|bc7]
         [--bc7-encoder cpu|gpu] [--decode-timeout 1|2|5|10|30|unlimited] [--encode-timeout 5|10|20|30|60|unlimited]
         [--no-dds-warning] [--no-large-map-warning]
ercc to-dds <images or folders>... [--texconv <path>] [--confirm-layout] [--confirm-not-normal]
            [--dds-format r8g8b8a8|bc7] [--bc7-encoder cpu|gpu] [--decode-timeout 1|2|5|10|30|unlimited]
            [--encode-timeout 5|10|20|30|60|unlimited] [--no-large-map-warning] [--dry-run] [--lang en|zh-CN]
            [--memory-limit 2|4|8|16|32|unlimited]
```

- Folders are searched for `.flver` files, including subfolders, except `_backup` folders, where backups go. Every
  file found is checked, also files with the same name in different folders; each of those is named with its folder
  after its name, for example `part.flver (<folder>)`, in the text and in the JSON's `file`. A file named directly is
  checked wherever it is. The same file given twice (named directly and found in its folder, for example) is checked
  once.
- A folder that can't be searched (Windows refuses to open it or a folder in it) stops the run before any file is
  read: one line on standard error, "The folder <name> could not be searched: " and the system's message, which
  names the folder it couldn't open, and the exit code is 2. No crash log is written. The same holds for `fix` and
  `to-dds`.
- A file named directly whose type `check` and `fix` don't take (any file but `.flver`, `.dds`, `.png`, `.tga`, `.tif`
  and `.tiff`) gets one line on standard error, "Not supported: the tool checks .flver files and normal maps in DDS,
  PNG, TGA or TIF format.", the other files are checked, and the exit code is 2. Files of other types in a folder are
  left out without a line.
- `check` also takes normal maps: `*_n.dds` files in the folders, by the same rules, and `.dds`, `.png`, `.tga`,
  `.tif` or `.tiff` files named directly. Each map gets three rows, the layout, the texture format and whether it
  looks like a normal map ([`docs/CHECKS.md`](docs/CHECKS.md#normal-maps)). The maps need texconv, which is not
  included: `--texconv <path>` for one run, or the path saved in Settings. Without it, each map is reported as
  texconv not set, and the exit code is 2. A `--texconv` that names no file stops a run with maps before anything is
  checked; a run with no maps doesn't use texconv, so `--texconv` is then not checked. texconv runs under the same
  memory limit as `ercc`. A decode (reading a
  map) is stopped after the decode time limit: 5 minutes by default (setting `decodeTimeoutMinutes`;
  `--decode-timeout 1|2|5|10|30|unlimited` for one run).
- A file larger than 512 MiB is not read: it is reported as too large (the game's largest part is about 6 MB).
- `ercc` uses at most the memory limit (see [Settings](#settings)); `--memory-limit` sets it for one run, in GB or
  `unlimited`. A file that needs more is reported as needing more memory than the limit, and the other files are
  still checked; a higher limit may let it through.
- A file that has taken over a minute is named on standard error, once: it may be very large or damaged.
- The text is in English or Simplified Chinese: the language given with `--lang`, or else the saved language setting
  (see [Settings](#settings)), which by default follows the system language. `--json` writes JSON with English keys;
  each file has a `kind`, `flver` or `normal_map`; a row for the whole file, and every row of a map, has `mesh` null.
- The exit code of `check` is 0 when every result is Pass, Need User Review or Info, 1 when any is Fail or
  Inconclusive, and 2 when a file can't be read, a file named is of a type it doesn't take, a file hits an unexpected
  error, a folder can't be searched, or an argument is wrong.
- A file that hits an unexpected error is reported as "could not be checked", with the path of its crash log (see
  [Crash logs](#crash-logs)), and the other files are still checked.

`fix` checks each file, then fixes the results that a rule picks
([`docs/CHECKS.md`](docs/CHECKS.md#fixes) says what each fix changes):
- **`--select`** names the rule. The rules are the window's select buttons, written with hyphens: `all`, `failing`
  (the default), `failing-high`, `failing-high-medium` and `low-or-inconclusive`. `all` also fixes results that
  already pass, so it rebuilds their tangents too.
- **`--checks`** keeps only the checks named: `winding`, `tangent`, `w_rule`, `cloth_w` and `normal_w`.
- **Inconclusive results** are skipped unless `--confirm-inconclusive` is given. A Need User Review result is fixed
  like a Fail when the rule picks it.
- **A FLVER version not seen in the game's own files** makes the file refused unless `--confirm-version` is given.
- **Backups:** before a file changes, the new bytes are read back and must hold the fixed file, or nothing is written.
  Then the original is copied to `_backup\<date and time>\` next to it, and the file is replaced so that the original
  or the fixed file is always complete. A file that something else moves, deletes or changes while it is being
  replaced is left as it was found, with the original in the backup folder; a new version saved in the last instant
  is kept beside the file as `<name>.<random>.ercc-old` and named in the report. A file that changed since its check, or is
  read-only, is left alone.
- **`--second-tangent`** says what happens to a vertex's second tangent, which the checks don't read: `always` copies
  the fixed first tangent into it, `copy-where-matched` does so only on meshes where the second tangent matched the
  first tangent, and `leave` never changes it. Without the option the saved setting applies, which is `always`.
- **`--dry-run`** checks and fixes in memory only, and reports what would change; nothing is written. To fix the
  files, run the same command without `--dry-run`.
- **An unexpected error** while a file is fixed leaves it unchanged (or, when it comes after the backup, with the
  original in the backup folder), and the report names its crash log.
- **The exit code** is 2 when an argument is wrong, a folder can't be searched, a file named is of a type it doesn't take, or a file can't be
  read, was refused or failed, or couldn't be checked again after its fix. Otherwise it is 1 when a result after the fix is Fail or Inconclusive (in a dry run, a result before the fix), and otherwise 0.

`fix` also fixes normal maps, found as `check` finds them, after the FLVER files
([`docs/CHECKS.md`](docs/CHECKS.md#normal-map-fixes) says what each fix changes). A folder's `*_n.dds` maps need
texconv: without it each is reported as texconv not set, and the exit code is 2. With `--checks`, FLVER files are taken
only when it names a FLVER check, and maps only when it names `layout` or `dds_format`.
- **Every layout fix asks first:** without `--confirm-layout`, each map's layout fix is listed ("would fix with
  `--confirm-layout`") and nothing is written; one hint follows the summary. The option confirms every layout fix of
  the run. A layout fix left for the confirm isn't an error: the exit code follows the result it leaves. An sRGB DDS is
  relabelled as UNORM with no confirm.
- **A DDS is fixed through its source image,** named with `--source <dds> <image>` (repeatable), or by itself with
  `--dds-only`. Through the source, the image is fixed in place and the DDS is rebuilt from it at the DDS's own size
  and number of levels. Without either, a DDS's layout fix is refused, and the report names both options.
- **A DDS and its source that differ** (their layout readings, or their sizes) are refused, with every difference,
  until a choice is made for that pair: `--use-source <dds>` fixes the image and rebuilds the DDS from it, scaled to
  the DDS's size; `--use-dds <dds>` fixes the DDS by itself and leaves the image as it is.
- **A map that may not be a normal map** is fixed only with `--confirm-not-normal`.
- **Writing an image back:** an RGB image stays RGB, and an RGBA image is written as it was read. A 16-bit RGB image can
  be written back only with a solid alpha channel added, so it is refused unless `--accept-alpha` is given; the
  refusal leaves the image and its DDS unchanged. Grey and palette images are never written. A fixed PNG loses its
  colour profile and text chunks and gains texconv's own (gamma 1.0, 72 dpi, "Software: DirectXTex"); its pixels are
  exact, and the backup keeps the original.
- **The DDS is written** as 32 bpp (`R8G8B8A8_UNORM`, exact, 4 bytes a pixel) by default, or BC7 (1 byte a pixel, the
  game's own format, a little loss each time it is written): `--dds-format r8g8b8a8|bc7` for one run, or the setting
  `fixedMapFormat`. BC7 uses texconv's CPU encoder unless `--bc7-encoder gpu` (or the setting `bc7Encoder`) chooses
  the GPU's. An encode is stopped after the encode time limit: 20 minutes by default (setting `encodeTimeoutMinutes`;
  `--encode-timeout 5|10|20|30|60|unlimited`).
- **Two warnings:** the DDS warning before a DDS is fixed by itself, and the large-map warning before a BC7 write of a
  map with a side over 2,048 pixels, which can take many minutes. Each prints in full once in a run, then one line for
  each later map. `--no-dds-warning` and `--no-large-map-warning` leave them out for one run; the settings
  `warnBeforeDdsReencode` and `warnBeforeLargeBc7` turn them off. Neither removes the need for `--dds-only`. The
  window shows them in its Fix dialog, where "Don't show this again" turns them off.
- **Backups and the replace** are as for FLVER files: each original is copied to `_backup\<date and time>\` next to it,
  the new file is decoded again and verified before anything is replaced, and the file is checked again afterwards.

`to-dds` saves images as DDS files: each image named, and the `*_n.png`, `*_n.tga`, `*_n.tif` and `*_n.tiff` images in
the folders, is saved as `<image name>.dds` beside it, with a full chain of mip levels, in the format `fix` writes.
- A file of that name is backed up and replaced; otherwise the file is created. Two images that would be saved as one
  DDS (`a_n.png` and `a_n.tga`): the second in sorted order is refused.
- An image that reads as a wrong layout is fixed in the DDS only, with `--confirm-layout`; the image itself is never
  written. Without the option it is listed and not saved.
- `--confirm-not-normal`, `--no-large-map-warning` and `--dry-run` work as for `fix`.
- A file named directly that isn't a `.png`, `.tga`, `.tif` or `.tiff` image (a `.dds` or a `.jpg`, for example) gets
  one line on standard error, "Not taken: to-dds saves PNG, TGA or TIF images as DDS.", and the other images go on.
- **The exit code** is 2 when an argument is wrong, a folder can't be searched, a file named isn't an image it takes, or an image can't be read,
  was refused or failed. Otherwise it is 1 when an image waited for `--confirm-layout`, or a new DDS's check is Fail or Inconclusive, and otherwise 0.

## Settings
The window saves the settings, when Settings is closed with OK, in `%APPDATA%\ERConventionChecker\settings.json`
(or in the folder `ERCC_SETTINGS_DIR` names, see [Tests](#tests)). Without that file, or when it can't be read, the defaults apply: the system language, the system theme, no texconv
path, and both warnings on: before a DDS is fixed by itself, and before a BC7 write of a map over 2,048 pixels a
side. The second-tangent choice is saved as `secondTangent` (`always`, `copy-where-matched` or `leave`; `always` by
default), which `ercc fix` reads too.

The normal-map settings, which `ercc` reads too, and which Settings' Normal maps tab sets:
- `fixedMapFormat`: `r8g8b8a8` (the default) or `bc7`, the format a fixed map's DDS is written in;
- `bc7Encoder`: `cpu` (the default) or `gpu`;
- `decodeTimeoutMinutes`: 1, 2, 5 (the default), 10 or 30, or 0 for no limit;
- `encodeTimeoutMinutes`: 5, 10, 20 (the default), 30 or 60, or 0 for no limit;
- `warnBeforeDdsReencode` and `warnBeforeLargeBc7`: the two warnings, both `true` by default.

The memory limit is saved as `memoryLimitGb`: 2, 4, 8, 16 or 32 GB, or 0 for no limit; 2 by default. The window and
`ercc` set it when they start, so one damaged or very large file can't take the computer's memory: a file that needs
more is that file's error, and the other files go on. With no limit, one file may use all of the computer's memory.
A very large normal map may need a higher limit than the default to be fixed: an 8192 × 8192 map fixed DDS-only at
32 bpp needs more than 2 GB, and fits in 4 GB (a test checks it with `ercc`).
When the tool is started with a limit in its environment (`DOTNET_GCHeapHardLimit`), that limit is used instead.
In the window, Settings has a slider for it, with a note giving the computer's memory and the limit in force. A
higher limit, or no limit, applies on OK; a lower one may need the tool to start again, and then Settings says so.

## Crash logs
When something unexpected goes wrong, the window and `ercc` say so briefly and write the details to a crash log in
`%LOCALAPPDATA%\ERConventionChecker\logs\` (or the `logs` folder in the folder `ERCC_SETTINGS_DIR` names, see
[Tests](#tests)):
- one file per incident, named by its date and time (`yyyyMMdd-HHmmss-fff.log`);
- every log is kept; the tool never deletes one;
- a log holds the time, the tool's version, what was being done, the file's name, and the error with its stack
  trace.

The logs stay on your computer; nothing is sent anywhere. You can delete them whenever you like.

## Disk space
The tool deletes neither backups nor crash logs, so both grow with use:
- every fix run adds a `_backup\<date and time>\` folder next to the files it changed, holding a full copy of each
  original;
- every unexpected error adds a crash log, a small text file.

Delete old backup folders once you no longer need the originals, and crash logs whenever you like.

## Tests

```
dotnet test -c Release
```

The tests use meshes built in code and need no game files; the window's tests open it off the screen. Damaged copies of
those meshes (cut short, bytes changed, the header zeroed, huge counts, bad indices and values that aren't finite
numbers) go through the checks, `ercc check`, `ercc fix` and the window's check and Fix selected: each must give a
result or a reason it can't be read, and a fix must leave the file as it was or back up its original. More tests run on
the game's parts: one compares the results with er_conventions' CSV files, and one checks three damaged copies of every
part. They run only when `ERCC_PARTS` names a folder of unpacked parts and `ERCC_CONVENTIONS` names er_conventions'
`docs/er_conventions` folder; `ERCC_REPORT` can name a file that gets every one of their reports from the run. When
`ERCC_SCREENSHOTS` names a folder, a screenshot test saves every tab and dialog there in English and Chinese, and with
`ERCC_PARTS` also the results on the game's parts.

The normal-map tests use maps made from a known height field and a stand-in for texconv. When `ERCC_TEXCONV` names
texconv.exe, more tests run it; with `ERCC_PARTS` and `ERCC_CONVENTIONS` as well, one compares the layout test on
every game normal map with er_conventions' `layout_maps.csv`, and damaged copies of a game map go through texconv
and `ercc fix`. A fix regression fixes every game map that reads as a wrong layout, on copies, and checks that each
reads DirectX afterwards; a sample of maps that pass, corrupted and fixed, must come back bit for bit.

Leak tests run `ercc` (FLVER files and normal maps) and the window's check, Settings and Fix selected on both tabs 20 times over:
afterwards the memory must be given back, every closed window collected, and no file left beside the checked files,
no temporary folder and no texconv still running. The window's tests compare the handles they keep with what WPF
keeps for as many plain windows. Before collecting, they let go of UI Automation's references to the window's elements:
WPF keeps those while a UI Automation client (a screen reader, a testing tool) holds them.

The window's controls are checked for the theme's look: each button, tick box, radio button, slider, drop-down and text
box must draw with the same template as one with no style of the window's own. The tabs of both windows are checked
in pictures of the windows: each tab has an edge, and the chosen tab joins its page. The screenshot capture is checked
to show each Settings tab as it is when the picture is taken. After a theme switch, the main window's title bar must
match a window opened in that theme, and every column header's title must fit beside its filter button, in both
languages.

When `ERCC_SETTINGS_DIR` names a folder, the window and `ercc` keep their settings file (`settings.json`) and crash
logs (`logs\`) there instead of in `%APPDATA%` and `%LOCALAPPDATA%`. Set it to a scratch folder to try a build by hand
without touching your own settings or logs; unset, nothing changes.

Licence: GPL-3 (see [`LICENSE`](LICENSE)). SoulsFormatsNEXT is also GPL-3.
