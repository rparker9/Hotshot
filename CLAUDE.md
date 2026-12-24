# Hotshot

Co-op first-person driving-and-shooting game in Unity 6 (URP, Netcode for GameObjects with a host, Kinematic
Character Controller). Rob is the solo developer. Design discussion happens outside this repo; here we build.

## How Rob works

- Be concise and direct. Explain systems clearly when asked; give snippets, not whole files, for explanations.
- Flag uncertainty instead of guessing. Say what you checked and what you didn't.
- Don't start a new feature without his go-ahead. Propose, then wait.
- For anything about game feel (a jump, a boost, a hit), explain back what he wants in a few lines and get a yes
  before writing code.
- No silent fallbacks: missing setup (an empty field, a missing prefab or component) logs a loud error or warning
  naming the object and the fix.
- After a change, list what changed by file (added / changed / removed), any Editor setup steps, a short test list
  (host and client if networking is involved), and a commit message.
- Never commit or push unless asked. One branch per feature, from `main`.
- Windows: give PowerShell commands, one per line.

## Unity

- You can't compile or enter Play mode. Read every call site you touch, and mark anything that needs Play mode or
  a client to verify as untested.
- `.unity` / `.prefab`: prefer giving Editor steps. Only edit the YAML for small, clear changes, and say so.
- Don't write `.meta` files; Unity makes them. Remind Rob to commit them.
- `PlayerControls.cs` is generated: edit `Assets/Hotshot/Input/PlayerControls.inputactions` instead.
- Don't change third-party assets (`Assets/Pack_Pickup`, etc.); copy what needs changing into `Assets/Hotshot/`.
- Renaming a serialized field loses its Inspector values: say so, or use `[FormerlySerializedAs]`.

## Architecture rules

- Authority: character movement is owner-authoritative (the server owns NPCs); vehicles, pickups, ragdolls and
  claimants are simulated on the server and played back elsewhere; shots are predicted by the owner and validated
  by the server. Vehicle modules: `Simulate` on the server, `Present` on every machine from `VehicleNetState`.
- New code: every world position sent over the network goes through `NetPosition` (floating origin). Four existing
  gaps, known, to fix with the floating origin (don't copy them):
  - the ragdoll's pelvis in the pose stream (`CharacterRagdoll.Pose.cs`, `PelvisPos`)
  - the ragdoll's get-up spot (`CharacterRagdoll.Net.cs`, `GetUpPos`)
  - the claimant's knot when it isn't near the truck (`ClaimantMass.Net.cs`, `NetPose.Position`)
  - the claimant's holds on things that aren't networked (`ClaimantMass.Net.cs`, `NetHold.Point`)
- Assembly layering, one asmdef per folder (grouped under `Game`, `Actors`, `Vehicles`, `Combat`, `Environment` and
  `Foundation` in `Assets/Hotshot/Scripts/Runtime`: `docs/code-map.md`); a folder only uses those to its right:
  App → UI → Player / Npc → Claimants → Characters → Actors → Vehicles → Combat → Interaction / Level → World →
  Audio → Core. Never add a reference that points left.
- AI knows who's around through `IActor` and `ActorRegistry` (`Actors/Shared`), never by searching the scene or
  checking for a type.
- Names say who runs them: `ServerX()` (server only, guarded), `OwnerX()`, RPCs `XServerRpc` / `XOwnerRpc`.
- Big components are split into partials by concern (`Foo.Net.cs`, `Foo.Debug.cs`).
- Inspector fields get a `[Tooltip]` (what raising or lowering it does) and `[Unit("m/s")]` where they have units.
- New systems get a debug subject (F3 overlay) and console commands where useful, not their own debug UI.

## Docs

Read the matching doc in `docs/` before changing a system, and update it in the same change. If a doc and the code
disagree, the code is right; fix the doc and say so.

- `docs/code-map.md`: where everything is, and which file to open first
- `docs/character-system.md`: characters, NPCs, input maps, weapons
- `docs/ragdoll-system.md`: knockdowns, the ragdoll, its networking
- `docs/claimant-guide.md`: claimant code, how to add urges, senses, food
- `docs/claimant-pathfinding.md`: the surface grid, flow fields, what's left to build
- `docs/console-commands.md`: the debug console's commands, selectors and positions
- `docs/mod-gun.md`: the mod gun's forms and the world systems they play with (design)
- `docs/world-bodies.md`: pushing anything (shots, blasts, fields), mass, how props are synced
- `docs/ui.md`: the HUD and menus, the UI Theme, rebuilding the layout
