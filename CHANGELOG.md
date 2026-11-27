# Changelog

## Unreleased

- The README says running ERCC needs the .NET 9 Desktop Runtime (x64), with a link to Microsoft's download page.
- The README is in Simplified Chinese (`README.md`), with the English in `README.en.md`; each links to the other.
- README: a short page for users (what ERCC checks and corrects, the table of conventions, how to use it), linking
  to ER-Conventions; the rest moved word for word to `docs/DETAILS.md`. README, DETAILS and CHECKS use the
  conventions' terms, with − and ×.
- A failed write no longer deletes a file another program made under the same temporary name in the instant before
  the write (the settings save, a new DDS, and the swap every fix uses). A half-written temporary file is still
  removed.

- A folder whose search hits a subfolder that can't be opened (access denied, or likely one removed during the
  search) stops the run with a plain message naming the folder: "The folder <name> could not be searched: <the
  system's message>". `ercc` exits with 2 and writes no crash log; the window keeps what was listed. Before, it was
  reported as an unexpected error, with a crash log.

- Settings are saved through a temporary file of their own each time, written to disk before it replaces the settings
  file, and removed if the save fails. Another program holding the old temporary name (`settings.json.tmp`) no longer
  stops the save.

- An unexpected error around a check (a first check, a drop, Open files, Check again, Pick source image...) is now
  shown and logged like any other. Before, it could be lost, with no message and the status line left as it was.

- A `--texconv` that names no file stops `ercc check` and `ercc fix` only when the run has maps. A run with FLVER
  files only doesn't use texconv and now goes ahead. Before, it stopped with exit code 2 before checking anything.

- A texconv run that takes too long and that Windows won't let `ercc` or the window stop at once is still reported as
  "texconv took over 5 minutes", and is ended when its run closes. Before, the refused stop was likely reported as
  "something went wrong" with a crash log (not seen on a real run; a test makes the stop fail).

- A TIF that stores its bits per sample as 32-bit values (a list of LONGs) is read right. Before, the list's offset
  was read as the bits, so the image was refused as an image kind the fixes don't write.

- When a DDS's source image can't be used (missing, changed since its check, too large, or read-only where the fix
  would write it), the DDS is reported too: "its source image can't be used", with the image's name, beside the
  image's own line. It is counted as not fixed, in `ercc` and in the window's message. Before, only the image was
  reported.

- A read-only source image no longer stops a DDS fix that doesn't write it: using the DDS, or a source that needs no
  fix of its own. A read-only source that needs fixing is still left alone and reported as read-only.

- The winding fix decides once per mesh, by the triangles its check counts: when they mostly point with the normals,
  every face set of the mesh is reversed, lower levels of detail and motion blur included; otherwise none is. A face
  set with as many triangles each way, or none to count, now goes with the rest. Before, each face set was judged on
  its own, so such a set stayed as it was beside reversed ones, and a correctly wound mesh could have a lower set
  reversed. When as many counted triangles point each way, or none is counted, the fix says "nothing reversed".

- A file that can't be opened (another program holds it, or there is no access) is reported as "the file could not be
  opened" (`read_error_kind` `cant_open` in the JSON), for FLVER files and normal maps, and in the check right after
  a fix. Before, it was called "not a FLVER2 file" or "not an image texconv can read", and right after a fix,
  unreadable.

- A mesh that doesn't store NormalW (its normal stored as three values, or not at all) gets an Info row, "NormalW is
  not stored". Before, it was checked as if every vertex's NormalW were 0, so with UseBoneWeights on it passed.

- Just before a fix replaces a file, the file is read once more: a new version another program saved since the backup
  copy is left as it is and reported as "the file changed during the fix". A version saved in the last instant
  before the replace is kept beside the file as `.ercc-old` and named in `ercc`'s report ("set aside") and in a
  message in the window; before, it was set aside without a word until the next run.

