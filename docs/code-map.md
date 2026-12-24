# Code map

Where everything is, and which file to open first. Scripts are in `Assets/Hotshot/Scripts`: `Runtime` (the game) and `Editor` (tools). Listed from the top layer down.

| Folder in `Runtime` | What | Open first | Doc |
|---|---|---|---|
| **`Game/`** | **The program around the game** | | |
| `Game/App` | Starting, hosting, joining, menus | `AppFlow` | `ui.md` |
| `Game/UI` | The HUD and the UI Theme | `HudController` | `ui.md` |
| **`Actors/`** | **Everything alive** | | |
| `Actors/Player` | What only a person playing needs: input and camera | `PlayerInputRouter` | `character-system.md` |
| `Actors/Npc` | Brains for human NPCs | `DummyNpcBrain` | `character-system.md` |
| `Actors/Claimants` | Claimants: `Mind/`, `Urges/`, `Body/` | `ClaimantMotor`, then `ClaimantMind` | `claimant-guide.md` |
| `Actors/Shared` | What all of them have in common: `IActor`, and `ActorRegistry` with every spawned one | `IActor` | |
| `Actors/Characters` | The human body, for players and NPCs: moving, animation, ragdoll, holding and firing guns, riding | `CharacterRoot` | `character-system.md`, `ragdoll-system.md` |
| **`Vehicles/`** | **The truck**: handling, damage, seats | `Vehicle` | |
| **`Combat/`** | **Guns, shots, damage and health** | `WeaponDefinition`, then `ShotType` | `character-system.md`, `mod-gun.md` |
| **`Environment/`** | **The place, and what's in it** | | |
| `Environment/Level` | Generating the land, roads and plants | `LevelGenerator` | |
| `Environment/Interaction` | Things you can use or pick up | `Interactable` | |
| `Environment/World` | Rules any object follows: pushing (`Bodies/`), fire, ice and electricity (`Elements/`), gravity wells, havoc and zero-g (`Fields/`), food, pathfinding (`Navigation/`), day and night | `IWorldBody`, `Elements` | `world-bodies.md`, `claimant-pathfinding.md` |
| **`Foundation/`** | **What everything is built on** | | |
| `Foundation/Audio` | Playing sounds | `SoundDef` | |
| `Foundation/Core` | Networking basics, pooling, maths, the debug console and overlay | `NetBehaviour`, `DebugConsole` | `console-commands.md` |

## Who can use whom

Each folder with an asmdef is its own assembly and only uses those to its right. Unity won't compile it otherwise.

App → UI → Player / Npc → Claimants → Characters → Actors → Vehicles → Combat → Interaction / Level → World → Audio → Core

The groups (`Game`, `Actors`, `Environment`, `Foundation`) are only folders: no assembly, and not part of the namespace. `Actors/Characters` is `Hotshot.Characters`. The one with a surprising name is `Actors/Shared`: it's `Hotshot.Actors`, "Actors" in the list above.

When something lower down needs something higher up, the lower one declares an interface and the higher one implements it: `World` has `IWorldBody`, and characters, claimants and vehicles are one.

## Finding things

- `Foo.Net.cs`, `Foo.Looks.cs`, `Foo.Debug.cs` are parts of one class, `Foo`. Start with `Foo.cs`.
- `Debug/` folders and files ending in `Console` or `DebugSubject` are the console commands and the F3 overlay.
- `Data/` folders hold the classes of the tuning assets; the assets are in `Assets/Hotshot/Data`.

## Adding a file

Put it with what it belongs to (a new urge in `Actors/Claimants/Urges`), not by its kind. When something in a folder grows past about four files, give it its own folder, like `Combat/Longinus`. Move files in Unity's Project window, or move the `.meta` too: prefabs find scripts through it.
