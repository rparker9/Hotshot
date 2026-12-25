# World bodies: pushing things

One way to push anything: a crate, the vehicle, a claimant, a character. The mod gun's forms build on it (`mod-gun.md`). Code: `Assets/Hotshot/Scripts/Runtime/Environment/World/Bodies` (assembly `Hotshot.World`).

## The contract

`IWorldBody`: `Mass` (kg) and `Center` (world) on every machine, and on the server `Velocity`, `ServerPush(push, point, mode, knockDown)`, `ServerSpin(change)` (rad/s about its middle; only loose bodies turn) and `ServerStun(seconds)`.

The mode is Unity's `ForceMode`:

| Mode | Unit | Mass matters | Use |
|---|---|---|---|
| `Impulse` | N·s | Yes | One hit: a shot, a blast |
| `Force` | N | Yes | Every physics step |
| `VelocityChange` | m/s | No | One hit that moves everything alike |
| `Acceleration` | m/s² | No | Every physics step: a gravity field |

`knockDown` means "however weak, they go down": blasts pass it. Props and vehicles ignore it.

Find a body with `WorldBodies.Of(collider)`. The ground and walls give null. Something loose with no body logs an error once, naming the object and the fix.

**Skewered** (the Longinus): `ISpearable` adds to `IWorldBody` what only a spear needs, and all four kinds of body have it. `ServerSkewer(hit, velocity)` sends it off at that speed and returns the Rigidbody to hold it by, or null if it can't be carried (vehicles, big claimants, a claimant's tentacle, someone seated or getting up). `ServerHeld(pinned, on)`, every physics step while it's held, keeps a character limp and unhurt by what it's slammed into. What can't be carried may be nailed instead: with something solid within 3 m behind the hit (`CanNail`), `ServerNail` fixes that part there and returns an `INail`, which says whether it still holds and lets it go. Only claimants do this. The shot asks before its damage (`ImpactEffect.ServerSparesLimb`), so a tentacle about to be nailed isn't cut off by the same hit (`DamageInfo.SparesLimb`). A body with `PinsTo` (the vehicle) can have others pinned or nailed to it. `on` is that Rigidbody: characters and jointed props then send their pose measured from it (`Ride`), so on every machine they stay on it.

## Who implements it

| Body | Where | What a push does |
|---|---|---|
| Prop | `PropBody`, beside the NetworkObject | One Rigidbody: pushed at the point, so it turns too. Several: shared over all of them (`JointedPush`) |
| Vehicle | `Vehicle` | Pushed at the point; its tyres resist as usual |
| Claimant | `ClaimantMass` | The knot takes it and the ropes pull back. A blast, or `Shake Off Speed` (6 m/s) within about half a second, tears off every hold |
| Character, standing | `CharacterRagdoll.Body.cs` | Weak pushes do nothing. A blast, or `Knock Over Speed` (4 m/s) within about half a second, knocks them down at that speed. Shots don't push characters: they shove them with the Push effect's `Character Impulse` (`IShotShove`, `CharacterRagdoll.Shots.cs`): flinch, stagger, knockdown |
| Character, down | same | The physics skeleton takes it, shared over its bones |
| Character, seated or getting up | same | Nothing. The vehicle takes the push |

- **Shared pushes**: every part changes speed alike. A single hit first jerks the part it lands on, up to 2 m/s.
- **`PushMeter`** adds up recent pushes, fading over about half a second, for bodies that resist.
- **`BodyLink`** points from a ragdoll's physics skeleton, which isn't under its character, back to the character.

## Stun

`ServerStun(seconds)` takes away a body's control of itself; it can still be pushed. Stuns don't add up: the one that ends last counts (`StunTimer`). A one-off (an arc) calls it once; a field keeps renewing a short one on whatever is inside.

| Body | While stunned |
|---|---|
| Prop | Nothing: it has no control to lose |
| Vehicle | Ignores the driver and rolls on: no gas, brake, steering, jump, boost, park or air control, and it doesn't right itself in the air. A jump being charged is lost. Parked or driverless, its brake stays on. Headlights still work |
| Claimant | Lets go of everything and its tentacles hang limp (synced, so every machine draws it); its mind stands still, then chooses afresh |
| Character, standing | Goes limp on the next physics step, at the speed they had |
| Character, down | Stays down. `Max Down Time` waits, so afterwards they get up once they lie still, not in mid-air (at most Max minus Min Down Time later) |
| Character, getting up | Goes down again once they're up |
| Character, seated | Nothing. Stun the vehicle |