- When a fixed file can't be read again right after its fix, the report says so: `ercc` prints "after the fix: the
  file could not be checked again" with the reason and exits with 2, and the window shows the file as can't be read.
  Before, `ercc` printed the results from before the fix (for a map, all zero), and the window kept the old rows, so
  the next Fix was refused as changed.

- A file that something else moves, deletes or changes while a fix replaces it is left as it was found, and its
  report says so: "the file was moved or deleted during the fix" or "the file changed during the fix". Before, the
  original was copied back from the backup, so a deleted file came back and another program's new version was lost.

- Files with the same name in different folders are all checked when they come in one drop, one folder or one
  `ercc` run; before, only the first in sorted order was, also for files named directly. `ercc` names each of them
  with its folder after its name, as the window does, in its text and in the JSON's `file`. The same file given twice
  is still checked once.
- In both tabs, a file's full path shows when the pointer rests on its name in its header row, and on the Normal
  maps tab a source image's full path when it rests on the Source line.
- The Detail column and `ercc`'s report say angles in degrees with the cosine in brackets, and explain the
  W, NormalW, layout and tilt figures in plainer words; the JSON keeps its numbers, and its detail text takes the new
  English wording.
- In Chinese, the window's title shows the app's Chinese name, 法环约定检查器（ERCC）.
- In Chinese, the normal-map layout is called 法线贴图格式 (was 法线贴图布局), as in the conventions' Chinese table.
- The lit preview's zoom note is under the pictures, centred, where the zooming happens; it was the last note at the
  bottom.
- The lit preview's light mark is a spotlight at the top left with its rays towards the bottom right, in
  place of the sun and arrow.
- The window app and `ercc` have an icon: "ER" over "CC" in white on red, drawn pixel by pixel at the small sizes. The
  window's title bars and taskbar button show it.
- A click on a file's header highlights it, as a click on a row does, so Remove highlighted files works from it (on
  the Normal maps tab, Pick source image... and the lit preview follow it too); a double-click opens or closes the
  file, where a single click used to. Expand all and Collapse all are unchanged.
- The Mesh index, Check and Detail columns are as wide as their longest text, so nothing is cut, and the list scrolls
  sideways when they are wider than the window. A click on a row or the arrow keys scroll the list up or down only.
- The Normal maps tab ticks a map as a whole, by one box on its header; its rows have no boxes, which read as a
  question about the row. A DDS's box covers its source image. The select buttons tick whole maps, and the first
  column's filter works by map. The FLVER tab keeps a box per row.
- Each tab has Remove all files, after Remove highlighted files: every file goes off that tab's list, and nothing on
  disk changes.
- The select buttons are above the list, after the Remove buttons, in a row that wraps in a narrow window; the file
  filter's box is half as wide. Each tab's own buttons (Fix selected, and the Normal maps tab's others) are on the row
  above the tick count, from the left.
- The drop area is gone. Files and folders still drop anywhere on the window, and a note beside the buttons says so,
  and that in folders the normal maps are the files whose names end in `_n.dds`.
- Each tab has Remove highlighted files, after the file filter: the files of the highlighted rows go off that tab's
  list, and nothing on disk changes. A DDS goes with its source; a source's line or rows alone take only the source
  off. The files left keep their ticks and whether they are open or closed.
- A file named directly whose type the tool doesn't check (a `.jpg`, for example) now gets a message. The window shows
  one message naming such files (the first ten, then how many more) before it checks the others, where it used to
  pass over them. `ercc check` and `fix` print one line for each on standard error, check the other files and exit
  with 2, where they used to read such a file as a broken FLVER file. `ercc to-dds` prints its own line for each named
  file that isn't a PNG, TGA or TIF image (a `.dds` or `.flver` too), where it used to pass over them. Files of other
  types in a folder are left out without a message, as before.
- Pick source image... takes only `.png`, `.tga`, `.tif` and `.tiff` files. Any other file typed into its dialog gets
  a message and isn't picked; a JPG used to be checked as a map there.
- The Normal maps tab has a lit preview, in a window of its own: the selected map lit from the top left as the game
  reads it, beside a raised bump lit the same way, with notes on how to compare them; before and after its layout fix
  when it has one; "Correct layout" when the layout check passed, and a line saying so when the check couldn't tell.
  It opens by itself on the first map selected; Lit preview opens it again after it is closed. It opens on the main
  window's own screen, its pictures grow with the window, and it zooms: the mouse wheel zooms around the pointer (up to
  8x), a drag moves the picture, a double-click shows the whole map, with before and after in step.
