# ER Convention Checker

Checks Elden Ring FLVER models against the conventions measured on the game's own files in er_conventions, and says
how sure each result is. A GUI, fixes and normal-map checks are planned; this version checks FLVER files from the
command line.

## What it checks
Per mesh, for every `.flver` given:
- **winding order (front face):** the LOD0 triangles are wound the game's way;
- **tangent direction:** T runs along +V;
- **W rule:** W is +1 or -1 and follows the W rule, on meshes without "_cloth" in the material file name;
- **W on _cloth meshes:** W = -1 on every corner;
- **NormalW:** 0 when UseBoneWeights is on;
- UseBoneWeights and backface culling, listed for information.

Each Pass or Fail has a confidence of High, Medium or Low. [`docs/CHECKS.md`](docs/CHECKS.md) gives each check's
threshold, the confidence rules and their sources in er_conventions.

## Build
You need the .NET 9 SDK and git.

```
git clone --recurse-submodules <repository URL>
dotnet build -c Release
```

In a clone made without `--recurse-submodules`, run `git submodule update --init` first. SoulsFormatsNEXT, which reads
the FLVER files, is included as a submodule at a fixed commit.

## Use

```
ercc check <files or folders>... [--json] [--lang en|zh-CN]
```

- Folders are searched for `.flver` files, including subfolders; of files with the same name, the first in sorted
  order is checked.
- The text is in English or Simplified Chinese: the language given with `--lang`, or else the saved language setting
  (see [Settings](#settings)), which by default follows the system language. `--json` writes JSON with English keys.
- The exit code is 0 when every result is Pass or Info, 1 when any is Fail or Inconclusive, and 2 when a file can't be
  read or an argument is wrong.

## Settings
The settings are saved in `%APPDATA%\ERConventionChecker\settings.json`. Without that file, or when it can't be read,
the defaults apply: the system language, no texconv path, and a warning before a DDS is re-encoded.

## Tests

```
dotnet test -c Release
```

The tests use meshes built in code and need no game files. One more test compares the results on the game's parts
with er_conventions' CSV files. It runs only when `ERCC_PARTS` names a folder of unpacked parts and
`ERCC_CONVENTIONS` names er_conventions' `docs/er_conventions` folder; `ERCC_REPORT` can name a file for its report.

Licence: GPL-3 (see [`LICENSE`](LICENSE)). SoulsFormatsNEXT is also GPL-3.
