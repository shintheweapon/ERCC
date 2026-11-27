English | [简体中文](README.md)

# ER Convention Checker

ER Convention Checker (ERCC) checks Elden Ring FLVER model files and their normal maps against the file conventions
documented in the [ER-Conventions](https://github.com/shintheweapon/ER-Conventions) repository, which details each
convention and how it was established.

ERCC reports a confidence level with each result (High, Medium or Low; details in
[`docs/CHECKS.md`](docs/CHECKS.md#confidence)). The user selects which results to correct, and ERCC backs up every file
before changing it. ERCC consists of a window application and a command-line program. Running ERCC requires the .NET 9
Desktop Runtime (x64), which includes the .NET Runtime that the command-line program needs. It is available from
Microsoft's [.NET 9 download page](https://dotnet.microsoft.com/download/dotnet/9.0). Checking normal maps requires
Microsoft's texconv, which is not included. texconv is available from the
[DirectXTex releases](https://github.com/microsoft/DirectXTex/releases) on GitHub.

## Features

- Checks and corrects FLVER files for tangent direction, the W rule, W on _cloth meshes, winding order (front face)
  and NormalW, and reports backface culling and UseBoneWeights for each mesh.
- Checks normal maps (DDS, PNG, TGA, TIF) for layout and texture format, and corrects the layout and an sRGB format
  of DDS normal maps, either directly or by rebuilding the DDS from its source image. Flags textures that may not be
  normal maps.
- Shows a lit preview of a normal map, before and after a layout correction.
- Gives each result a confidence level.
- Saves PNG, TGA and TIF images as DDS files, in R8G8B8A8 or BC7.
- Shows every change before writing (the Fix dialog in the window, `--dry-run` on the command line), backs up each
  original file to `_backup\<date and time>\`, and verifies the corrected file before replacing it.
- Takes files and folders dropped onto the window, and searches folders and their subfolders for FLVER files and
  `*_n.dds` normal maps.
- Limits the memory a run may use, so that a damaged file cannot take the computer's memory.
- English and Simplified Chinese interface.
- Light and dark themes.

## How to use

### The window application

1. Start `ERConventionChecker.exe`.
2. Add files: drop `.flver` files, normal maps (`.dds`, `.png`, `.tga`, `.tif` or `.tiff`) or folders onto the
   window, or select Add files. ERCC checks each file when it is added. FLVER files are listed on the FLVER tab, and
   normal maps on the Normal maps tab.
3. Choose what to correct: tick the rows, or use the selection buttons above the list (Select all, Select failing and
   the others).
4. Select Fix selected. A dialog lists every change before any file is written.

Each original file is copied to `_backup\<date and time>\` beside it before it is replaced. On the Normal maps tab,
Save selected as DDS saves an image as a DDS file beside it. Normal maps require the path to `texconv.exe`, which is
set in Settings.

### The command-line program

```
ercc check <files or folders>
ercc fix <files or folders> --dry-run
ercc to-dds <images or folders> --dry-run
```

- **`ercc check`** checks the given files and folders and prints each result.
- **`ercc fix`** corrects the results that a rule selects; by default, every Fail result. With `--dry-run` it reports
  the changes and writes no file. Without `--dry-run` it writes the corrected files and backs up each original.
- **`ercc to-dds`** saves PNG, TGA and TIF images as DDS files.
- **Normal maps** require the path to `texconv.exe`, given with `--texconv <path>` or set in the window application's
  Settings.

Exit codes:
- **2:** an argument is invalid, a folder cannot be searched, or a file cannot be read, is refused, or fails.
- **1:** otherwise, when a result is Fail or Inconclusive. For `ercc fix`, this is the result after the correction,
  or before it in a dry run. For `ercc to-dds`, an image that awaits `--confirm-layout` also gives 1.
- **0:** in every other case.

Every option and the exact rules for each command are in
[`docs/DETAILS.md`](docs/DETAILS.md#the-command-line).

## File Conventions in ER

Definitions:
- **U and V:** the stored UV coordinates, in the DirectX layout: V = 0 is the top row of the texture, and +V runs
  down it.
- **T:** the stored tangent.
- **W:** the fourth value of the stored tangent.
- **N:** the stored normal.
- **Mirrored island:** a UV island whose texture appears flipped.

The details of each value are in ER-Conventions.

| File type | Convention | Value | What ERCC does |
| --- | --- | --- | --- |
| FLVER | Tangent direction | T points along +V | Checks it and corrects it. |
| FLVER | Bitangent | B = W(N × T) (inferred from the stored N, T and W and from in-game tests, not from decompiled shaders) | Does not check it: the bitangent is not stored and follows from N, T and W. |
| FLVER | W (the bitangent sign) | exactly +1 or −1 | Checks it as part of the W rule check, and corrects it with the W rule correction. |
| FLVER | W rule | W = −1 on unmirrored islands, +1 on mirrored ones (W(N × T) points along +U) | Checks it and corrects it. |
| FLVER | W on _cloth meshes | W = −1 everywhere, mirrored or not | Checks it and corrects it. |
| FLVER | Handedness | left-handed: up +Y, the character faces −Z, its left side is at +X | Does not check it. |
| FLVER | Winding order (front face) | viewed with the triangle's stored normals pointing toward you, the winding order (front face) is anticlockwise in the game's left-handed space; Blender's winding order (front face) is also anticlockwise, but in a right-handed space | Checks it and corrects it. |
| FLVER | Backface culling | on for some meshes and off for others (the CullBackfaces flag); meshes of both kinds use the same winding order (front face) | Reports it for information. Does not correct it. |
| FLVER | UseBoneWeights | on for skinned meshes | Reports it for information. Does not correct it. |
| FLVER | NormalW (the normal's fourth value) | 0 when UseBoneWeights is on | Checks it and corrects it on meshes with UseBoneWeights on. |
| Normal map | Normal-map layout | DirectX: red along +U, green along +V (down the image) | Checks it. Corrects a map read as green inverted, red and green swapped, or red and green swapped and inverted, only after confirmation. |

## Additional checks performed by ERCC

These checks are not file conventions. ERCC performs them to find files that it cannot check or correct reliably.

| File type | Check | Result |
| --- | --- | --- |
| FLVER | FLVER version | A version not found in the game's own files (0x2001A and 0x20014) is reported as Need User Review. Any correction of the file requires confirmation. |
| FLVER | Data left out | Face indices past the vertex list, and values that are not finite numbers, are excluded from the checks and counted. A mesh with excluded data is not corrected. |
| Normal map | Texture format | A DDS stored in an sRGB format is reported as Fail. The correction changes the format to its UNORM counterpart and changes no pixel. |
| Normal map | Looks like a normal map | A map whose red and green channels change together, as in a colour or mask texture, is reported as Need User Review. Any correction of that map requires confirmation. |

## Result categories and confidence levels

Each check gives one of five results:
- **Pass:** the file follows the convention.
- **Need User Review:** the file deviates in a way that is also found in the game's own files.
- **Fail:** the file deviates from the convention.
- **Inconclusive:** nothing could be counted.
- **Info:** a value reported for information, with no correct or incorrect value.

A Pass, Need User Review or Fail result also has a confidence level: High, Medium or Low.
[`docs/CHECKS.md`](docs/CHECKS.md) states each check's limits and how the confidence level is set.

## Further documentation
- [`docs/DETAILS.md`](docs/DETAILS.md): every option of each command, the window application in full, Settings,
  crash logs, disk space and the tests.
- [`docs/CHECKS.md`](docs/CHECKS.md): how each check counts, its limits, how the confidence level is set, and what
  each correction changes.
- [`CHANGELOG.md`](CHANGELOG.md): the changes in each version.

## Licence
ER Convention Checker is licensed under the GNU General Public License, version 3 (see [`LICENSE`](LICENSE)).
SoulsFormatsNEXT is also licensed under the GNU General Public License, version 3.

## Build
Building requires the .NET 9 SDK and git.

```
git clone --recurse-submodules https://github.com/shintheweapon/ERCC.git
dotnet build -c Release
```

Built releases will be published later. Notes on the submodule and the application icon are in
[`docs/DETAILS.md`](docs/DETAILS.md#build).

## Credits
ERCC uses [SoulsFormatsNEXT](https://github.com/soulsmods/SoulsFormatsNEXT) to read and write FLVER files. It is
included as a git submodule, pinned to a commit of a fork.