- The Normal maps tab has Save selected as DDS: the ticked images are saved beside them as `<image name>.dds`, as
  `ercc to-dds` saves them, after one dialog (each layout fix, made in the new DDS only; images that may not be normal
  maps; the large-map warning). Each new DDS is listed with its image as its source. Its Cancel says "Save cancelled;
  nothing was changed."
- English counts read right at 1: "file(s)", "image(s)", "item(s)", "tile(s)", "corner(s)" and so on, in the window,
  in `ercc`'s text and in the details of `ercc --json` (numbers are unchanged).
- The Normal maps tab has Fix selected: the ticked maps are fixed as `ercc fix` fixes them, with backups, after one
  dialog that asks everything at once (each layout fix, maps that may not be normal maps, which file to use when a DDS
  and its source image differ, the added alpha of a 16-bit RGB image) and shows the DDS and large-map warnings with
  "Don't show this again". A DDS's tick covers its source image. The fixed files' rows show their
  check after the fix wherever they are listed.
- After a theme switch in Settings, the main window's title bar takes the new theme at once (it kept the old colour
  until the window lost and regained the focus).
- The Confidence column is as wide as its header, so "Confidence" and its filter button fit (in English the header
  read "Confidenc").
- The window's Normal maps tab lists normal maps: dropped or added `.dds`, `.png`, `.tga`, `.tif` and `.tiff` files,
  and the `*_n.dds` maps in dropped folders, as `ercc check` finds them, with the FLVER tab's filters and buttons. A
  `.dds` named directly is now listed there (it was left out). Without texconv each map is listed as "could not be
  checked: texconv is not set". Pick source image... shows the image a DDS was made from under it, checked, with
  Remove source. The status line counts both tabs, and a check that adds only one kind shows its tab.
- The tabs of the main window and of Settings look like tabs: each has an edge, the others are shaded, and the chosen
  one joins the framed page below it (they were plain text with an underline).
- Settings is in three tabs: General (language, theme, memory limit, backups), FLVER fixes (the second tangent) and
  Normal maps. The Normal maps tab has the texconv path with the version texconv reports, and controls for every
  normal-map setting: the format fixed maps are written in (32 bpp or BC7), the BC7 encoder (CPU or GPU), the time
  limits to read and to write a map, and both warnings. The DDS warning's checkbox now reads "Warn before fixing a DDS
  by itself" (it was "Warn before re-encoding a DDS"); the setting is the same.
- `ERCC_SETTINGS_DIR`: when it names a folder, the window and `ercc` keep their settings file and crash logs there, so
  a build can be tried by hand without touching your own settings or logs.
