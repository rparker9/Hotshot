# Claimant pathfinding: plan

Agreed with Rob 2026-12-16. Claimants must find their way into and around buildings and over any terrain or surface, one way or another. Walls never change; doors maybe, later.

## Shape

- **Baked surface grid per place** (`World/Navigation`: `SurfaceGrid` in the scene, `SurfaceGridData` asset, `SurfaceGridBaker`, Bake button in the Inspector). Cells (about 1 m); a node is an empty cell touching static solid geometry: floors, walls, ceilings, vents. Only static colliders (no Rigidbody) count. Stored in the grid object's space, so it moves with the place (floating origin safe).
- **Walls on whole metres**: a mesh is only its surface, so a wall lying exactly between two cells reaches into neither, and routes went straight through it. The bake finds those with rays from the open side and marks the cell behind them solid. Grids baked before 2026-12-24 need baking again if their place has such walls.
- **Clearance per node**: how far open space runs straight out from its surface. Baked, and the flow field can take a minimum. **Planned (step 3)**: paths that match claimant size, so small ones use vents and gaps and big ones go round. For now every size takes the same paths.
- **Links**: Crawl (to any of the 26 neighbouring nodes, never cutting a solid corner; stored as a 26-bit mask per node), Drop (one way, off a ledge or ceiling to the surface below; stored as sorted pairs), Reach (across a gap within tentacle length; step 4). A gate byte per node (0 = none) lets doors switch nodes off later without a format change.
- **Terrain**: baked by sampling each active Terrain's height (cells reaching below the surface are solid); overlap tests miss heightfields lying on cell boundaries and the ground underneath.
- **Flow fields, not one path each**: a distance map from each target over the grid; every claimant after that target steps to its lowest neighbour. Recomputed a few times a second; shared by a whole group.
- **Following** (as built, step 2): in `ClaimantMass.Route.cs`, server, 4 times a second. Straight at the goal while nothing static is in the way; otherwise a field from the goal's node (stopping once the claimant's node is settled) and `Steer` = a point along the route as far as it can reach (0.8 × tentacle length at its size, never under 2 m) and see; the first step is taken even if it's out of sight. Holds and ropes head for `Steer`; easing off uses the whole route length (`WayLeft`). Each claimant has its own field for now. Urges still only ask `ClaimantRoutes`, whose `ReachFor` picks a clear spot from the grid (`TryStandNear`).
- **Sealed off**: for now it heads straight at the goal and presses against whatever is in the way. **Planned**: go to the nearest reachable node and wait there.
- **Moving things** (the truck, loose bodies) aren't in the grid: near them, local holds take over as now.

## Doors (later, maybe)

Baking skips door colliders as walls and tags the links through them with the door's gate. At runtime a closed gate's links are skipped and the field recomputed when it changes. A closed door's real geometry still lets small claimants slip past if clearance allows.

## Build order (each step playable)

1. Bake the grid, with a debug view of nodes and links. **Done 2026-12-16.**
2. A flow field to one spot, and a claimant that follows it. **Done 2026-12-16**, with the compact format.
3. Size-aware paths (clearance is already baked).
4. Reach links across gaps.
5. Shared fields per target, ready for groups.

Not in a step yet: sealed-off waiting (see Shape).

## Open / to watch

- Cell size: 1 m is cheap but coarse for small vents; 0.5 m costs 8×.
- Hollow non-convex meshes: overlap tests may not report a cell fully inside a closed mesh as solid, which can leave phantom nodes inside. They form islands with no way in, so they're harmless but waste memory; prune islands later if it matters.
- Asset size: arrays in a ScriptableObject, written as hex. The first format (explicit links) was 4.5 MB for a 200 × 30 × 200 m playground; the mask format is about 6× smaller.
