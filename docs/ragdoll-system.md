# Ragdoll system

How the character ragdoll works, for players and NPCs alike: knocked down by vehicles, crashes and falls; networked; ready for an active (euphoria-style) ragdoll later. Code: `Assets/Hotshot/Scripts/Runtime/Characters/Body/CharacterRagdoll*.cs` (assembly `Hotshot.Characters`; one component, split into partial files by concern). NPCs use it unchanged.

## In one paragraph

The **server** (the host) decides when a character goes down and **simulates** every ragdoll. It simulates the vehicles, so hits are checked against the real truck, the body touches the real truck, and every machine sees the truck and the body with the same delay. The owner only reports hard landings. The physics lives in a separate, invisible **physics skeleton** outside the character, built at startup from the Ragdoll Wizard setup on the visible bones. While down, the server's visible bones copy the physics skeleton. Clients never simulate, the owner included: they get a small reliable **phase** (down or up, which knockdown, where they got up) plus an unreliable **pose stream** at the network tick, and play it back slightly behind, interpolated. The owner moves its root (its NetworkTransform) along the ground under the played-back body, so the root, the hitbox and the eyes are always where the body is. The server refuses requests from a downed character. Getting up finds room to stand and blends from the fallen pose into the animation. NPCs are server-owned, so for them the server is also the owner.

## Files

| File | What's in it |
|---|---|
| `CharacterRagdoll.cs` | Fall and get-up tunables, setup (Awake, spawn, despawn), the per-physics-step and per-frame drivers, `ServerKnockDown`, `ServerGetUp`, `FollowBody`; for others: `Pelvis`, `ServerDownPelvis`, `PhysicsMass`, `ServerPinDown` |
| `CharacterRagdoll.Triggers.cs` | What knocks you down (server checks; the owner reports hard landings with `RequestLandingRpc`), and their tunables |
| `CharacterRagdoll.Hitboxes.cs` | Per-limb hitboxes made from the ragdoll's colliders, plus hands and feet (see `character-system.md`) |
| `CharacterRagdoll.Shots.cs` | Shots' shoves (`IShotShove`): flinch, stagger, knockdown, by body part |
| `CharacterRagdoll.Impacts.cs` | Damage from impacts: limp impacts, hard landings, vehicle hits, crashes while seated (see below) |
| `CharacterRagdoll.Phases.cs` | `SetPhase` (the only place phases switch), Enter/Exit per phase, `ResetToUp`, the invariant checks |
| `CharacterRagdoll.Skeleton.cs` | Building the physics skeleton, switching it on (with launch, tumble, flail) and off, copying it to the visible bones |
| `CharacterRagdoll.Safety.cs` | Ground queries, room to stand, last safe place, out of the world (all on the server) |
| `CharacterRagdoll.Net.cs` | The synced phase (`RagdollState`, server-written), `RemoteReconcile` on clients, `IsDownSynced`, the owner's root teleport |
| `CharacterRagdoll.Pose.cs` | The pose stream: packing, the server sending once per tick, buffering and playback on clients |
| `CharacterRagdoll.Body.cs` | Being pushed by shots, blasts and fields (`IWorldBody`, see `world-bodies.md`) |
| `CharacterRagdoll.Debug.cs` | What the F3 overlay shows (`DebugPhase`, `DebugRows`), each machine's role, and `ServerDebugKnockDown` (the console's `knockdown`, the overlay's button) |
| `CharacterLife.cs` | Going down, dying, revives and respawning (see `character-system.md`); drives `ServerKeepDown`, `ServerRevive`, `ServerDie`, `ServerRespawn` |
| `CharacterFood.cs` | Makes a character edible (NPC_Dummy): connects claimants' eating to the ragdoll (see below) |
| `Characters/Debug/CharacterDebugSubject.cs` | The character's F3 sheet and console target |

## Phases

```
Up ──knockdown──▶ Down ──settled──▶ GettingUp ──blend done──▶ Up
                    ▲                    │
                    └── knocked down again (clients only: they can lag a whole get-up)
Any of them ──died──▶ Dead ──respawned──▶ GettingUp (a teleport)
```

- **Up**: the Animator drives the body; the physics skeleton is off (costs nothing).
- **Down**:
  - Server: Animator off, physics skeleton on and launched, visible bones copy it, the character drops what they carry.
  - Clients: Animator off, bones play back the server's pose.
  - The owner, as well: motor off, deck forgotten, the root follows the body, input is look-only. For the local player only, the camera orbits the body (cut, no blend).