- Tests: every button, tick box, radio button, slider, drop-down and text box in the main window, Settings and the
  Fix dialog must keep the theme's look; the screenshot capture waits until the window's picture holds still (counted
  in frames the window draws, so an animation that has just begun isn't taken as still), and a test checks that each
  Settings tab is captured as itself. A test checks that both windows' tabs have edges and that the chosen tab joins
  its page.
- Tests: the window's leak tests let go of UI Automation's references before collecting, so a UI Automation client
  holding a closed window's elements no longer fails them (the Settings test failed that way after the screen tests).

- `ercc fix` fixes normal maps (`docs/CHECKS.md`, Normal-map fixes): a wrong layout (green inverted, red and green
  swapped, or both) is undone at 16 bits per channel on every level, and an sRGB-typed DDS is relabelled as UNORM.
  Every layout fix asks first, once for the run (`--confirm-layout`); without it the fixes are listed and nothing is
  written. A DDS is fixed through its source image (`--source <dds> <image>`: the image is fixed in place and the DDS
  rebuilt from it) or by itself (`--dds-only`); a DDS and source that differ are refused, with how they differ, until
  `--use-source <dds>` or `--use-dds <dds>` chooses. A 16-bit RGB image is written back with a solid alpha only with
  `--accept-alpha`; grey and palette images are never written. The DDS is written as 32 bpp (exact) by default, or
  BC7 (`--dds-format`, setting `fixedMapFormat`; `--bc7-encoder cpu|gpu`, setting `bc7Encoder`, CPU by default), and
  is verified before anything is replaced; each original is backed up, as for FLVER files. The DDS warning and a
  large-map warning (BC7 over 2,048 pixels a side) print in full once in a run, then a line for each later map
  (`--no-dds-warning`, `--no-large-map-warning`; settings `warnBeforeDdsReencode`, `warnBeforeLargeBc7`).
- `ercc fix <folder>` now also takes the folder's `*_n.dds` maps, as `ercc check` does, so its exit code can be 1 or 2
  because of them: 2 for each map when no texconv is set. `--checks` takes `layout` and `dds_format`, and with
  `--checks` the FLVER files are taken only when it names a FLVER check, the maps only when it names a map check.
- `ercc to-dds <images or folders>` saves images (named, or `*_n.png`, `*_n.tga`, `*_n.tif` and `*_n.tiff` in folders)
  as `<image name>.dds` beside them, with a full chain of mip levels; a wrong layout is fixed in the DDS only, with
  `--confirm-layout`, and the image is never written. An existing DDS of that name is backed up and replaced.
- texconv's time limits are settings, read by `ercc` and set for one run with an option: a decode stops after
  `decodeTimeoutMinutes` (1, 2, 5, 10 or 30, or 0 for none; 5 by default; `--decode-timeout`, which `ercc check` takes
  too), an encode after `encodeTimeoutMinutes` (5, 10, 20, 30 or 60, or 0; 20 by default; `--encode-timeout`).
  `ercc check` now honours the decode setting, whose default is the 5 minutes it used before.

- `ercc check` checks normal maps: `*_n.dds` files in the folders given, and `.dds`, `.png`, `.tga`, `.tif` or
  `.tiff` files named directly, through texconv (not included; `--texconv <path>` or the saved path). Each map gets
  three rows: Normal-map layout (a port of ER-Conventions' layout test; another layout read strongly is Fail, at
  most Medium, weakly Need User Review), Texture format (an sRGB-typed DDS is Fail, at most Medium; a signed one is
  Inconclusive) and Looks like a normal map (Need User Review when red and green move together, as in a colour map
  or a mask). On the game's own maps the layout test gives ER-Conventions' outcomes and tile counts, except one map
  whose red equals its green, which is Inconclusive here. A map's header is checked before texconv runs (a cubemap,
  volume or array, a side over 16,384 pixels, more mip levels than a full chain, or data shorter than announced is
  refused); texconv runs under the memory limit and is stopped after the decode time limit (5 minutes by default). The window's Normal maps tab shows
  them in a later build.
- `ercc check` on a folder holding `_n.dds` files now exits 2 when no texconv is set: each map is reported as
  texconv not set, where before the maps were ignored.
- JSON: every file has a `kind`, `flver` or `normal_map`; a map's rows have `mesh` null. `read_error_kind` gains
  `no_texconv`, `not_image`, `not_dds`, `truncated`, `not_2d`, `texconv_failed` and `texconv_timed_out`.
