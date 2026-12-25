# Claimants: how the code works

A guide for someone opening the claimant code for the first time. What the pieces are, how they fit together, what runs where, and how to add to it. Code: `Assets/Hotshot/Scripts/Runtime/Actors/Claimants` (assembly `Hotshot.Claimants`): `Mind/` decides, `Urges/` are what it can want, `Body/` moves and is drawn, and `ClaimantMotor` (the front door between them) and `ClaimantProfile` (the tuning) are on top, plus food in `World/Food` and navigation in `World/Navigation`. Design (appetite, groups, the director) is in the claude.ai project, not here; pathfinding is in `claimant-pathfinding.md`.

## The idea in one paragraph

A claimant is a hungry animal: a knot with up to 16 tentacles. Its **mind** feels a few things (hunger, fear, grudges), wants whatever matters most right now (an **urge**), and says where its body should be (a **goal**) and what each tentacle is for (a **job**). Its **body** gets there on its own, by physics only: every holding tentacle is a rope that pulls the knot toward its hold; the body only chooses holds and how long each rope is. Everything about its size comes from one number, **biomass**: eating adds to it, losing tentacles takes from it. The **server** thinks and simulates; every other machine plays back what it's sent.

```
            SERVER ONLY                         EVERY MACHINE
 ┌──────────────────────────────┐      ┌─────────────────────────────────┐
 │ ClaimantMind                 │      │ ClaimantMotor   (synced front    │
 │  senses → feelings → urges   │─────▶│   door: goal, jobs, prey, mood)  │
 │  "be there, tentacles do X"  │      │ ClaimantBiomass (synced: amount, │
 └──────────────────────────────┘      │   meal, dragging)                │
                                       │ ClaimantMass    (the rope body:  │
                                       │   server simulates, others play  │
                                       │   back pose + holds)             │
                                       └─────────────────────────────────┘
```

## What's on the prefab

`Prefabs/Claimant.prefab`, one object (its tentacles, hitboxes and looks are built at runtime):

| Component | Kind | Job |
|---|---|---|
| `NetworkObject` | Netcode | Spawned by the server only. |
| `ClaimantMotor` (+ `.Net`) | NetworkBehaviour | **The front door.** The mind talks to the body only through it. Holds the synced state: situation (Ground, Air, Holding), goal, every tentacle's job, speed, prey, mood, the vehicle it hunts. Works out where it is relative to the truck (`Here`) and turns goals into instructions for the body. Registers the claimant's debug subject. |
| `ClaimantBiomass` | NetworkBehaviour | **How much it's made of** (`Amount`) and the food it's taking in (`Meal`, `Dragging`). Drags food toward the knot on the server, which feels the pull back; the others see the food through its own sync. Synced. |
| `ClaimantMass` (+ `.State`, `.Holds`, `.Ropes`, `.Route`, `.Growth`, `.Speared`, `.Looks`, `.Net`) | NetworkBehaviour | **The body.** The knot (a Rigidbody sphere) and its tentacles: choosing holds, rope physics, routing round static geometry, size, drawing, and its own network sync. |
| `ClaimantMind` | MonoBehaviour, server only | **The brain.** Enabled on the server only. Owns the plain classes listed under "The mind". |
| `ClaimantWounds` | MonoBehaviour | Turns damage into tentacle damage and losses (server). |
| `Health` | Combat | Total health. Its maximum follows biomass (`ServerSetMax`). |
| `Rigidbody` | Physics | The knot's. |
| `Pickup` | Interaction | Off until it's dead; then its body can be carried. |

All tuning lives in one asset, `Data/Claimants/Claimant.asset` (`ClaimantProfile`): Body, Growth, Movement, Clinging, Eating, Mood, Grudges, Wounds. Every field has a tooltip; almost all can be changed during Play.

## One frame, in order

**On the server:**
1. **Physics steps** (`FixedUpdate`; none, one or several a frame, before `Update`). `ClaimantMass`: `FindWay` (4 times a second: the route to the target, see pathfinding), `Think` (tentacles pick, reach for and let go of holds, heading for `Steer`), `Pull` (the ropes pull the knot), `SendHolds` (changed holds to the others). `ClaimantBiomass` drags its meal in.
2. **`ClaimantMind.Update`**: what happened (landed, too tired to hold on), how it feels (`Feelings`, `Senses`, `Temper`, `Routes`, `Growth` tick), then `Choose()` the strongest urge and `Act()` on it. Every Think Interval (0.3 s) it also hands out tentacle jobs (`Tentacles.Think`). Last, it sets its running speed and its synced mood.
3. **`ClaimantMotor.Update`**: reads its situation from the physics (holding the truck, on the ground, in the air), turns the goal into a target for the body (`TellBody`), and publishes synced state (`NetTick`).
4. **`LateUpdate`**: `ClaimantMass` resizes itself from biomass and draws its tentacles; `ClaimantMind` lets `Temper` see where everyone is on the truck.