- **Kept down** (`ServerKeepDown`, a downed player): Down, but it doesn't get up by itself; from Up it drops at the speed it had, from GettingUp it falls back (the one time the server goes GettingUp → Down). `ServerRevive` gets up at once from where it lies, without waiting to settle. Falling out of the world while kept down only sets `ServerOutOfWorld` (CharacterLife then kills them).
- **Dead** (`ServerDie`, from `CharacterLife`): limp like Down, but it never gets up by itself. From Up or GettingUp it drops at the speed it had (a new knockdown number); from Down the body just carries on. Shots, blasts and fields still move it. While it moves the pose streams as usual; once every bone is asleep it's sent once more, reliably, then nothing. A late joiner asks for it (`AskForPoseServerRpc`). A player's ends with `ServerRespawn(at)`: GettingUp at a free spot on the ground there, as a teleport (everyone snaps, no blend). Clients follow from Dead to GettingUp like from Down. An NPC's ends when it's despawned (`ResetToUp`).
- **GettingUp**: the fallen pose is saved, the physics skeleton goes off (server), the owner's motor comes back at the get-up spot the server chose (teleporting the NetworkTransform if flagged), the Animator comes back, and over `Blend Time` the bones blend from the fallen pose into the animation. The local player's camera cuts back to first person and the eyes snap to the head.

Rules:
- Every switch goes through `SetPhase`: Exit (old) then Enter (new). Everything a phase toggles is in those, never elsewhere. Disallowed switches are refused with an error.
- `ResetToUp` is the one exception: on despawn, straight to Up with no rules or sync.
- **Stunned** (`ServerStun(seconds)`, see `world-bodies.md`): standing, they go limp at the speed they had; down, they don't get up and `Max Down Time` waits.
- **Frozen** (`ServerSetFrozen`, `CharacterRagdoll.Frozen.cs`; see `world-bodies.md`): down the same way, but welded stiff in the pose they had, sliding, with no flailing. They stay down until they thaw.
- **Pinned down**: while something holds the character (`ServerPinDown(seconds)`, from `CharacterFood` when a claimant has it), Down doesn't move on to GettingUp.
- **Invariants** (every frame): Animator on/off per phase, physics skeleton on only on the server while down, every physics bone simulated with its collider on, not seated while down, the owner's motor off while down and on while getting up, the owner's root within 1.5 m of the pelvis while down. Each broken rule logs one error per phase.

## Knockdown triggers (server, every physics step while up)