- A memory limit: the window and `ercc` cap the memory they use at 2 GB by default (setting `memoryLimitGb`: 2, 4,
  8, 16 or 32, or 0 for no limit; `ercc --memory-limit 2|4|8|16|32|unlimited` for one run). A file that needs more
  is that file's error, "it needs more memory than the memory limit" (`read_error_kind` `out_of_memory` in the JSON;
  a fix refuses it and leaves it unchanged), with the advice that a higher limit may help, and the other files go on.
  Before the next file, the memory the failed file held is given back to the system. A limit set in the environment
  (`DOTNET_GCHeapHardLimit`) wins over the setting.
- Fix selected fixed the wrong file when two listed files had the same name: with `a\part.flver` and `b\part.flver`
  listed (from two drops or two Add files) and only b's rows ticked, it fixed and backed up a and left b unchanged,
  because it found a ticked file by its name. The window now knows each file by its full path (Fix selected, its
  dialog, and the version and Inconclusive ticks), and a name listed twice shows its folder after it, in the list's
  headers, the Filter files search, the dialog and the messages. Found by the window's leak test.
- README: a Disk space section; backups and crash logs are never deleted by the tool and grow with use.
- Tests: leak tests run `ercc` (check, dry run and fix) and the window (check, Check again, Settings, Fix selected)
  20 times; the heap and handles must stay within limits, every closed dialog and a closed main window must be
  collected, and no temporary file or crash log may be left.
- A file that takes over a minute is named: in the window's status line, with "Cancel stops after this file", and by
  `ercc` in one line on standard error. Cancel now says that the run stops after the file in hand. `ercc fix` gives
  the out-of-memory advice for a file it couldn't check, as `ercc check` does.
- Settings has a memory limit slider (2, 4, 8, 16, 32 GB, No limit) with a note giving the computer's memory and the
  limit in force. A higher limit applies on OK; a lower one that the runtime refuses while the window holds a lot of
  memory is saved and applies at the next start, and a message says so.
- A damaged count in a file (for example a vertex or face count far larger than the file) no longer makes the FLVER
  reader set aside gigabytes of memory before it finds the file too short; the file is reported unreadable at once.
  The fix is a check in SoulsFormatsNEXT, which the submodule now takes from a fork (branch `ercc/count-guards`).
- After a fix, the original's temporary `.ercc-old` copy is deleted with up to three tries a tenth of a second
  apart, so another program holding it for a moment (likely a virus scan or the search indexer) no longer leaves it
  beside the file. One held for longer is still left and reported by the next fix run.
- Tests: damaged copies of small FLVER files go through the checks, `ercc check`, `ercc fix` and the window's check and
  Fix selected, and, with `ERCC_PARTS`, three damaged copies of every game part go through the checks; nothing may
  escape, run into an unexpected error or allocate out of proportion to the file, and a fix leaves each file as it was
  or backs it up.
- Tests: the screenshot harness tells a blank capture (one colour below the title bar), which a busy machine can
  give before a window has drawn; it captures again up to five times, and fails the test if the picture stays
  blank, so no blank picture is saved.
- Tests: the regression reports no longer overwrite each other in the `ERCC_REPORT` file: the first report of a run
  replaces the file, and every later one is added after it.
- Tests: the window tests run one class at a time. When several test classes built windows at once on their own
  threads, a window's XAML sometimes failed to load, from two races inside WPF's window loading; the app itself has
  one UI thread.
- The window's title shows the app version, 0.1.0, set once in `src/Directory.Build.props` for Core, `ercc` and the
  window; crash logs name it with the commit the build came from.
- A file over 512 MiB is not read; it is reported as too large (`read_error_kind` `too_large` in the JSON), and a fix
  refuses it. Before a fixed file replaces the original, its bytes are read back in memory and must hold the fixed
  file (same meshes, vertex counts, face sets and face indices, and the same bytes when written again); otherwise
  nothing is written.
