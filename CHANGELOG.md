# Changelog

## Unreleased

- The repo: a solution with `Core` (checks), `Cli` (`ercc`) and `Core.Tests`, built against SoulsFormatsNEXT as a
  submodule (`extern/SoulsFormatsNEXT`). Builds are deterministic, with the repo path mapped to `/_/`.
- Reading: `FlverSource` turns a FLVER2 into `MeshView`s (material, material file name, positions, normals,
  NormalW, first tangent and UV set, face sets with their kind and culling). `Geometry` ports er_conventions'
  UV-derivative maths in double precision. A file that can't be read gives a `FlverReadException`.
