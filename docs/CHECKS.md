# The checks

Every check looks at one mesh at a time and gives one result: Pass, Fail, Inconclusive (nothing could be counted) or
Info (a value with no right or wrong). The conventions, and how widely they hold on the game's own files, are in
er_conventions' table of conventions. The code is in `src/Core/Checks`.

## Which triangles are counted
- **Tangent direction, the W rule and _cloth W** use the corners of the first face set of the most detailed level of
  detail (LOD0) without motion blur, as er_conventions' dumper does.
- **Winding** counts every such face set.
- **Skipped:** a triangle with a repeated corner or no UV area. A corner whose tangent or normal has no length is
  skipped too.

## Checks and thresholds
Results are listed mesh by mesh, and for each mesh in the order of these rows, which is the order of er_conventions'
table of conventions.

| Check | Passes when | Source in er_conventions |
| --- | --- | --- |
| Tangent direction | the median cosine between T and +V (in the surface plane) is at least 0.9 | `checks/frame_checks.py` (`v_cos`); every vanilla part's median is at least 0.92 |
| W rule | every W is exactly +1 or -1, and W = -sign(N · (dp/du x dp/dv)) on at least 95% of corners | `checks/frame_checks.py` (`w_rule`) |
| W on _cloth meshes | W = -1 on at least 95% of corners | the table's "W on _cloth meshes" row |
| Winding order (front face) | at least 95% of the counted triangles have (p1 - p0) x (p2 - p0) against the sum of their corner normals | `checks/winding.py` (`triangle_winding`); the share is `CLOTH_RULE_SHARE` in `checks/frame_survey.py` |
| Backface culling, UseBoneWeights | Info only | |
| NormalW | NormalW is 0 on at least 95% of the vertices of a mesh with UseBoneWeights on | `checks/winding.py` (`vertex_fields`) |

A mesh is a _cloth mesh when its material file name contains "_cloth" (any case). The W rule applies to the other
meshes.

## Confidence
Each Pass or Fail gets the lowest of three levels:
- **How reliable the check is:** High for tangent direction, W rule, winding and NormalW. Medium for _cloth W, because
  some vanilla _cloth meshes follow the W rule instead.
- **How many items were counted:** under 30 gives Low, 30 to 299 gives Medium, and 300 or more puts no cap. These are
  `SMALL_MESH` and `LARGE_MESH` in er_conventions' `checks/frame_survey.py`.
- **How far the result is from the threshold:**
  - for a share, under 1 percentage point from 95% gives Low, 1 to 4 points gives Medium, and 4 or more puts no cap;
  - for the tangent median cosine, under 0.02 from 0.9 gives Low, 0.02 to 0.05 gives Medium, and 0.05 or more puts no
    cap.

Inconclusive and Info results have no confidence.

## Select buttons
In the window, each button replaces the ticks with the rows it names. Info rows are never ticked.

| Button | Ticks |
| --- | --- |
| Select all | every Pass, Fail and Inconclusive row |
| Select failing | every Fail |
| Select failing (high confidence) | each Fail with High confidence |
| Select failing (high and medium confidence) | each Fail with High or Medium confidence |
| Select low confidence or inconclusive | each Fail with Low confidence, and every Inconclusive row |
| Clear selection | no row |

The rules are `Selection.Rules` in `src/Core/Checks/Selection.cs`.

## Numbers
The checks read the stored 32-bit floats exactly and compute in double precision.