- A FLVER version other than the game's own (0x2001A, 0x20014) gets a Need User Review row for the whole file
  ("FLVER version", listed first, no mesh index, can't be ticked). Its checks run as usual; its fixes ask first:
  `ercc fix` refuses such a file unless `--confirm-version` is given, and the window's Fix selected dialog lists it in
  a part of its own with a tick, off by default. The JSON gives such a row `mesh` null.
- Data the game's own files never have is left out of the checks and counted: a face set with an index past the
  vertex list, and triangles on a vertex with a value that isn't a finite number (NaN or infinite). Such a mesh gets a
  Data left out row (Info) with the counts, and the fixes skip it, so a broken mesh no longer gets a Pass, Need User
  Review or Fail from values that mean nothing, and a bad face index no longer makes the file "could not be checked".
- An unexpected error in one file no longer stops a run: `ercc check` and `ercc fix` report that file as "could not
  be checked" or not fixed, name its crash log, go on with the other files, and exit with 2. A fix that fails this
  way leaves the file unchanged, or, after the backup, with the original in the backup folder. Crash logs go to
  `%LOCALAPPDATA%\ERConventionChecker\logs\`, one per incident, all kept (see the README). The JSON's
  `read_error_kind` gains `internal`.
- The window does the same: such a file shows one row, "could not be checked: something went wrong", and a message
  names its crash log. A check or fix that fails as a whole is logged and shown, and the window stays usable;
  anything that escapes is caught by last-resort handlers, which log it too.
- Fix selected works: it previews the ticked rows' fixes, then shows them in one dialog in three parts (will be
  fixed; Inconclusive items, each fixed only when ticked there; won't be fixed, with the reason). Fix writes them with
  backups, as `ercc fix` does, and the fixed files' rows show the check after the fix; Cancel changes nothing. The
  status line says how many files were fixed, and a message lists any that weren't.
- `ercc fix` fixes the results a rule picks: `--select` with the select buttons' rules (`failing` by default),
  `--checks` to keep only some checks, and `--confirm-inconclusive` to include Inconclusive results. Each original is
  backed up to `_backup\<date and time>\` next to it before the file is replaced, and the file is checked again.
  `--dry-run` reports what would change and writes nothing. `--second-tangent` (`always`, `copy-where-matched` or
  `leave`, or the new `secondTangent` setting, which Settings shows as three choices) says what happens to a vertex's
  second tangent. The report is in English or Chinese, as `check`'s is.
- A folder search skips `_backup` folders, where backups of fixed files will go, in `ercc` and in the window; a file
  named directly is still checked.
- In the dark theme, a selected row is a calm slate with a bar in the Windows accent colour, instead of Fluent's light
  accent fill.
- Filters like Excel's: a funnel in the tick boxes', Mesh index, Check, Result, Confidence and Detail headers opens a
  tick list or a search, and Filter files searches the file names. The tick boxes' column filters by Selected, Not
  selected and Can't be selected. Files without a matching row are hidden, "N of M rows shown"
  and Clear filters appear while a filter is on, and the select buttons act only on the rows shown.
- The window's list is grouped by file: a header row per file with its name and its counts by result, opened and
  closed by a click or with Expand all and Collapse all, and the files shaded by turns; the File column is gone. A
  file with no meshes (only bones) shows its header with one row, "no meshes, nothing to check". The list stays a
  flat, virtualised list (WPF's own grouping built every row), so the game's parts still show at once.
- A file that can't be read says why in the window's language (not found, not a FLVER2 file, or a FLVER2 whose
  contents can't be read), with the reader's own message on hover; the JSON gains `read_error_kind`. `ercc`'s text is
  unchanged.
- A result is Need User Review (需用户复核) between the Pass limit (95%, or a tangent cosine of 0.9) and a new Fail
  limit (50%, or 0.5), the tool's own midpoint; only a result under the Fail limit is Fail. On the game's parts the
  128 former Fails become 127 Need User Review and 1 Fail. A Fail's confidence is measured from the Fail limit.
  Need User Review has its own tag colour, counts in the summary, and doesn't change `ercc`'s exit code.
- A progress bar next to the status line shows how many files are checked; while the files are being found it runs
  without an end, and the status line says so.
- Buttons have a clear edge in both themes (Fluent's control edge colour, `ControlElevationBorderBrush`, is set
  stronger; the result list and drop-down lists share it), with a contrast of at least 3:1 against the button and the
  window, checked by a test.
- The window checks files as soon as they are added, and the drop area says so; Check again checks every listed file
  again and takes files that no longer exist off the list.
- The window's Mesh index column (was Mesh) shows the mesh's index and its material name, for example
  "2 · BD_M_1730_body"; `ercc`'s text and JSON are unchanged.
- Results are listed mesh by mesh, and for each mesh in the order of ER-Conventions' table of conventions: tangent
  direction, W rule, W on _cloth meshes, winding order (front face), backface culling, UseBoneWeights, NormalW
  (`CheckRegistry.Order`), in the window, in `ercc`'s text and in its JSON; the docs list the checks in that order.
- The window (`ERConventionChecker.exe`, `src/Gui`), in WPF with the Fluent theme: light or dark as Windows is set, or
  as the Theme setting says, with a dark title bar in dark mode. Drop files or folders or use Add files; the FLVER tab
  lists every result with Result and Confidence tags, tick boxes, the full detail on hover, and select buttons named
  after what they select ([`docs/CHECKS.md`](docs/CHECKS.md#select-buttons)), with a Fix selected button; checks run in the background with a status line and Cancel; the Normal maps tab asks for texconv; Settings
  switches the language and the theme at once. `Gui.Tests` covers it, and a screenshot test (`ERCC_SCREENSHOTS`) saves
  each window in English and Chinese, light and dark.
- Settings (`AppSettings`, saved as `settings.json` in the user's roaming application data folder): language, theme
  (follow Windows, light or dark), texconv path, and the warning before a DDS is re-encoded. Without `--lang`, `ercc`
  uses the saved language.
- File discovery and checking a file moved from the CLI to Core (`FileDiscovery`), so the GUI can share them, and
  the select-button rules are in Core (`Selection`).

- The repo: a solution with `Core` (checks), `Cli` (`ercc`) and `Core.Tests`, built against SoulsFormatsNEXT as a
  submodule (`extern/SoulsFormatsNEXT`). Builds are deterministic, with the repo path mapped to `/_/`.
- Reading: `FlverSource` turns a FLVER2 into `MeshView`s (material, material file name, positions, normals,
  NormalW, first tangent and UV set, face sets with their kind and culling). `Geometry` ports ER-Conventions'
  UV-derivative maths in double precision. A file that can't be read gives a `FlverReadException`.
- Checks (`CheckRegistry`): winding order (front face), tangent direction, W rule, W on _cloth meshes (material file
  name contains "_cloth"), NormalW, and UseBoneWeights and backface culling as Info. Each Pass or Fail gets a
  confidence (High, Medium or Low): the lowest of the check's reliability, a cap from how many items were counted,
  and a cap from the margin to the threshold.
- Text in English and Simplified Chinese (`Strings.resx`, `Strings.zh-CN.resx`): check names, verdicts, confidence
  levels and details with named values. `ResultsJson` writes results with English keys and file names only.
- `ercc check <files or folders>... [--json] [--lang en|zh-CN]`: folders are searched recursively for `.flver`, one
  per file name; exit code 0 when everything passes, 1 on a Fail or Inconclusive, 2 on a read error or bad argument.
- A regression test (`tests/Core.Tests/Regression`, skipped unless `ERCC_PARTS` and `ERCC_CONVENTIONS` are set) checks
  the Core numbers on every vanilla part against ER-Conventions' CSVs, mesh for mesh, and reports the verdicts.
- Docs: `README.md` (what it checks, build, use, tests) and `docs/CHECKS.md` (each check, its threshold, the confidence
  rules and the ER-Conventions sources).
- A test checks that the JSON output's numbers read back bit for bit.
