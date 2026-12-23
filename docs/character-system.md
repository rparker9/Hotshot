# Character system: players and NPCs

How every character works: players and NPCs are the same character, driven by a different brain. The ragdoll has its own doc: `ragdoll-system.md`.

## In one paragraph

A character is a hub, **`CharacterRoot`**, plus parts (movement, aim, eyes, animation, weapons, ragdoll...). A **brain** on the same object decides what the character wants each frame (a `CharacterIntent`); **`CharacterControl`** applies it to the parts. The player's brain reads input; an NPC's brain is AI. Everything below the brain is shared. Players own their character; NPCs are spawned and owned by the server, so their "owner" code runs on the host, the same path the host's own player takes. Parts that only make sense for a person (input, camera) are marked and switched on only for the local player.

## Code layout

Assemblies, layered (each uses only those to its right) App → UI → Player / Npc → Claimants → Characters → Vehicles → Combat → Interaction / Level → World → Audio → Core:

| Assembly (folder under `Assets/Hotshot/Scripts/Runtime`) | What |
|---|---|
| `Hotshot.Characters` (`Characters/`) | Everything shared. `Core/`: `CharacterRoot`, `CharacterMotion`, `ICharacterView`, `LocalPlayer`. `Control/`: `CharacterIntent`, `ICharacterBrain`, `CharacterControl`, `CharacterMode`. Parts: `Movement/` (`CharacterMovement`, incl. `.Teleport`), `Aim/` (`CharacterAim`), `Body/` (`CharacterSightline` (+ `.Stabilize`: on foot the eyes hold steady like a chicken's head, so the camera and gun don't bob with the animation), `CharacterLocomotionAnimation`, `CharacterUpperBodyAnimation`, `CharacterFootstepSounds`, `CharacterRagdoll`, `CharacterHitReaction`, `CharacterFood`), `Weapon/` (`CharacterShooting`, `CharacterLoadout`, `CharacterWeaponPose`, `CharacterWeaponFx`, `ShotValidator`), `Interaction/` (`CharacterInteraction`), `Riding/` (`CharacterRiding`), `Debug/` (`CharacterDebugSubject`), `Data/` |
| `Hotshot.Player` (`Player/`) | Player-only: `PlayerInputRouter` (the player's brain), `PlayerInputReader`, `PlayerCamera` (+ `.Speed`, `.Head`: hides your own head) |
| `Hotshot.Npc` (`Npc/`) | `Brains/DummyNpcBrain`, `Debug/NpcConsole` (`spawn npc`) |

Rule: shared code never references player code. It reaches the camera through `ICharacterView` (`ViewTransform`, `SetThirdPerson`, `ClearThirdPerson`, `LateTick`), which `PlayerCamera` implements.

## Words

| Word | Means |
|---|---|
| **Owner** (`IsOwner`) | The machine that controls the character: the player's own machine, or the server for an NPC. Runs movement (KCC), aim, the brain. |
| **Local player** (`IsLocal`) | `IsSpawned && IsOwner && Brain.IsPlayerControlled`: "this is me". Camera, input, HUD, `LocalPlayer`, 2D gun sounds, first-person body. Never true for an NPC. |
| **Remote copy** | Any other machine's copy: plays back synced state (motion, aim, seat, ragdoll pose). |
| **Server** | Validates requests (shots, use, seats), writes server state, simulates ragdolls and vehicles. |

## The brain seam

- **`ICharacterBrain`**: `bool IsPlayerControlled` and `CharacterIntent Think(float dt)`. A component on the root; one per character.
- **`CharacterIntent`**, in three groups. **Body**: `Move`; `Look` (`LookMode.None`; `Delta` with `LookDelta`, like a mouse; `At` with absolute `LookYaw`/`LookPitch`, for an AI aiming *at* something); held `Jump`, `Run`, `Crouch`. **Hands**: this-frame `Interact` (use; seated: get out, or take the wheel if you're a passenger in a runaway: its driver was pulled out and it's still rolling), `Throw`, `Family` (1-4: that mod gun family in hand, or its next form if already in hand; 0 = none), `Holster`, `SwitchWeapon` (next family); held `Fire`, `Aim`. **Driving**: `Drive`, a `DriveIntent` (`Throttle`, `Steer`, held `Brake` (double-tap parks), `Drift`, `FreeLook`, `Jump` (hold to charge), `Boost` (each press a burst); this-frame `Headlights`), read only in the driver's seat. Default = do nothing. An AI driver fills `Drive` the same way.
- **`CharacterControl`** (plain class): applies an intent by mode: on foot, driver, passenger, knocked down (look only, trigger released). Same rules for every brain. Skips weapon input when there's no `CharacterShooting`.
- **Player brain**: `PlayerInputRouter`. Owns the controls, pause and cursor; returns an empty intent while paused or in a menu. See Input below.
- **NPC brain**: e.g. `DummyNpcBrain`: targets the nearest live claimant within `Engage Range`, turns to face it (`LookMode.At`), closes to `keepDistance` (it doesn't walk while standing on a vehicle), aims when facing and in sight, fires in bursts, moves to the next family when one runs dry. With no claimant in range it stands still. Targeting players is disabled on purpose for now (commented out in `FindTarget`).

## Input (the player)

`Input/PlayerControls.inputactions` has three action maps, named for who is acting:

| Map | On when | Actions |
|---|---|---|
| `Character` | On foot, or riding as a passenger: your body and hands | Move, Look, Jump, Sprint, Crouch, Interact, Throw, Fire, Aim, Gun1-4, Holster, SwitchWeapon |
| `Driving` | In the driver's seat (`CharacterMode.Driver`) | Drive (W/S throttle, A/D steer), Look, Brake, Drift, FreeLook, Headlights, Exit, Jump (Space), Boost (Q) |
| `UI` | Always (Pause lives here) | Pause, navigation |

- `PlayerInputRouter.Think` picks the map from `CharacterRiding.Mode` each frame (`UseMap`: only one of Character and Driving is enabled, so the two can share keys), and `PlayerInputReader.ReadCharacter` / `ReadDriving` turns that map into a `CharacterIntent` (Driving fills `Drive`, `Look` and `Interact` from Exit).
- A button held while the map switches reads as released in the new map until it's pressed again. Value actions (Move, Look, Drive, SwitchWeapon) are read as held, so W held as you get in should drive at once (from the action types; not tested in Play mode).
- HUD key icons come from two live actions, `InteractAction` and `ThrowAction` (Character map), looked up once, when the input first exists. "Get out" shows the Interact key. `ExitAction` (Driving map) is exposed, but the HUD doesn't use it.
- `PlayerControls.cs` is generated from the `.inputactions` asset: change the asset, not the class.

## Switched parts

| Marker | Runs on | Examples |
|---|---|---|
| `IOwnerOnly` | The owner | `CharacterAim`, NPC brains |
| `ILocalPlayerOnly` | The local player only | `PlayerInputRouter`, `PlayerCamera` |

- Plain MonoBehaviours, **unticked in the prefab**. `CharacterRoot` switches them on at spawn and off at despawn. Do setup in `OnEnable`, cleanup in `OnDisable`.
- A non-player-controlled character with `ILocalPlayerOnly` parts logs an error naming them; they stay off.

## Frame order (`CharacterRoot`, execution order -90)

- **Update**: if the brain is switched on here, `CharacterControl.Tick(Brain.Think(dt))`, before the parts' own Updates.
- **LateUpdate**, in order:
  1. Where the body is: `Movement`, `Riding`.
  2. Where it's looking: `Aim`.
  3. The body: `Locomotion`, head aim, `UpperBody` (skipped while limp); `HitReaction` (the flinch; reset while limp); then `Ragdoll`.
  4. The eyes: `Sightline`.
  5. The camera (`View`, local player only), then the gun and hands (`WeaponPose`, or `LimpTick` while limp).

## Synced state and authority

- **Motion** (owner writes, every frame, via `CharacterMovement`): movement and aim as one `CharacterMotion`.
- **Teleport** (`CharacterMovement.ServerTeleport`): the server asks the owner, which moves at its next physics step (off any deck, stopped) and snaps everyone with `NetworkTransform.Teleport`. Seated, it waits until the character is out.
- **Held** (server writes, `CharacterInteraction`): the object in the character's hands.
- **Seat** (server writes, vehicle seating through `ISeatOccupant`): which vehicle seat.
- **Ragdoll** (server writes): see the ragdoll doc.
- **Life** (server writes, `CharacterLife`): Alive, Downed or Dead. See "Living, going down, dying" below.
- Shots: the owner predicts, the server validates (`ShotValidator`: origin and fire rate; the form's shot type: what the shot claims). One message for every shot type (`ShotPayload`: `FireServerRpc` up, `ShotClientsRpc` to everyone else). Server-owned shooters take the host path.
- **Loadout** (`CharacterLoadout`): one `FamilyState` per mod gun family (server writes: form, unlocked forms, ammo pool, serial) and the family in hand (owner writes, so switching is instant). Form changes are owner requests (`FormServerRpc`); a new serial rebuilds that family's `ShotValidator`, and the gun morphs (put away, draw).
- **Ammo**: no magazines, no reloading. The server spends a round from the family's pool for every accepted shot; the owner shows the synced pool minus its own shots not yet counted (reset when the server refuses one for firing too fast or an empty pool, or 1 s after the last shot; other refusals wait for that timeout).
- `CharacterRoot.ServerRefuseWhileDown` refuses use, throws, shots and form changes from a downed character.

## Prefabs

| Prefab | What | Network Prefabs list |
|---|---|---|
| `Character` | The base: body and Ragdoll Wizard setup, KCC, every shared part, `CameraRig/YawPivot/PitchPivot` with its `EyePoint`. No camera, input or brain. Never spawned. | No |
| `Player` (variant) | + Player Input Router, Player Camera, `Main Camera` under `PitchPivot`. The NetworkManager's player prefab. | Yes |
| `NPC_Dummy` (variant) | + Dummy Npc Brain; `Organic` + `CharacterFood` (claimants can eat it); Loadout `Draw On Spawn` ticked (armed). | Yes |

Change something every character shares in `Character`; it flows to both variants. `CharacterLoadout.Draw On Spawn` is off in `Character`, so the player spawns holstered; NPCs tick it and draw `Spawn Family` (default 1, Rifle). Every character carries the same `Mod Gun` asset (`Data/Weapons/Mod Gun.asset`).

## Weapons: the mod gun

- `ModGun` (Combat/Data): four families (Shotgun, Rifle, Minigun, Launcher), each a list of forms (Rifle's base is the Tri-Lancer: a three-round burst, below; Launcher's second is Gravity Well and its third Zero-G Shell: lobbed shells that leave a field where they land, via a `Spawn On Impact` effect with its `Prefab` and `On Ground`, see `world-bodies.md`); form 0 is the base, unlocked at spawn, the rest are mods. Every form is a plain `WeaponDefinition`: what every gun has is grouped (`Firing`, `Handling`, `Damage`, `Recoil`, `Punch`, `Holding`, `Sway`, `Kick`, `Fx`, `Sound`; one class each in `Combat/Data/WeaponSettings`), and what one shot is, with the settings only that kind of shot has, is its `Shot` (below). Families are invisible to forms, so `ShotValidator`, `CharacterWeaponPose` and `CharacterWeaponFx` never see families. `CharacterShooting` does: it keeps a validator and an ammo count for each.
- Each family has its own ammo pool (`Max Carried`, `Start Carried`), shared by its forms. Every shot takes one round.
- **Recoil** (`CharacterAim.AddRecoil`, from `CharacterShooting` on each shot): the kick goes into the aim angles themselves, eased in (`Recoil Snappiness`), so the pitch limits stay whole. What it moved is owed back and settles at the weapon's `Recoil > Return Speed` (per form: low on heavy guns, so the kick hangs and quick shots climb; 0 = the kick stays; everything owed settles at the latest shot's speed); pulling the mouse against it pays it back, so it never pulls past where you've aimed. The synced aim includes it, so others see your kick. Its left/right is one roll per shot (`CharacterShooting.ShotSide`, -1..1, × `Recoil > Yaw`), shared with the held gun's kick. **Jolt** (`PlayerCamera.Punch.cs`, your own shots, first person): the form's `Punch > Jolt Pitch` / `Jolt Yaw` spring the camera up and to the recoil's side and back (`Jolt Frequency` / `Jolt Damping`; `Jolt While Aiming` 50% on `PlayerCamera`). It only moves what you see: shots aim from `ICharacterView.AimView`, the camera without the jolt (punch and speed shake are still in it), so a gun can feel heavy without costing accuracy. F3 → your character → Gun shows the kick and the jolt.
- **Holding is all procedural**: no hold or aim clips and no Upper Body Animator layer. The Animator does need a fingers-only `Hands` layer (error if missing); `CharacterWeaponPose` drives its weight. `CharacterUpperBodyAnimation` squares and pitches the chest (bladed by `bladeAngle`); `CharacterWeaponPose` places the gun from the form's `Holding` (hip and ADS positions) and puts both hands on the model's points (handle via Hand Socket, `Left Hand Grip`; none = one-handed, the left arm keeps the locomotion clip). Any gun shape works without new animation. The gun is placed from the eyes, which are stabilized on foot (`CharacterSightline.Stabilize.cs`), so the animation's bounce doesn't reach it; its bob is from code instead: a figure-eight in step with the stride clock (`Bob Height` 1 cm, `Bob Side` 0.5 cm at a run; half walking, `Sprint Bob` × at a sprint, `Bob While Aiming` 10%). Each shot kicks the gun (`WeaponKick`, every machine, looks only) with two springs (`Core/DampedSpring`: Frequency in Hz, Damping 1 = no rebound, lower = it swings past rest; each kick's number is where one shot alone peaks, quick shots add up): the **turn**, up by the form's `Kick > Pitch`, left/right by up to `Yaw` (the way `ShotSide` says), a random twist up to `Roll`, at its `Frequency` / `Damping`, scaled hip to ADS by `Kick Tilt Hip Ads` and capped at `Kick Max Turn` (30°); and the **push back**, `Kick > Back` metres, springing `Kick Back Speedup` (1.5) × faster, so the gun hits the shoulder before the muzzle rises, and whole when aiming. On the shooter's screen the turn goes the same way as the camera recoil; other machines roll their own side and roll (not synced). It stops dead when the body goes limp.
- **Hitboxes, per limb** (`CharacterRagdoll.Hitboxes.cs`): made at startup on every machine from the ragdoll's colliders (hips, spine, head, arms, legs), plus a box per hand and foot, each a child of its visible bone on the Hitbox layer, so they follow the animation standing and the ragdoll down. Damage: head 2.5×, hips and spine 1×, limbs 0.75×; limbs get 10 cm extra server slack, the head 5 cm (they differ most between machines). `Hitbox.Part` says which part was hit. No other Hitbox belongs on a character (a warning names a leftover).
- **Shot types** (`Combat/Shots`): each form's `Shot` is picked from a dropdown (`[SerializeReference]`, drawn by `PickTypeDrawer` via `[PickType]`): `Hitscan Shot` (instant rays; pellets, spread, On Impact, optional force cone), `Projectile Shot` (pellets, spread, On Impact; flight, `Hit Damage`) or `Wave Shot` (the cone is the shot; its look). A shot type does four steps (`ShotType`): `OwnerFire` (trace or spawn locally, show it, fill the message), `ServerCheck` (is the message well formed for this type: pellet count, directions; no round spent if not), `ServerFire` (after the round is spent: damage, pushes, cone, projectiles) and `Present` (everyone else). It reaches the character only through `IShooter` (`CharacterShooting.Shots.cs`), since Combat can't see Characters; `CharacterShooting` keeps the trigger, cadence, ammo, recoil and events, the same for every type. One instance per asset, shared by every holder: no per-shot state in its fields. A new kind of shot is a new `ShotType` class; nothing in `CharacterShooting` or `CharacterWeaponFx` changes. Each type shows its own shot (tracers and impacts in `HitscanShot`, the wave in `WaveShot` via `ConcussionWave.Of(shooter)`, one wave per shooter, projectiles in `ProjectileSystem`), from the muzzle this machine sees (`IShooter.MuzzlePosition`); `CharacterWeaponFx` only does what every gun has: muzzle flash, gunshot, and tracking the muzzle.
- **Impact effects** (`Combat/Impacts`): what a pellet does where it lands, besides its damage: the shot's `On Impact` list (hitscan and projectile), each slot picked from a dropdown: `Push Effect` (shoves what it hit: `Impulse` on props, `Character Impulse` on characters), `Blast Effect` (an explosion: `Radius`, `Launch Speed`, `Lift`, `Max Speed`; hurts with the weapon's Damage, falling off to the edge, and knocks down) and `Spawn Effect` (leaves a networked prefab, `On Ground` stands it on the ground below). Server only, after the damage, in list order, at an `Impact` (point, normal, direction, collider, range falloff, attacker): hitscan pellets where the server's re-cast lands, projectiles where the server's copy hits. A projectile's `Hit Damage` (on by default) is its damage to what it hits directly; the Launcher turns it off, so its Blast does the damage. Forms: hitscan forms a Push each; Launcher a Blast; Gravity Well and Zero-G Shell a Push and a Spawn. A new effect (Ignite, Freeze...) is a new `ImpactEffect` class, and every shot with a list can take it.
- **Stopping power** (`Character Impulse` on a Push effect, N·s per pellet, falling off with range like damage): shots shove characters instead of pushing them like props (`ImpactPhysics` → `IShotShove` → `CharacterRagdoll.Shots.cs`, server). Standing: every hit flinches; shoves adding up past `Stagger Speed` (1 m/s, about half a second) stagger: slid back along the shot with little control for `Stagger Time` (0.4 s), applied by the owner (`CharacterMovement.ServerShove` → `ShoveOwnerRpc`; `Stagger Control`, `Stagger Decel` in MovementSettings); past `Knock Over Speed` (4 m/s), knocked down along the shot. Legs and feet count 1.5× toward a knockdown, arms and hands 0.6×, the head 0.75×. Forms: Concusser 0 (its force cone shoves instead), Tri-Lancer 30 a round (90 a burst), Torrent 18, Launcher 0 (its blast knocks down; Gravity Well's pull takes characters instead). Down or dead, the shove goes to the physics skeleton. F3: the ragdoll's Shot shove row (last shove, part, result).
- **Being hit**: `IHitReactor` (Combat) beside a Health is the one door for how hits look. Bullets and projectiles call `Flinch` on every machine (cosmetic, from the hits each machine already gets) and show the body's own `HitFx` (`SurfaceFx`: Flesh, Claimant Goo) instead of the weapon's world impact (with `Fx > Impact On Bodies`, the weapon's as well, the body's sound only: the Tri-Lancer's plasma burst on flesh); `CharacterHitReaction` (on Character): the chest springs away from the hit after the upper body is posed (gentler for your own body); being pushed and knocked down is the ragdoll's (`IWorldBody`, see `world-bodies.md`). Claimants: lumps and nearby tentacles kick (`ClaimantMass.Flinch`).
- **Burst** (`Firing > Burst Count`, `Burst Interval`; the Tri-Lancer: 3 rounds 0.07 s apart, a burst every 0.45 s): one pull fires the rounds, and the burst finishes even if the trigger is let go; it stops if the gun changes, is put away or runs dry. `Interval` is then start of burst to start of burst. Each round is a whole shot (its own message, round, damage, recoil, kick, punch), so the recoil stacks over a burst. The server's rate check holds a whole burst (`Burst Count` + `Burst Allowance` tokens) and refills `Burst Count` per `Interval`. Any shot type.
- **Homing** (`Projectile Shot > Homing`; off at `Turn Rate` 0; the Hornet Drill): as it fires, the shooter's machine picks the hitbox nearest the crosshair (within `Angle` and `Range`, no wall between; `HomingSettings.PickTarget`) and sends it with the shot. Each machine flies its own copy to its own copy of that target (`HomingFlight`), and the server's does the damage, so on a moving target a hit can show a little before or after it counts. The flight: it steers for a point beside the target, as far to the side as its aim was off (at most `Overshoot`; kept nearly level, or most orbits would hit the ground); within `Pull Distance` the target's `Pull` takes over and `Drag` and `Settle` shrink the orbit until it lands (well aimed: straight in; sloppy: one to two and a half circles, 1 to 2 s; gone after `Orbit Time`). With no target, or once it dies or is lost, it corkscrews wider and wider (`Spiral …`; from the muzzle at `Spiral After` 0; each its own width, coil and way round and wavering as it goes by `Spiral Chaos`, drawn from the shot's direction so every machine flies the same one), so with nothing to home on it lands a few degrees off the crosshair. That's the real path, not only the look. Never picked: the shooter, vehicles and props (only the Hitbox layer is searched), and, for a player's shot, other players (`IsPlayerObject`); a bolt circling near them can still hit them.
- **Refraction** (`Projectile Shot > Refract`; off at `Shards` 0; the Prismatic Lancer): at its first hit the bolt does its damage and `On Impact` as usual, then ends in `Shards` new projectiles (`ProjectileSystem.Refract`), fanned within `Spread` round its bounce, or straight on behind a body (anything with an `IHitReactor`; the truck and props are bounced off). A shard does `Shard Damage` and nothing else (no push, so no stagger), and bounces, or goes through a body, `Bounces` more times. Nothing extra is sent: each machine flies its own, the fan drawn from the shot's direction (`ShotDraw`), and the server's do the damage; off something moving, copies can part ways. Shards show the weapon's impact at every bounce but only sound on bodies.
- **Projectile trails**: a projectile's visual may carry a `TrailRenderer` (the Launcher shell). When it lands, the bolt goes at once (meshes hidden, particles cleared) and the trail stays and fades where it is for its `Time`, then goes back to the pool (`ProjectileSystem.Kill`).
- **Plasma streaks** (`PlasmaStreak` on a LineRenderer, `Hotshot/Plasma Streak` shader; the Tri-Lancer): `Life` 0 = a bolt's tail, `Length` long at any frame rate, growing out of the muzzle and gone when the bolt lands; `Life` above 0 = a muzzle spear pointing ahead that fades over it (the effect needs a particle system that outlasts it, since the pool goes by particles). Colours and how ragged it is are on the material (`Lancer Plasma`).
- **Explosion** (`FX_Explosion`, the Launcher's `Fx > Impact`): a chunky cartoon fireball. `Hotshot/Fireball` draws each particle as a lumpy ball in hard colour bands that cools and breaks up with age (`Explosion Fire`; `Explosion Smoke` is the same shader with `Lit` 1); its particle systems must send the custom streams UV, StableRandom.x, AgePercent. `Hotshot/Shock Ring` shows the blast's edge: the Ring's Start Size is twice `Blast > Radius` (3.5 m), so change them together.
- **Field shells' impacts**, short, as the field takes over: `FX_Impact Gravity Well`, an implosion (a violet ring and streaks snap in, then a dark pop with a bright rim), and `FX_Impact Zero-G`, a cyan bubble that swells and bursts, with blobs that drift up. Both forms tick `Impact On Bodies`, so a direct hit shows it too. `Hotshot/Shock Ring` draws the rings and the bubble, `Hotshot/Fireball` the pop and the blobs.
- **Minigun's muzzle** (`FX_MuzzleFlash Torrent`): a crackle of blue energy, no fire: a white-blue pop, ragged prongs (4; `PlasmaStreak` with `Random Roll`, so each shot turns them; `Minigun Arc`) and a cyan spark or two. The light is copied by the Core's particle (its Lights module), so it goes out with the pop while the sparks live on. Colours by family so far: Rifle yellow, Minigun blue.
- **Hornet Drill's look**: many thin, live things rather than one stream. `Hornet Bolt`: a short white-hot needle (`PlasmaStreak`), a small glow and a ragged blue trail (`TrailRenderer` with `Hotshot/Plasma Streak`, `Hornet Trail`), so the orbits read as curves; when it lands the needle and glow go at once and the trail fades. `FX_MuzzleFlash Hornet`: the Torrent's at about 60%, with 2 prongs. `FX_Impact Hornet`: a pop, 4 jagged arcs and a couple of sparks, small because up to 14 a second land on one target; on bodies too (`Impact On Bodies`), and no bullet hole.
- **Tracers** (`Tracer`): `Length` 0 = the whole line from gun to hit for `Duration`; above 0 = a streak that long flying there at `Speed` (`Tracer Minigun`, the Torrent's; `Hotshot/Plasma Streak`). Only looks: hitscan has already hit when it leaves.
- **Shotgun and Launcher muzzles**: `FX_MuzzleFlash Concusser`, a red ring snapping out from the barrel, a hot pop and a fat burst to each side (its wave is wide and flat). The Launcher's three share a shape (a chunky puff, a ring, a couple of drifting blobs) and take their shell's colour: `FX_MuzzleFlash Launcher` orange with a tongue of flame and smoke, `FX_MuzzleFlash Gravity Well` violet, with streaks sucked in before it pops, `FX_MuzzleFlash Zero-G` cyan, with blobs that float up. `Hotshot/Fireball`, `Hotshot/Shock Ring` and `Hotshot/Puff`; each light is copied by a particle, like the Minigun's.
- **Bullet hits** (all `Hotshot/Fireball`; kept small, since a shotgun plays one per pellet): bodies show their `SurfaceFx`'s `Impact Prefab`: `FX_Hit Flesh`, a blood spray (streaks, drops, mist; `Hit Blood`, `Hit Blood Mist`), or `FX_Hit Goo`, a wet black-violet splat with falling droplets (`Hit Goo`, whose `Shine` is the wet highlight). No marks. Anything else gets the gun's `FX_Impact`: a puff of dust and grit (`Impact Dust`) and a bullet hole, which stays as long as the prefab's undrawn `Keep Bullet Hole` particle lives (2 s), because the pool takes an effect back when its last particle dies. On something that moves (a crate, the truck) the impact and its hole move with it (`FxPool.Follow`): a projectile knows what it hit, and for hitscan each machine looks for its own copy within 0.3 m of the reported point (`HitscanShot.FindMoving`; nothing extra is sent).
- **Soft particles** (`Hotshot/Puff` shader): a round particle with no texture, `Additive` for glow and fire, off for smoke; `Lumps` breaks up its edge so overlapping puffs billow (give them a random start rotation).
- **Effects are pooled** (`FxPool`, Core): muzzle flashes, tracers, impacts and projectile visuals are reused, not created and destroyed per shot. A particle effect goes back when its particles finish, so **no system in an effect prefab may loop** (the pool warns), and its Stop Action is ignored. A tracer goes back after its Duration (a flying one when it arrives), a projectile visual when it lands, an impact after at most 3 s. A copy whose parent is switched off (a holstered gun) goes back at once; one destroyed with its parent is replaced. Console: `fx`.
- **Force cone** (`Shot > Cone` on hitscan and wave forms: `Length`, `Angle` side to side, `Aspect` height to width, `Speed`, `Lift`; the Concusser: 8 m, 60° by 24°): with each shot the server shoves everything in an oval cone from the eye, hardest point-blank, nothing at the far end, walls shield (`Combat/Shots/ForceCone.cs`). Characters, teammates too, take it as stopping power (a person point-blank at 7 m/s: down), or with `Knocks Down` (the Concusser) go straight down wherever it catches them, thrown by the same falloff (point-blank they fly, at the far end they crumple); props, claimants and the vehicle as a push for their mass, up to `Cone > Max Speed`. Not the shooter, not the vehicle they sit in. A hitscan form's cone comes on top of its pellets.
- **Wave forms** (`Wave Shot`; the Concusser, Shotgun's base): no pellets, the cone is the shot. The owner sends only the way it went (one round); the cone also does `Damage > Amount` by the same falloff to whatever has Health (no hitbox multipliers, no friendly fire). Its look, on every machine, from the shooter's eye (the cone that hits): `ConcussionWave` (Combat/Presentation) sweeps a thick red wedge the cone's shape out over `Sweep Time`, bright at its leading face and edges, rough-edged with an uneven front, shimmering the world behind it, leaving a trail that fades from the muzzle outward, with a flash where it passes through surfaces (`Material`, the `Hotshot/Concussion Wave` shader, a volume read against the depth texture, so it shows side-on and fired point-blank at the ground); and, as the wave gets there, a dust cloud and grit kicked up along the shot wherever the cone meets the ground or walls (`Dust Material`, the `Hotshot/Dust` shader: lumpy puffs of every size, shaded by the sun and sky, thinning into wisps; a fan of rays across the cone finds the spots; both burst out and brake hard by drag; how much, how big and how it moves: `Dust` on the wave shot, read each shot). The shooter's camera punches on each shot (`Punch > Fov`, `Shake`, `Time`, any form; `PlayerCamera.Punch.cs`), separate from recoil.
- **Kick** (`Self Launch Height`, the Concusser's 1.5 m): in the air, every shot throws the shooter back against it, as hard as it takes to rise that high from a shot straight down; on the ground, nothing. Applied by the owner (`CharacterMovement.OwnerLaunch`, dropped if grounded on the next physics step), on top of their movement; upward it stops a fall, so shooting down keeps lifting (ammo is the limit).
- **Files**: `Data/Weapons/Mod Gun.asset`, surfaces in `Data/Weapons/Surfaces/`, forms in `Data/Weapons/Forms/`; the model (`Gun Model Full`), `Launcher Shell`, `Tracer` in `Prefabs/Weapons/`; their materials in `Materials/Weapons/`; sounds in `Audio/Clips/Weapons/`.
- Controls: 1-4 a family; the same key again its next unlocked form; X holsters; scroll steps through the families.

## Living, going down, dying

`CharacterLife` (Characters/Body), on the server. Health is `Health` (Combat), synced; `ServerHeal` brings it back.

```
Alive ──0 health──▶ Downed ──revived──▶ Alive (30 health)
  │  (NPCs: straight to Dead)  └──bled out / killed / nobody left standing──▶ Dead
Dead ──5 s (players)──▶ Alive at the PlayerSpawn, full health
Dead ──60 s (NPCs)──▶ despawned
```

- **Downed** (players only): pulled out of any seat (a driver's truck rolls on as a runaway), the ragdoll kept down (`ServerKeepDown`), look only, the camera on the body. Health is 0, so shots do nothing more. `Bleed Out Time` (30 s) counts down, paused while someone revives.
- **Revive**: a teammate holds Interact on the body (`CharacterRevive`, an `Interactable` with `IsHeldUse`: `CharacterInteraction` tells the server when Interact is let go or they look away). `Revive Time` (3 s); stops if the reviver goes down, sits, or drifts more than 1 m past the prompt's range. One reviver at a time.
- **Nobody left standing** (every player downed or dead, or playing alone): the downed die at once.
- **Dead**: the ragdoll's Dead phase. Players respawn after `Respawn Delay` (`ServerRespawn`: a teleport to free ground at the PlayerSpawn); NPC bodies go after `Corpse Time`, or at once if they fall out of the world. A downed player whose body falls out of the world dies.
- **Regeneration**: alive and unhurt for `Regen Delay` (6 s), health comes back at `Regen Rate` (5/s; 0 turns it off). NPCs too.
- The HUD shows all of it (`ui.md`): the clocks are synced in `LifeNet` (state, bleed-out end or paused time left, who's reviving and since when, respawn time), written whenever any of it changes.
- **Impacts hurt**: hard landings, hitting the ground or a wall while knocked down (thrown, dropped by a Zero-G field), vehicle hits, crashes while seated (`CharacterRagdoll.Impacts.cs`, see `ragdoll-system.md`).
- Not yet: claimants eating the downed (players have no `CharacterFood`).
- F3: the tag shows DOWNED (seconds left, on the host), REVIVING with progress, DEAD; the sheet's Life row says when healing starts, who is reviving, when they respawn. Console: `kill` (a player goes down; again to finish), `revive`.

## What a character needs

| Tier | Parts |
|---|---|
| Required (a missing brain or `CharacterMovement` logs an error on spawn; `CharacterMovement` brings the motor by `RequireComponent`) | `CharacterRoot`, `NetworkObject`, a brain, `KinematicCharacterMotor`, `CharacterMovement` |
| Should have | `Health` (to be hurt), `CharacterAim` (facing), `CharacterSightline` (eyes, line of sight; also needed by `DummyNpcBrain`), `CharacterLocomotionAnimation` (also finds the head bone) |
| Should have, for dying | `CharacterLife` beside the `Health` (going down, dying, revives, respawn, regeneration) and `CharacterRevive` (the "Revive" prompt; needs `CharacterInteraction` on the reviver). Without `CharacterLife` they can't die, and spawning warns |
| Optional, one at a time | `CharacterHitReaction` (flinch, blood, knockdown from blasts), `CharacterFootstepSounds`, `CharacterInteraction`, `CharacterRiding`, `CharacterRagdoll`; `CharacterFood` with an `Organic` beside it (needs `CharacterRagdoll`) to be food for claimants |
| Weapons, all or none | `CharacterShooting`, `CharacterLoadout`, `CharacterWeaponPose`, `CharacterWeaponFx`, `CharacterUpperBodyAnimation`. Tied by `RequireComponent`; remove in the order WeaponFx and UpperBody, WeaponPose, Shooting, Loadout |

Non-human limits: the head bone and ragdoll pelvis come from a humanoid Animator (both have fields to set by hand on a generic rig); the ragdoll assumes a Ragdoll Wizard (person-shaped) body; KCC is an upright capsule only; `CharacterLocomotionAnimation` drives fixed parameter and state names. An unarmed character has no attack (melee doesn't exist yet).

## Making a new NPC type

1. **Brain**: a MonoBehaviour in `Npc/Brains/` implementing `IOwnerOnly` and `ICharacterBrain`, with `IsPlayerControlled => false`. `Think` returns a `CharacterIntent`; aim with `LookMode.At`. Read the character through `CharacterRoot` (`Aim`, `Sightline`, `Shooting`...). It runs on the server only.
2. **Prefab**: a variant of `Character` (or of an existing NPC). Add the brain, **unticked**. Remove the parts it doesn't need (see the tiers above). Never add `ILocalPlayerOnly` parts.
3. **Register** it in the NetworkManager's Network Prefabs list.
4. **Spawn on the server**: `Instantiate`, then `NetworkObject.Spawn(destroyWithScene: true)`. No ownership change: the server owns NPCs. For testing, the console (` to open): `spawn npc` (at the crosshair, e.g. on a truck bed), `remove @e[type=npc]`. `NpcConsole` takes the first prefab in the list with a `CharacterRoot` and a non-player brain.

## Setup pitfalls

- **Paste Component Values from another prefab copies object references as they are**, so fields can end up pointing into *that* prefab. Seen: Player Camera driving the old prefab's camera, so the view stopped following the head. Re-assign references to the prefab's own children.
- Switched parts left ticked start on every machine (Unity runs `OnEnable` before ownership is known).
- One camera and one audio listener per machine: only the local player's `PlayerCamera` turns its camera on.
- Prefab overrides can hide a script's defaults: `NPC_Dummy` once had Engage Range 1 m, so NPCs targeted nothing.

## Debugging

- **F3** (debug overlay, `CharacterDebugSubject`): per character (you, client N, NPC): ragdoll phase and sync, role on this machine; eye stabilization (how far the eyes are held from the head, "at reach" when the neck is stretched); buttons Knock down, Refill ammo, All forms.
- **Console** (` to open, editor and debug builds; `console-commands.md`): `knockdown @s`, `give @s ammo|forms`, `tp`, `spawn npc`, `remove @e[type=npc]`, `kill` (a player goes down; again to finish), `revive`.
- Errors to look for: `[CharacterRoot] ... no brain`, `no CharacterMovement`, `has player-only parts`; `[PlayerCamera] ... no Player Camera assigned`; `[CharacterSightline] ... no head bone`.