The stun is only the loss of control. Floating, sparks and twitching belong to whatever caused it. Test it with the console's `stun`.

## Elements

`World/Elements/Elements.cs`, on every prefab with an `IWorldBody`: what it's made of (`Metal`), and what's happening to it (wet, shocked, burning, frozen, in havoc, superheated), worked out on the server and synced as two bytes. The rules and effects they share are in `Data/World/Elements` (`ElementSettings`). `Elements.Of(collider)` finds one.

- **Wet**: for `Wet Time` (10 s) after it leaves a `WaterZone` (a box with no collider, going down from its origin at the surface; a generated level makes one for its water), or from `ServerWet`.
- **Charge**: `ServerCharge` adds to it, and it drains at `Charge Drain`. At `Charge To Stun` (100 for a person, 150 a claimant, 300 the vehicle) it's stunned for `Shock Time` (1.5 s), then can't be charged for `Shock Rest` (3 s). A character takes a little longer to get back up.
- **Arcs**: anything electric calls `ArcStrike.Server` (Combat): damage and charge to the first body, then on through the nearest others (`ArcChain`), less each jump. It reaches `Arc Reach` (5 m), or `Conductor Reach` (10 m) to metal and wet things, which it prefers; the ground and walls block it. It can leave one body out (the shooter) and pass through another unharmed (the vehicle they ride).
- **Fire** (`Elements.Fire.cs`): `ServerHeat` builds up in a body and drains at `Heat Drain`; at `Heat To Burn` (100 for a person, 150 a claimant, 30 a wooden box) it catches. `ServerIgnite` lights it at once; an arc does that to anything `Flammable`.
  - It burns for `Burn Time` (6 s) at `Burn Damage` (5 a second, through `IElementHurt`: World can't see Combat's `Health`). Whoever started a fire gets the credit as it spreads.
  - It heats bodies within `Spread Reach` (2 m) with nothing solid between, and leaves a fire on the ground where it caught and every `Ground Fire Gap` (1.2 m).
  - Then it can't catch again for `Burn Rest` (3 s), or `Charred Rest` (30 s) if it's flammable, so a pile of crates burns through once.
  - Getting wet or into the truck puts it out, and wet things don't heat up. Metal never burns: heat does it `Scorch` damage.
  - A burning claimant is quickly terrified (`Fear From Fire` on its profile), so it flees, unless it's hungry and aggressive enough to stand it.
- **Fires on the ground** (`GroundFire`): not bodies and not NetworkObjects. The server sends where one starts, each machine shows its own for `Ground Fire Time` (5 s), and the server heats what stands in it, whoever lit it included; only a burning body's own trail spares that body. At most `Max Ground Fires` (40), oldest out first. None under water. Someone joining doesn't see those already burning.
- **Ice** (`Elements.Ice.cs`): `ServerChill` builds up cold, which drains at `Cold Drain`; wet things take it twice over (`Wet Cold`). At `Cold To Freeze` (100 for a person, 150 a claimant, 60 a box, 300 the vehicle) it's frozen solid for `Freeze Time` (4 s), then thaws, wet, and can't freeze again for `Freeze Rest` (3 s). `ServerFreeze` does it at once. Both are told which way the cold blows.
  - The body hears it from `IWorldBody.ServerSetFrozen`, always in a physics step. `FrozenBodies` does the physics for all of them: jointed bodies are welded stiff in the pose they have, and everything slides.
  - A character falls like a statue (`CharacterRagdoll.Frozen.cs`): an ordinary knockdown with a stiff skeleton, so the pose stream shows it to the others and nothing more is sent. A claimant is stunned, with its tentacles held in their shape instead of hanging (each machine holds its own, so they can differ a little). Frozen food can't be eaten (`Organic.IsFrozen`).
  - The vehicle doesn't freeze solid: its tyres ice over (`IcedParts`) and keep `Iced Grip` (0.25) of their grip.
  - Frozen solid is brittle: `Health` takes `Brittle` (2) times the damage. Killed by it, it bursts into shards (looks only: the body stays, loose).
  - Any cold puts out a burning body. Heat thaws a frozen one: `Thaw By Heat` seconds of ice per heat. An arc doesn't light something frozen.