| Trigger | Condition | Launch | Push (sets the tumble) |
|---|---|---|---|
| Vehicle hit | A vehicle (not the deck they stand on) overlaps their capsule + `Hit Reach`, moving at least `Vehicle Hit Speed` in any direction, and closing on them at half that or more | `Hit Carry` × vehicle velocity + `Hit Push Away` + lift | At the contact point, the vehicle's velocity |
| Thrown from a deck | The truck they ride loses `Throw Speed Drop` within `Throw Window` | The speed it had + `Throw Lift` | At their feet, backwards (they pitch forward) |
| Hard landing | Landing faster than `Fall Speed`. Only the owner's controller knows: a client owner sends `RequestLandingRpc(launch, speed)` (also for softer landings that only hurt); a server-owned character (the host's player, NPCs) queues it to the next step (unsafe inside KCC's update) | Their landing velocity | None |
| Grabbed by a claimant | `CharacterFood.ServerHeld`: a claimant's tentacles have hold of it | `Pull Over` toward the claimant + lift | At the shins, toward the claimant (legs swept toward it) |
| Explosion | `ServerPush` with `knockDown`, from a `BlastEffect`: a blast reaches them, however weakly | Away from the blast + lift, less with distance (the blast's Launch Speed and Lift) | At their nearest point to the blast, along the launch |
| Pushed hard | `ServerPush`: pushes adding up to `Knock Over Speed` within about half a second | What they add up to | Where the last one landed, along the launch |
| Shot | `ServerShotShove` (the Push effect's `Character Impulse` / mass, legs ×1.5, arms ×0.6, head ×0.75) adding up to `Knock Over Speed`, in the same meter. Below it, past `Stagger Speed`: a stagger instead (the owner slides back) | What they add up to | Where the last one hit, along the shot |
| Thrown by a claimant | `Fight`: it has held someone long enough. Someone seated is pulled out first (`CharacterRiding.ServerPullOut`) | What they were carried at + the throw | 1.1 m up, along the throw |
| Debug | `ServerDebugKnockDown`: the console's `knockdown`, the overlay's Knock down button | Along the view + lift (`Debug Launch Speed`, `Debug Lift`) | At their feet, along the launch (lands on its back) |

The server uses the real vehicle: `GetPointVelocity` at the capsule's mid-height for hits, `linearVelocity` for deck throws. For client-owned characters it uses the character as it shows them (root position, velocity estimated from root movement, deck from `CharacterMovement.SyncedDeck`); for server-owned ones, the controller's own values. Anything else on the server can call `ServerKnockDown(launch, impactPoint, push)`; it does nothing unless the character is spawned and up. `ServerPush` also works on a body that's already down.

**Cost of server authority**: a client who lands hard sees their own crumple start about a round trip plus `Pose Delay` late (roughly 150–250 ms). Vehicle hits look right everywhere, because the truck is delayed by the same amount.

## Impact damage (server, `CharacterRagdoll.Impacts.cs`)

| Impact | When | Damage |
|---|---|---|
| Limp impact | Knocked down (not downed or dead), the body loses more than `Limp Damage Start` (6 m/s) of its mass-weighted velocity within `Impact Window` (0.15 s), along the way it was going (`LimpCrashWatch`): stopped dead from 12 m/s is 12, bouncing back at 8 is 20, sliding on is next to nothing. Covers the Zero-G drop, claimant and deck throws, the landing after a truck hit | 12 per m/s above the start: 12 m/s does 72 |
| Wall | Standing, going into a wall or ceiling at `Wall Hit Speed` (9 m/s, above a sprint's 8) or more: knocked down too. The world only, not bodies or vehicles. The owner reports it, like a landing | As a limp impact: 9 m/s does 36 |
| Hard landing | Standing, the owner's landing speed is above `Impact Damage Start` (knocked down too from `Fall Speed`) | 8 per m/s above the start: 14 m/s does 40 |
| Vehicle hit | The knockdown trigger above, from the vehicle's speed where it touched, above `Vehicle Damage Start` (6 m/s) | 3 per m/s: 50 km/h about 25, 90 km/h about 55, the landing on top |
| Seated crash | The vehicle they sit in loses more than `Crash Damage Start` (10 m/s) within `Impact Window` | 2 per m/s: a 30 m/s head-on about 40. Downed by it: pulled out as usual |

A loss of speed counts once: only the hardest part within the window does damage (`LimpCrashWatch`; seated, `ImpactWatch`). Pushes on a limp body (blasts, shots, havoc, fields; all through `PushLimp`) and gravity are taken out, so being thrown another way in mid-air isn't an impact; the first step limp only sets the watch, so the launch isn't an impact. A knockdown happens before its damage, so going down from it keeps the launch. No attacker (`VehicleDamage.NoAttacker`). Downed and dead characters take none. Not counted: a vehicle hitting a body that's already limp (it speeds up, it doesn't stop).

**How the body flies** (`PhysicsOnAt`): every bone gets the launch, plus a **tumble** (spin about the horizontal axis across the push, as if pushed at the impact point; sign by whether the impact is below the centre of mass) and **flail** (a small random velocity and spin per limb). Without these a limp body in free fall keeps the pose it was hit in. `maxAngularVelocity` is raised to 30 so Unity's 7 rad/s default doesn't cap it.

## Being eaten (CharacterFood)

On a character with an `Organic` (World/Food) and a `CharacterFood` beside it (NPC_Dummy; not the Player), claimants treat it as food through `IFoodBody`:
- **Where it is**: the Hips (`Pelvis`), on every machine, standing or down.
- **Held**: knocked down toward the claimant (above) and pinned down while held, plus `Pin Time` after.
- **Dragged**: by the physics pelvis (`ServerDownPelvis`), on the server only; clients see it through the pose stream, so it stays in sync. Mass: `PhysicsMass`.
- **Eaten to nothing**: the Organic despawns it.

## The physics skeleton

- At Awake, every Rigidbody under the pelvis (pelvis first, parents before children) is the authoring data. For each, a new object under **"{character} Ragdoll"** (scene root, inactive) gets a copy of the Rigidbody, its colliders (capsule, box, sphere) and its CharacterJoint (connected anchors auto-configured when the skeleton switches on). Then the originals are destroyed with `DestroyImmediate` (joints first). Every machine builds it; only the server switches it on.
- Its objects get the bone's world pose and `lossyScale`, so collider sizes and joint anchors copy as they are.
- On: placed exactly on the visible pose, then activated, then launched. Off: deactivated.
- While down, the server copies it to the visible bones every frame: pelvis position and rotation, other bones' rotations.
- Destroyed in `OnDestroy` (it isn't under the character).

Why separate: rigidbodies under a parent that moves get disturbed by it. Keeping the physics out of the character's hierarchy means the root can follow the body and the network can move the root without touching the physics. It's the standard structure for animated ragdolls (two hierarchies: animated target, physics ragdoll) and the base for active ragdolls.

## The root while down

- Owner, every physics step: root → ground under the body it shows (`FollowBody` → `GroundUnder`): the physics pelvis on a server-owned character, the played-back pelvis on a client. The NetworkTransform syncs it normally.
- Owner client, also every frame right after showing the pose (`KeepRootUnderShownBody`): the first pose can land metres away (pulled out of a moving truck) before any physics step, which tripped the root-gap invariant. The pelvis is a child of the root, so its world pose is saved and put back around the move.
- Get-up is then a short motor step, no teleport, except in the safety cases below.
- Root writers on non-owner machines: NetworkTransform (always), `CharacterMovement.RemoteDeckTick` (on a truck bed), `CharacterRiding.LateTick` (seated), and `CharacterRiding.ServerPullOut` (once, on the server, just before the knockdown). The ragdoll never writes a non-owner's root. They're mutually exclusive and run in CharacterRoot's frame order, so no root-override system is needed.

## Networking

**Phase**: `NetworkVariable<RagdollState>`, server-write: `Down` (down or dead), `Dead`, `Knockdowns` (counter, wraps, compared only), and when up `GetUpPos` (where the owner puts its controller) and `Teleported` (somewhere else: snap, don't blend).

- The server writes it on knockdown (`ServerSetDown`) and get-up (`ServerSetUp`).
- Clients don't react to changes. Every frame `RemoteReconcile` compares their phase with the synced one and calls `SetPhase` to catch up. Missed changes, two changes in one tick and late joins all end in the right phase. A whole knockdown that came and went unseen is counted as "missed" in F3.

**Pose**: `PoseRpc`, unreliable, `SendTo.NotServer` (every client, the owner too).

- The server sends once per network tick while down: server clock time, knockdown number, pelvis position, every rotation packed into 4 bytes ("smallest three", about 0.1°). About 70 bytes a tick per downed character.
- Clients keep a sorted buffer (16 max). A straggler from an older knockdown is ignored; one from a newer knockdown clears the buffer.
- Playback runs `Pose Delay` (0.1 s) behind the newest snapshot, interpolating between the two around the playback time. The playback clock runs on local frame time and is nudged toward "newest minus delay", so the machines' clocks never need to agree. Lost or late packets hold the last pose; a long stall jumps.
- The pelvis is set in world space every frame, because the root moves under it (and, pinned to the vehicle, the vehicle too).

**Server**:
- `CharacterRoot.ServerRefuseWhileDown(request)`: using things (seats included), throwing, shots and form changes are refused with a warning while `IsDownSynced`. Input is blocked on the owner once its phase catches up; this catches requests in flight.
- A knockdown makes the server drop whatever the character carries.

## Safety (server)

- **Room to stand** (`ServerGetUp` → `FindStandingSpot`): ground under the pelvis; if the standing capsule overlaps something, push it out with `Physics.ComputePenetration` (up to 4 rounds); else try 8 directions at half and full `Stand Search Radius`, skipping spots through a wall; else the last safe place (teleport, warning).
- **Last safe place**: updated every step while up and not seated or on a vehicle. Server-owned characters: when the controller is on stable ground. Others: when there's ground right under their root.
- **Out of the world**: pelvis below `Kill Height` or NaN → error, up at the last safe place.
- **Seated while down** can't happen: the server is the only writer, refuses seats while down, and won't knock down a seated character.
- **Teleported get-ups**: the owner teleports its NetworkTransform, no blend, and `Teleported` in the synced state makes everyone snap.
- All ground and room queries use the controller's own collidable layers and skip our own colliders (`IsOurs`: the character and the physics skeleton).

## Integration with the rest of the character

| Where | What |
|---|---|
| `CharacterRoot` frame order | While limp: skips Locomotion, HeadAim, UpperBody; resets the hit flinch; `Ragdoll.LateTick` runs after the body steps and before the eyes and camera; the weapon pose runs `LimpTick` instead of `LateTick` |
| `CharacterRoot.ServerRefuseWhileDown` | Used by interaction, shooting and mod gun form changes on the server |
| `CharacterControl` | While `IsDown` (Down or GettingUp): look only, trigger released, for any brain |
| `PlayerCamera` (via `ICharacterView`, local player only) | `SetThirdPerson(..., cut, ignoreRoot)` and `ClearThirdPerson(cut)`; the orbit ignores the physics skeleton's colliders |
| `CharacterSightline` | `SnapEyes()` on get-up |
| `CharacterWeaponPose` | `LimpTick()`: the gun sits on the hand socket while limp and blends back to the held pose after |
| `CharacterMovement` | `Platform` (server-owned characters) and `SyncedDeck` (everyone else) for the thrown-from-deck check; `ForgetPlatform` on knockdown; re-attaching to a deck after get-up is the normal grounding check. `ServerTeleport` refuses nothing itself: the console skips downed characters |
| `CharacterInteraction` | Optional. The server logs why it refuses a use (range, line of sight); a knockdown drops what's carried if the part exists |
| `CharacterFood` | Optional (NPC_Dummy). Knockdown and pin when a claimant holds it; drag by the physics pelvis |

## Setup

1. Run **GameObject > 3D Object > Ragdoll** on the body's bones (Pelvis = Hips). Tweak joints and colliders there; they're picked up at the next play. In the prefab setup this lives on the `Character` base, so `Player` and `NPC_Dummy` both inherit it.
2. Add a **Ragdoll** physics layer that collides with Default, Vehicle and Interactive, not with Character, Hitbox or itself.
3. `CharacterRagdoll` on the character root. `Pelvis` can stay empty (the humanoid Animator's Hips); set it by hand on a generic rig.

Missing pieces log errors at startup: no pelvis, no ragdoll, no Ragdoll layer, no Vehicle layer, unsupported collider or joint types.

## Tunables

What runs: the values on the `Character` prefab, which `Player` and `NPC_Dummy` inherit. Where the script's default differs, it's in brackets; a newly added component starts with that.

| Group | Field | Value |
|---|---|---|
| Vehicle hit | Vehicle Hit Speed / Hit Carry / Hit Push Away / Hit Lift / Hit Lift Per Speed / Hit Reach | 6 m/s / 0.9 / 3 m/s / 2 m/s / 0.15 / 0.3 m |
| Thrown from a deck | Throw Speed Drop / Throw Window / Throw Lift | 2 m/s (script: 6) / 0.3 s / 1.5 m/s |
| Falls | Fall Speed | 14 m/s (about a 10 m fall) |
| Impact damage | Landing on your feet: Impact Damage Start / Per Speed | 9 m/s / 8 |
| Impact damage | Limp Damage Start / Per Speed; Wall Hit Speed; Impact Window | 6 m/s / 12; 9 m/s; 0.15 s |
| Impact damage | Vehicle Damage Start / Per Speed; Crash Damage Start / Per Speed | 6 m/s / 3; 10 m/s / 2 |
| How the body flies | Tumble Per Speed / Max Tumble / Flail Per Speed / Flail Spin | 0.35 / 12 rad/s / 0.2 / 6 rad/s |
| Pushes | Knock Over Speed | 4 m/s |
| Shot reactions | Stagger Speed / Stagger Time / Leg / Arm / Head Knock | 1 m/s / 0.4 s / 1.5 / 0.6 / 0.75 |
| Hitboxes | Head / Body / Limb Damage; Head / Limb Slack; Hand / Foot Width | 2.5 / 1 / 0.75; 5 / 10 cm; 8 / 10 cm |
| Getting up | Min / Max Down Time / Settle Speed / Settle Time / Blend Time | 2 s (script: 1) / 5 s (script: 4) / 0.4 m/s / 0.5 s / 0.3 s |
| Camera while down | Orbit Distance / Orbit Height | 4 m / 0.6 m |
| Safety | Kill Height / Stand Search Radius | -100 m / 1.5 m |
| Pose playback | Pose Delay | 0.1 s |
| Debug knockdown | Debug Launch Speed / Debug Lift | 5 m/s / 3 m/s |
| CharacterFood | Pull Over / Pin Time | 3 m/s / 0.6 s |

## Debugging

- **F3** (debug overlay, the character's sheet): phase and time in it, synced phase and knockdown counter (red if they disagree), missed knockdowns, this machine's role (server simulates; owner plays back and moves the root; client plays back), root-to-pelvis gap (red over 1.5 m), buffered poses and playback lag on clients, invariant error count, and (host) the last impact that hurt: its kind, speed lost and damage, and the last shot shove: its speed, the body part, and what it did. Button: Knock down.
- **Console** (` to open): `knockdown @s` (or `@l`, `@e[type=npc]`). Runs on the host; from a client it's sent there, so it exercises the real path, delay included. Seated or already-down characters are skipped.
- **Errors to look for**: `[CharacterRagdoll] ... expected <rule>` (invariant), `refused to go from X to Y` (bad switch), `isn't supported` (authoring), `fell out of the world`. A warning to look for: `no room to stand up`. Log lines name the machine's role.
- **Warnings that are normal**: `SERVER refused <request> ... knocked down` right at a knockdown (requests in flight).
- **Also normal, from Unity Transport**: `Receive queue is full` after a frame hitch (an unfocused Multiplayer Play Mode window, an import, a GC spike). Reliable messages are resent and pose packets are replaced by the next tick. If it shows up often in normal play, raise the transport's Max Packet Queue Size (default 128) and turn on Run In Background.
- Test under bad networks with Unity Transport's network simulator (latency, packet loss): poses should stutter gracefully, not jump.

## Known limits

- Passive only: limbs move from the launch momentum; nothing drives them mid-air.
- A respawn keeps the way they faced when they died, not the PlayerSpawn's.
- A client's own hard landings start late for them (see the cost of server authority).
- `Max Down Time` can stand a client's player up while the body is still sliding; the owner's root lags the server's body by the playback delay, so the get-up blend can slide a little.
- Other physics components under the hips at startup would be treated as ragdoll bones and stripped.
- Only CharacterJoints are supported (what the Ragdoll Wizard makes).
- Humanoid-shaped: needs `CharacterRoot`, a KCC motor and a Ragdoll Wizard setup. The camera and input are optional (camera calls run only for the local player), so NPCs use it as is.

## Next (in the likely order)

### 1. Active (euphoria-style) ragdoll

The physics skeleton is the place for it, on the server. The usual shape:
1. Convert the copied joints to **ConfigurableJoints** (in `CopyJoint`) so they can have angular drives.
2. Each physics step, set every joint's `targetRotation` from the **visible (animated) bone's** local rotation, relative to the joint's start rotation. Drive strength (spring, damper, max force) is the "muscle".
3. Keep the Animator running while down, playing a "flail" or "brace" clip, and switch the visible bones from copying the physics skeleton to being the target it chases, then copy back for rendering. This changes CharacterRoot's frame order, which currently assumes "limp = no animation".
4. Blend muscle strength by state: strong while bracing, weak on impact, zero for fully limp, ramping up to stand.
5. Optional: let the pelvis be pushed toward the animated pelvis for balance (partial ragdoll for stumbles instead of full knockdowns).
6. Likely: an **authored physics rig** (a prefab or a baked copy) instead of building the skeleton at runtime, so per-joint muscle strengths can be tuned in the editor.

The network side doesn't change: the server still streams the resulting pose.

## Held by a spear

`CharacterRagdoll.Skewered.cs` (server). A Longinus spear knocks them down at its own speed and holds one physics bone with a joint. Every physics step it renews a short stun, so they can't get up, and restarts the crash watch, so the slam does no damage. Pinned, the living kick at random. The owner of a downed player sends each press of Jump (`OwnerStruggle`), which shortens the hold. Nothing else is sent: the pose stream shows it all. Pinned to the vehicle, the pelvis is sent measured from the vehicle (`PoseSnapshot.Ride`), and each machine puts it back on its own copy. Let go, they fall and get up like after any knockdown.