**On every other machine:** `ClaimantMotor` reads the synced state; `ClaimantMass.Net` places the knot from the pose stream (against its own copy of the truck) and applies holds as they arrive; `ClaimantMass.Looks` draws (the mood shows in its colours); the food it drags moves through its own sync (a ragdoll's pose stream, `PropPoseSync`). Nothing decides anything.

## The mind (server only)

`ClaimantMind` is a short loop over a handful of plain classes. Each owns one question:

| Class | Answers | Notes |
|---|---|---|
| `ClaimantSenses` | What's around me? | `People` (every spawned character, from `ActorRegistry`), food in range (`Sense`), how dangerous food is (`Danger`: armed actors on their feet near it). **Perception goes here**, with one exception: `Feed` goes through `Organic.All` itself and asks Senses about each. Sight, smell and other claimants are planned here. |
| `ClaimantFeelings` | How do I feel? | Hunger (0 full to 1 starving) and fear (0 to 1). Events push them; time fades them. Feelings never decide anything. |
| `ClaimantTraits` | Who am I? | Intelligence (rolled, grows with size) and aggression (rolled). `Judge(danger)`: how dangerous something looks to *this* claimant. `FleeAt`: the fear it can stand. |
| `ClaimantTemper` | Who has wronged me? | A grudge per person (shot it, crowded it, threw it off). Keeps score only. |
| `ClaimantGrowth` | Am I the right shape for my biomass? | Keeps health in step, regrows one tentacle at a time up to its target, and takes biomass away when one is cut off. |
| `ClaimantTentacleWork` | What is each tentacle for? | Enough holding on (more on a rough ride, fewer when hungry, more after falls), the rest working for the current urge. Tiring and slipping. |
| `ClaimantRoutes` | How do I get there? | Every way of moving: round the truck, `ReachFor` (a clear spot within arm's length, via `ClaimantMass.TryStandNear`, or climb if it's on the truck), `Brace`, climb to a point, run up to prey. **Urges say what they want to get to; Routes turns that into a goal.** One exception: `Fight` sets the goal itself to reach someone in the cab. |

**Urges** (`ClaimantUrge`, in `Urges/`) are the behaviours. Each answers two questions on its own: *how much do I want this now?* (`Want`) and *what do I do about it?* (`Act`, plus optional `TryFindWork` to claim tentacles). The strongest want wins, with a little stubbornness for the current one so it doesn't dither.

| Urge | Wants (from `ClaimantUrge.Weights`) | Does |
|---|---|---|
| `Stalk` | 0.05, always | Paces beside the truck. The idle. |
| `Feed` | 0.3 to 0.7 with hunger, if there's food it can sense | Picks the best food, goes to arm's length, grabs it, braces, drags it in, absorbs it. |
| `Fight` | grudge × aggression, less fear; never above 0.95 | Goes for whoever it has a grudge against; grabs and throws them. |
| `Flee` | 1 + how far fear is past its flee line | Runs out from the truck until it calms down. Beats the rest, except that a `Fight` already under way can hold on (up to 1.05 with stubbornness) until fear is 0.05 past the line. |

To read *why* it's doing something, look at the wants: the F3 overlay's claimant sheet shows them all (host only).

## The body

`ClaimantMass` is a physics model, not an animation. The rule: **the body only moves through a tentacle that's touching something.**

- **Knot**: a Rigidbody sphere on the Ragdoll layer (hits the world and vehicles, not people). Its mass grows with size.
- **Tentacles** (`ClaimantTentacle`): a root direction on the knot, a length, and a state: Free, Reaching (striking toward a hold) or Holding. Each is drawn as a tube (`TubeMesh`), and the knot as one fleshy surface (`ClaimantBlob`); a cut-off one falls as a `SeveredTentacle`.
- **Holds** (`.Holds`): a free tentacle casts rays around and ahead of where the body will be, scores what it hits (distance, toward `Steer`, ahead of its motion, not crowding another tentacle, clear line, and a penalty for loose objects much lighter than it, so it prefers anchored holds), strikes at the best and latches on. It lets go of holds behind it or no longer useful. A few move at once; in a panic, all.
- **Ropes** (`.Ropes`): a holding tentacle pulls only when stretched past its rope length. Useful ropes reel in; the rest pay out. Easing off as it arrives uses the distance left along its route (`WayLeft`), so it doesn't overshoot. Profile > Movement: pull per tentacle, a cap on the total (no slingshot), stretch, bounce damping, and **Swing Braking**, which kills swings and overshoot through its holds.
- **Route** (`.Route`): straight at the target while nothing static is in the way; otherwise follows a flow field over the baked surface grid. `Steer` is the point it heads for. `ClearOfPlace` and `TryStandNear` answer "is there a wall between here and there" for the mind and for eating.
- **Jobs**: what the mind wants each tentacle for (`ClaimantJobs`, 4 bits each, synced): Hold, Slipped, Grab (a person), Eat (food), Severed (cut off, or never grown).
- **Growth** (`.Growth`): every frame, every machine works out its size from biomass and scales the knot, tentacle length and thickness, hitboxes and (server) mass. It's built with all 16 tentacles; the ones it hasn't grown are Severed and hidden. A regrown one grows out of the knot over a few seconds.
- **Hitboxes** (`ClaimantHitbox`): the knot plus three per tentacle, moved along it every frame. `ClaimantWounds` turns hits into tentacle damage; at zero a tentacle is cut off.
- **Up, Down, Dead** (`.State`): the same `ActorState` every actor has, switched only there and synced once. Down lasts as long as anything keeps it down (`KeptDown`): stunned (`ServerStun`), frozen, or dragged off by a spear. It lets go of every hold, its tentacles hang limp (frozen: stay as they were) and the mind does nothing (`ClaimantMind.KnockedOut`), then chooses afresh. Everything else asks `IsDown` or `IsDead`, never why. It dies and goes down with or without a vehicle to hunt.
- **Speared** (`.Speared`, the Longinus; server): through the knot, up to Clinging > Heaviest Carried, it's torn off its holds and dragged away limp; pinned, only the knot is held and its tentacles work as usual. A heavier one is held only if something solid is right behind it. Through a tentacle, its tip is nailed to what's within 3 m behind it: a world hold it can't let go of (`ClaimantTentacle.Nailed`, sent with the hold), no job but Hold, not a rope but a leash (`Leash`) that keeps the knot within the tentacle's length. Its other ropes pulling away from the nail build up strain (Nailed Tear Time, faster with size) until it tears the tentacle off (`Ripped`), which costs it the same as one shot off. Nothing solid behind: the hit cuts it off. Being speared frightens it (Mood > Fear From Spear), and it blames the thrower for the damage. Its route doesn't know about the leash. Nailed to the vehicle, the hold is on that collider and moves with it, and the leash pulls back on the vehicle; it isn't counted as holding on to it (`HoldsOn`). Yanked along harder than Max Total Pull, the tentacle tears off.
- **Pushed about**: `ServerPush` (`IWorldBody`, see `world-bodies.md`) shoves the knot, for its mass. Explosions, the console's `knockdown` and anything past Clinging > Shake Off Speed tear off its holds (`ServerShakeOff`). It stays Up and grabs hold again at once: whether a blast should put it Down like a character is still to be decided.

## Biomass and eating

Biomass is the one currency. Size = cube root of (biomass ÷ 20): twice the biomass is 26% bigger.
- **In**: eating (`ClaimantBiomass.ServerAdd`).
- **Out**: a cut-off tentacle takes its share, and it gets hungrier (`ClaimantGrowth.Lost`).
- **Follows from it**: size, tentacle count (4 to 16 allowed; 5 to 15 over the current asset's 3 to 207 biomass), health, speed, absorb rate, reach.

**Food** is anything with an `Organic` (World/Food): biomass on offer, how far off it can be sensed, where it is. Every enabled one is in `Organic.All`. A prop (a test body) is dragged by its own Rigidbodies. A character (an NPC) has an `IFoodBody` beside it (`CharacterFood`), which says where it is, what to drag it by, and knocks it down and pins it when held.

**How `Feed` eats**, step by step:
1. **Choose**: score every food it senses: value^0.7 × (0.2 + hunger) ÷ (distance cost × risk); risk comes from judged danger and fear. It switches only for something 30% better, and never while absorbing. Food it can only reach through a wall isn't worked on.
2. **Approach**: `Routes.ReachFor` puts it at arm's length (Grab Food At Reach × tentacle length), at a spot with a clear line to the food. On the truck it climbs to the food instead.
3. **Grab**: tentacles within reach take the Eat job (up to Tentacles On Food). Once one touches, it tells the food it's held (`Organic.ServerHeld`: an NPC goes down and stays down).
4. **Haul**: it `Brace`s where it is (only with a clear line; for food on the truck it keeps climbing instead); `ClaimantBiomass` drags the food in by a force at its centre (Food Drag Force), never through a wall, and the claimant feels the pull back.
5. **Absorb**: with a tentacle on the food and its centre within Absorb Reach (× its size) of the knot's surface, biomass moves from the food to the claimant (`Organic.ServerBite`), hunger drops, it slows right down. Eaten to nothing, the food despawns.

## What's synced, and by whom

The server writes everything; the others only read.

| What | Where | How |
|---|---|---|
| Situation, goal, jobs, speed, prey, vehicle, mood | `ClaimantMotor.Net` | NetworkVariables, only changes sent |
| Up, Down or Dead | `ClaimantMass.State` | NetworkVariable |
| Biomass amount, meal, dragging | `ClaimantBiomass` | NetworkVariables |
| Knot position | `ClaimantMass.Net` | Unreliable RPC, ~20 a second, relative to the truck when near it, eased and extrapolated |
| Each tentacle's hold | `ClaimantMass.Net` | Reliable RPC when it changes; a late joiner asks for them all once |
| Health | `Health` | Current only; the maximum isn't synced (other machines keep the prefab's) |

Everything else (size, tentacle lengths, looks) is worked out on each machine from those. Minds, feelings, traits and grudges exist only on the server, which is why the mind rows of the F3 sheet show on the host only.

## Debug tools

- **F3 overlay** (`Debug/ClaimantDebugSubject`): a tag over each claimant (urge, state, size), its sheet (body, mood, fear against its flee line, every urge's want, its target; mind rows host only), lines to what it's after and its route ahead, and buttons: Kill, Knock down, Feed +20, Starve.
- **Console** (` to open; `console-commands.md`): `spawn claimant [x y z] [biomass]` (hunts the nearest vehicle; there must be one), `spawn food`, `kill`, `knockdown`, `stun`, `remove @e[type=claimant]`, `tp`. Spawn kinds are registered in `Debug/ClaimantConsole`.

## How to add things

- **A new behaviour**: write a `ClaimantUrge` in `Urges/` (`Want`, `Act`, maybe `TryFindWork`), add its weights to `ClaimantUrge.Weights`, and add it to the list in `ClaimantMind.Awake`. Move it with `Routes` rather than setting goals yourself (`Fight` is the one that does, for someone in the cab). Nothing else changes.
- **A new way of moving**: a method on `ClaimantRoutes` (and, if it needs a new kind of place, a `GoalKind` and a case in `ClaimantMotor.TellBody`).
- **A new sense** (sight, smell, other claimants): a method on `ClaimantSenses`. Urges ask Senses rather than searching the scene (`Feed`'s loop over `Organic.All` is the exception).
- **New food**: an `Organic` on a spawned NetworkObject. A prop needs a Rigidbody at its centre; a character or anything special needs an `IFoodBody` beside it.
- **A new tunable**: a field in the right section of `ClaimantProfile`, with a tooltip saying what raising and lowering it does.
- **A new kind of claimant**: duplicate `Claimant.asset` and change it. The code is the same.

## Gotchas

- **Server only**: the mind and everything it owns exist only on the server. Anything a client needs must go through `ClaimantMotor`, `ClaimantBiomass` or `ClaimantMass.Net`.
- **Destroyed objects**: Unity objects can be destroyed while C# still holds them. Use `!= null` (Unity's check), not `is null` or `{ X: not null }`, and treat a disabled `Organic` as eaten. `Feed.Target` already returns null for both.
- **Ungrown tentacles are Severed**: loops over tentacles run to 16 (`TentacleSlots`); skip Severed ones.
- **The truck is required**: give it one with `ClaimantMotor.ServerSetUp(vehicle, biomass)` before spawning. Without a vehicle the mind stops, but the body still simulates with its target at (0, 0, 0), so it may crawl toward the world origin (from the code; not tested).
- **Layers**: the knot and ragdolls are both on Ragdoll, which doesn't collide with itself, so a claimant passes through bodies. That's on purpose (no new layer).
- **Routing needs a baked grid**: an unbaked `SurfaceGrid` logs an error. With no `SurfaceGrid` in the scene at all, it goes straight at its target with no warning (a gap in the no-silent-fallbacks rule, not fixed yet).