- **Going critical** (`Elements.Critical.cs`): `ServerSuperheat` adds seconds of beam (the Supercritical); full, the body explodes. It's apart from fire's heat, and metal takes it too.
  - `Critical Time` (1.2 s) is for a 10 kg box; heavier takes longer (`Critical Growth`), up to `Critical Longest` (4 s), and players twice that (`Player Critical`). It cools over `Cool Time` (8 s). Wet things take longer, and ice melts first.
  - From `Unstable` (60%) any hit sets it off, after `Critical Fuse` (0.12 s): `ServerJolt`, called by every shot with an impact effect, blast, force cone and arc. A new way of hitting things should call it too.
  - The living catch fire halfway, and going off costs them `Critical Share` (40%) of their full health. A prop is gone: hidden at once on every machine, despawned half a second later, so the message about the blast arrives first. One placed in the scene is switched off instead of destroyed, or people joining later would still see it.
  - The vehicle uses the heat itself (`IWorldBody.ServerTakeOvercharge`): a burst of boost that costs no nitro, for `Overcharge Damage` (40).
  - The explosion is Combat's `CriticalBlast` (it listens to `Elements.ServerWentCritical`, as World can't see `BlastEffect`): it superheats what's near (`Chain Heat`), then throws and hurts it. Heavier bodies blow bigger (`Blast Growth`).
  - Looks (`Elements.CriticalLooks.cs`): a glowing, shaking shell (`Hotshot/Superheat`), a light and a rising roar, then `FX_Critical` (a cartoon fireball, scaled to the blast).
- **Havoc** (`Elements.Havoc.cs`; from a `HavocCore`, below, or the `havoc` command): `ServerHavoc` makes a body's gravity go wild. Snatched off the ground, it falls at `Havoc Pull` (35 m/s²) up to `Havoc Speed` (12 m/s), another way every 0.25 to 0.55 s, stunned throughout.
  - The way is random, but about a third of the time it's at another body within `Havoc Reach`, and a third at a wall. High up under open sky it never falls further up.
  - Crashes do the damage. Characters and vehicles have their own (`IWorldBody.HurtsItselfCrashing`); a claimant takes `Crash Damage` (15) per m/s it loses at once above `Crash Start` (4). Only havoc does this: a claimant falling any other way still takes none.
  - The vehicle (`TooBigToThrow`) is only shoved from side to side and twisted, and its driver keeps control.
  - Inside a zero-g orb or gravity well, the field moves it (`FieldClaims`).
- **Seated people** are out of reach (`IWorldBody.IsInside`): the vehicle takes it.
- **Looks** (every machine): wet things drip, and shine if their materials have a Smoothness (the vehicle's paint and claimants may not). Shocked ones have small arcs crawling over them. Burning ones are covered in flames (`Flames`: each lick starts somewhere on its colliders), with a puff of steam when water puts them out. Frozen ones get a frosty shell (`Hotshot/Frost`, on a copy of each renderer), long icicles that all point the way the cold blew, and cold mist (`Elements.IceLooks.cs`), and shards as they thaw. The server sends the list of bodies an arc went through, and each machine draws the lightning between its own copies: one-off flashes (`ArcBolt`), or for a stream gun (`jumpsOnly`) steady lines (`ArcLink`, drawn by `ArcStream`) that each new hit keeps on a little longer than the last two were apart.
- **Testing**: `wet`, `shock`, `ignite`, `freeze`, `superheat`, `havoc` and `spawn metalbox` in the console; F3 shows each body's elements.

Still to do: sound; other things lighting fires (boost exhaust, explosions, lasers); a wooden box burning away; ice on the ground.

## Blasts

`BlastEffect` (`Combat/Impacts`), in a shot's On Impact list (no form has one now; `CriticalBlast` uses it for things going critical). Each body is pushed once and each `Health` hurt once, by whichever part is closest to the centre.

`Launch Speed` and `Lift` are written for a 70 kg person. Everything else gets the same push for its own mass (`BlastEffect.Impulse`), up to `Max Speed` (20 m/s). So at the centre of a 10 m/s blast the truck gets about 0.5 m/s, the biggest claimant about 1 m/s, and a crate hits the cap.

## The zero-g orb

`World/Fields/ZeroG/ZeroGOrb.cs`, fired by the Zero-G form (`ZeroGShot`). A bubble of `Radius` (3 m) that drifts along the aim at `Drift Speed` (4 m/s) for `Duration` (6 s) and carries off what it touches.

- **Moving**: it leaves the gun at `Launch Speed` (12 m/s), slowing as it swells over `Grow Time` (0.7 s). It goes through bodies, and through the world all but its `Heart` (0.7 m): ground turns it along itself, a wall stops it for good, and it hovers there. While it holds something it climbs at `Climb Speed` (1 m/s), up to a ceiling. The server moves it; no Rigidbody or collider, so shots go through.
- **Carrying**: any body that touches it and is in sight of its middle, whatever it weighs, the truck included. Stunned, gravity cancelled, it's eased (`Catch Rate`) to the orb's motion and drawn (`Gather`) to where it was caught, no further out than `Hang` of the radius. People in a seat go with the truck. One field at a time (`FieldClaims`).
- **The shooter**, or the vehicle they're seated in, isn't caught until they've been outside it once.
- **The end**: it flickers for 0.75 s, bursts, and everything falls, stunned for `Stun After` (1 s) more.
- **Networking**: a NetworkObject with a `NetworkTransform` and two synced values: flickering, and the way the wall that stopped it faces (for its looks). The server spawns it, so the shooter sees it leave a round trip after firing.
- **Looks** (`ZeroGOrb.Looks.cs`, every machine), violet like the rest of Dark:
  - The bubble: `Hotshot/Zero-G Orb` (`ZeroGOrb` material) on a sphere made in code. A bright edge, a sliding sheen, and what's behind it bent most at the edge (opaque and depth textures, as the gravity well), so other see-through effects behind its edge are hidden.
  - Swallowing: it bulges toward each new thing and a ripple runs round, bigger for heavier things (4 at once). Each machine looks for itself at what touches it; the shooter makes one too as it leaves the gun.
  - At a wall it presses flat against it and settles. Before the end it shivers and flickers faster and faster, then `FX_Zero-G Burst`: a pop and drops off its skin that fall. That's made for a 3 m radius.
  - Below: `Hotshot/Zero-G Rings` (`ZeroGRings` material), rings spreading over the ground under it, gone by 12 m up.
  - Motes inside, more of them the more it carries, and a light.
- **Testing**: `spawn orb` in the console (it drifts away from you); F3 shows its time left and what it carries.

Still to do: sound, landing damage for claimants, and a stress test with many bodies.

## The gravity well

`World/Fields/GravityWell/GravityWell.cs`, left behind by the Gravity Well form's shell (a `Spawn Effect` in the shell's On Impact list: the server spawns its `Prefab` where the projectile lands). A sphere of `Radius` (5 m) whose middle is `Lift` (0: on the ground) above where the shell landed: for `Duration` (1 s), every body whose `Center` is inside is pulled to the middle, whatever it weighs. Then it lets go and it all drops.

- **Pulling**: each physics step the server eases its velocity toward the middle at `Catch Rate`, with gravity cancelled. The speed wanted is `Pull Per Metre` × the distance, up to `Max Pull Speed` (15 m/s): a rush from the edge, slow near the middle, so things clump in a tumbling pile instead of flying through.
- **Stunned** throughout (characters go limp), and for `Stun After` (1 s) once out or when it ends. No damage of its own: a limp body slammed into the pile takes impact damage.
- **Tumble**: a random spin of `Tumble` once, as it's caught.
- **Overlapping fields** don't add up (`FieldClaims`): a well inside a zero-g orb, or two wells, move each body once.
- **Networking**: a NetworkObject, nothing else synced. What it moves uses its own sync.
- **Looks** (`GravityWellView`, every machine, nothing sent): violet pulses of `Pulse Time` rush in until it lets go, the first the brightest, then it thins out over `Fade Out Time`.
  - `Hotshot/Gravity Well` shader: ring, dark centre, haze and warp in one pass on a sphere. It reads the surface from the depth texture, so the ring lies on any ground or wall, and bends the opaque texture. Both must be on in the URP asset (they're off in `Mobile_RPAsset`).
  - `Hotshot/Gravity Well Spark` shader: particles, for the streaks flying in, a glint on each thing as it's caught, and sparks as it's let go.
- **Testing**: `spawn well` in the console (the middle goes `Lift` above the point); F3 shows its time left and how many bodies it holds.

Still to do: its own sound, and the stress test with many bodies.

## The havoc core

`World/Fields/Havoc/HavocCore.cs`: a berserk ball of dark energy that throws things about. It's what makes havoc readable: every throw is a visible crack of lightning from the core (`Elements.ServerLash`). It goes one of two ways, each scaled by the shot's charge.

- **Flying** (`HavocCore.Flight.cs`; Havoc's shot, `HavocShot`): straight ahead at `Fly Speed` (15 m/s), through bodies, up to `Fly Distance` (12 m from a tap, 30 m at full charge) or the first wall. It lashes what's within `Fly Reach` (2.5 / 5 m) and in sight, 2 / 12 things in all, never whoever fired it or anything behind where it was fired.
  - **The wake**: once lashed, a body keeps turning by itself for `Wake` (0.75 / 1.5 s), then drops. Dark lightning crawls over it meanwhile and cracks each time it turns (`Havoc Arc`, `Havoc Crawls` in `Data/World/Elements`).
  - It ends with one last lash at everything near it.
- **Loose** (held too long, or `spawn havoc`): it thrashes about on the spot for `Duration` (2.5 s; `Tap Duration` 1 s), throwing up to `Most Bodies` (12; `Tap Bodies` 2) within `Reach` (6 m; `Tap Reach` 3), each every `Lash Every` (0.25 to 0.55 s), falling that way until the next lash. Each lash kicks the core the other way (`Recoil`); it bounces off the world and is drawn back once it's `Stray` (2 m) from where it started. Out of reach or behind a wall, things drop; as it ends, everything does.
  - **In your own hands**: it doesn't let go of you until it's over, wherever you end up. Crashes from your own core, and the drop after it, leave you at least 1 health (`Elements.IsSparedByHavoc`).
- **The end**: it collapses over 0.3 s.
- **Networking**: a NetworkObject that only the server moves; no Rigidbody or collider. Synced: its charge, the way it flies, whether it's collapsing, and one RPC per lash naming the body, which each machine draws to its own copy. Flying, every machine flies its own look along the same line from when it hears of it; loose, it follows the `NetworkTransform`. A body turning in the wake sends an RPC too (`TurnClientsRpc`).
- **Looks**: `DarkCoreLook` (`Hotshot/Dark Core` ball, `FX_Arc Dark` lightning, a light), flaring with each lash. The same look, smaller, is the charge at the muzzle (`FX_Havoc Charge`). No sound yet.
- **Testing**: fire it, or `spawn havoc` in the console for a loose one (1.5 m above the point); F3 shows how far it's flown or its time left, and how many bodies it's throwing.

## Bounce pads

`BouncePad` (`Environment/World`), on anything solid: whatever touches its top goes straight up to `Height`, whatever it weighs, keeping its speed across the ground. The server throws bodies with a `ServerPush` at their middle (`VelocityChange`, so mass doesn't matter), at most once in 0.1 s each.

- **Vehicles**: one wheel on it throws the whole vehicle (`VehicleWheel` asks; wheels are casts and never collide).
- **Ragdolls** are thrown, but hitting the pad limp hurts like hitting any ground.
- **Claimants**: when the knot touches it, not the tentacles. From about 1.8 m of `Height` it's hard enough to tear off their holds.
- **Characters on their feet**: their own controller does it (`character-system.md`).
- Not thrown: anything kinematic. A crate in your hands is held by a joint, so the pad still kicks it.

## Networking

Pushes run on the server only. Other machines see the result through whatever already syncs that body:

- One Rigidbody: `NetworkTransform` + `NetworkRigidbody`.
- A jointed prop (`FoodBody`): `PropPoseSync`, about 70 bytes a tick while it moves, nothing at rest.
- Vehicles, claimants and ragdolls: their own sync.

## Not through here

- A claimant's ropes pulling what they hold (`ClaimantMass.Ropes.cs`) and dragging food in (`ClaimantBiomass`): they push one particular Rigidbody.
- `Pickup` carrying and throwing: Interaction doesn't use World.
- Vehicles hitting characters: the ragdoll's own triggers.

## Not built yet

- **Scent**: its own component with a registry like `Organic.All`, since barbs and decoys smell but aren't food. `ClaimantSenses` reads it, and following a scent that isn't food needs a new urge.
- **Nudging a standing character** without knocking them down.

## Adding a loose prop

1. `NetworkObject`, `PropBody` and `Elements` (Settings: `Data/World/Elements`; `Metal` or `Flammable` if it is) on the root.
2. One Rigidbody: `NetworkTransform` + `NetworkRigidbody`. Several, jointed: `PropPoseSync`.
3. Register it in `DefaultNetworkPrefabs`.
