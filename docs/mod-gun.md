# Mod gun: forms and world systems

The mod gun is the main way players express power (new verbs). Set 2026-12-18.

## Core rule
Forms change object properties, not targets. Every object has the same few readable properties, and each form reads or changes them. A form works the same on props, claimants, the rig, teammates and you.

- Forms interact through properties alone; some have synergy or systemic interactions.
- Forms affect teammates and the rig (friendly effects are on).
- Sequence breaks are embraced; traversal isn't policed.
- Anything that would intuitively light a fire does (lasers, sparks, explosions, electric arcs, boost exhaust, fire).
- Each effect leaves something behind, reads at a glance (one color and sound per property), and brute force drains the family's ammo pool.

## World systems
Force, mass, wetness, electricity, fire and ice are built: see `world-bodies.md`. The rest isn't yet.

- **Force:** pushes, scaled by mass.
- **Mass:** how far things fly, rig handling, whether claimants can drag or climb something, crush damage. No form changes mass directly; forms read it (Gravity Well changes it only if code needs that for the intended effect).
- **Scent:** claimants are carnivores and hunt meat (players and each other). Scent is the readable part the gun plays with; fire burns scent off.
- **Surface:** normal or slick.
- **Temperature:** (fire and ice are built, no gun uses them yet; scent and oil aren't) fire spreads only to nearby things, burns scent and oil; cold freezes solid (frozen things are brittle, slide, can't be eaten); ice puts out fire, fire thaws ice.
- **Electricity:** hurts, and jumps to what's near, further to metal and wet things. Charge builds up and stuns when full, with a rest after, so a fast gun can't hold anyone down. The Arc Chainer uses it.
- **Wet:** from water. Conducts, puts out fire, freezes faster.
- **Constraints:** tethers pull, pins hold; both snap under load.

## Lineup

Each color is a kind of energy, after Jak's eco (revised 2026-12-23; the energy has no name yet). Only what's decided is here. The game still has four families (Shotgun, Rifle, Minigun, Launcher); Green and Light aren't built.

| Color | Is | Forms |
|---|---|---|
| Red (Shotgun) | Power: force and heat | Concusser, Supercritical, Pressure Cooker |
| Yellow (Rifle) | Range: precision, and something else (open) | Tri-Lancer, Prismatic Lancer, Longinus |
| Blue (Minigun) | Speed: electricity, and something else (open) | Torrent, Hornet Drill, Arc Chainer |
| Green | Life (open) | Vineshot, the rest open |
| Dark, purple (Launcher) | Area, gravity and chaos | Havoc, Gravity Well, Zero-G |
| Light, white | Open | Open |

Every gun has a different use. Every Minigun form fires slowly at first and spins up to full speed over 2.5 s of holding the trigger.

- **Concusser:** multi-pellet blast of force. Built (Shotgun's base): no pellets, a wide flat cone (like Jak 3's Scatter Gun) that hurts and shoves everything in it, swept out as a red wave that flashes on what it passes through and kicks up dust, a camera punch, and in the air a kick that throws you 1.5 m up from a shot at your feet (`character-system.md`).
- **Supercritical** (built; Shotgun's second form): hold the beam on something until it blows. For setting up something big with a few seconds to spare.
  - Heat builds up: dull red, orange, then white and shaking with a rising roar, then it explodes. Let go and it slowly cools. Heavier takes longer (a crate about 1 s, a big claimant about 4) and blows bigger. White-hot, any hit sets it off early.
  - The blast heats what's near, so a stack of crates goes off one after another.
  - Living things catch fire on the way, and going critical hurts them badly but doesn't always kill. Players can go critical too, slowly enough to always be able to break out of the beam.
  - The vehicle never explodes: the heat gives it a free burst of boost and some damage. Walls and ground don't explode; they're left burning. Wet things take longer: the water boils off first.
- **Pressure Cooker** (built, Shotgun's third form; Red's finale, replacing the Scrapshot, which is shelved on `feature/scrapshot`): plant explosives on anything, then watch them go off in order. For burying one big thing, or mining the ground in front of a crowd.
  - Hold to thump out glowing charges, three a second at 3 rounds each. They drop slightly and stick to whatever they hit: ground, walls, crates, enemies, teammates, the truck. What they're stuck to carries them along.
  - Each explodes 3 s after it stuck, never sooner, so they go off in the rhythm they were planted.
  - Each explosion feeds the charges on the same body or within 2 m, anyone's: a string of them grows, to twice the size and damage. Spread out they cover ground; stacked they build to a huge finish.
  - Like Red's other blasts they throw players, and hurt them too while `Damaged By Players` is on (Health, Player prefab; it is).
  - Look: molten red eco in a dark crust. The cracks widen from red to white and the pulse quickens as the fuse burns; steam jets and shaking in the last second. An explosion whips a red streak into each charge it feeds, which jumps and swells. A well-fed one ends in a ring, a flash and a column of smoke.
- **Tri-Lancer:** three-round burst with a 2x scope and laser trails. The dependable baseline. Built (Rifle's base, replacing the old Rifle): plasma bolts (a Projectile Shot, 250 m/s, no drop, so far shots need a little lead), 3 rounds 0.07 s apart every 0.45 s (`Firing > Burst Count`), 12 damage a round (36 a burst), a 2x scope. Bright yellow going orange, like Jak's Blaster, no red or smoke: a yellow spear at the muzzle (`FX_MuzzleFlash Lancer`), a small hot ball with a short ragged tail (`Lancer Bolt`), and a white-yellow ball shrinking to an orange orb with thin streaks where it lands (`FX_Impact Lancer`).
- **Prismatic Lancer:** a straight upgrade to the Tri-Lancer: the same gun, look and sounds (its burst is a little slower, 0.12 s apart), but its bolts refract off enemies and walls into chaotic crossfire. Best for clearing rooms. Built (Rifle's second form): each bolt hits for the Tri-Lancer's 12, then glances off as a shard of 6 damage (`Shards` 1; more = denser crossfire) that bounces up to 3 more times and goes through whoever it hurts, 60 m in all. Teammates can be hit; you can't be by your own (`character-system.md`, Refraction).
- **Longinus** (built, Rifle's third form; Yellow's finale): one heavy spear of light that takes what it hits off its feet, drags it off in an arc and pins it to the first solid thing, often the ground. For taking an enemy out of the fight, or holding one still for the other guns.
  - One spear a pull, every 1.2 s, 5 rounds, 80 damage, with the scope. It flies fast (140 m/s) at full gravity: about 2.5 m of drop at 100 m.
  - It strings up as many as three on the way, at 20 m/s. They weigh it down (`Carry Gravity` 7), so it tips over and slams them into the ground after about 12 m on the flat, further with an upward shot. It lets go after 60 m along the arc (`Carry Range`) if nothing has stopped it.
  - Pinned for 10 s, or until something pulls hard enough to tear them off. The slam itself doesn't hurt: the spear did.
  - Teammates can be pinned, and hurt (`Spares Players` on the form's Shot is off). Props are pinned too.
  - Claimants: one up to 150 kg (a normal one is 60) is carried and pinned like a person, but its tentacles still grab. A bigger one is only held if there's something solid right behind it.
  - A tentacle, at any size, is nailed to what's within 3 m behind it: a leash, until the claimant tears it off. More spears nail more tentacles. With nothing behind, the spear cuts it off.
  - The truck: it isn't carried, but what's carried into it is pinned to it and rides along, and so is a claimant's tentacle (or a big one's body) with the truck right behind. Swerving and crashing shake them off sooner (`Shake Start`, `Shake Worth`).
  - Look: the Tri-Lancer's plasma (its colours, wisps and bursts) in the shape of a spear 1.6 m long, two strands twisted into a two-pronged fork. The Tri-Lancer's hot ball in flight, with a longer, thinner tail that whips back and a few embers left hanging; plasma out of the back of whoever it runs through, brighter with each one more. It slams home with a ring and cracks that glow and cool, then pulses, drips sparks, and dims and flickers over its last 3 s. It breaks up into blobs and embers; someone torn off early goes with a flash. Its own sounds (run-through, slam, hum, break) aren't picked yet.
- **Torrent:** the base Minigun: a plain, fast stream of bullets, 14 a second at 9 damage each. Built, and stays as it is: a blue electric crackle at the muzzle and a flying blue tracer (`character-system.md`). It replaced the basic Minigun (2026-12-22).
- **Hornet Drill:** rapid bolts that home on the target nearest the crosshair and orbit into it like satellites, or spiral out from the muzzle into the distance with nothing to hit (like Jak 3's Needle Lazer). Built (Minigun's second form): about 17 a second at 6 damage, 80 m/s, for targets within 16° of the crosshair and 70 m; well-aimed bolts go straight in, sloppy ones circle first. Never seeks a teammate, the rig or a prop, but can hit them (`character-system.md`, Homing). White-hot needles with ragged blue trails, a small crackle at the muzzle and a little electric zap where they land.
- **Arc Chainer:** rapid chain lightning that jumps between targets and through metal and wet things. Built (Minigun's third form): an unbroken stream (about 8 hits a second at 8 damage, 30 m) that latches onto the body nearest the crosshair within 12°, then 4 jumps at 75% each. Weak on one target, strong on a crowd; stuns a person held under it in under a second. Your own truck passes it on unharmed while you ride it (`character-system.md`, Lightning).
- **Gravity Well:** pulls everything in, then lets go. Prototype built: a lobbed shell (Launcher's second form, for now) leaves a well that pulls everything to its middle the same, whatever it weighs, for about a second, then drops it (`world-bodies.md`).
- **Zero-G:** a big bubble of no gravity that drifts slowly ahead, swallows what it touches (enemies, players, props, the truck) and carries it along, limp and floating, climbing as it goes; then it bursts and everything falls. For clearing a doorway, carrying a crowd off a ledge, lifting something over a gap, or holding a big claimant still. Built (the Launcher's third form, `Launcher - Zero-G Shell`): a violet bubble that bends what's behind it; 3 m radius, 4 m/s, 6 s, 1 round (`world-bodies.md`).
- **Havoc** (built, without its sounds; Dark's base, the Launcher family's first form): it breaks gravity, and every object falls in its own direction. You choose where and how much, not what happens next.
  - It fires a wild core that flies straight ahead, slowly enough to watch (15 m/s), and leaves havoc in its wake. Dark lightning cracks out to everything near its path and throws it; each thing keeps tumbling one way and another after the core has gone, lightning crawling over it, then drops. The core goes through bodies and collapses at the first wall, with one last lash. The damage comes from what they crash into, so a cramped room full of junk is deadlier than an open field.
  - Hold to charge: more things, more violently, while the core strains, shakes and spits lightning. Hold too long and it goes off in your hands, with you in the middle.
  - A tap: 1 round, 2 things, 12 m far, 2.5 m to each side, tumbling for 0.75 s. A full charge: 1.5 s to charge, 3 rounds, 12 things, 30 m far, 5 m to each side, 1.5 s. In between goes by the charge. Held at full it shakes violently for 1 s, then breaks loose in your hands: it can't fly, so it thrashes about with you in the middle. It only charges as far as the rounds left allow, and held there it's safe.
  - Caught in it yourself, you're limp, as in a knockdown, and thrown about until it's over, then get up. The crashes from your own core hurt but don't kill you outright.
  - Friends and loose props are thrown too. The vehicle lurches and skids, but isn't flung around like a crate.
- **Dark's other two:** only the Gravity Well is lobbed; Zero-G drifts (above). The gun itself: claws around a straining dark core, shared by all three (needs a model).
- **Vineshot** (not built): a hookshot like Zelda's. It pulls you to things that are fixed or heavier than you, and lighter, loose things to you. The vine is stretchy, like a rubber band. It can also tie two things together like a physics rope, and it takes health from the target and gives it to the user.

## Special form (later, speculative)
Tools that change the world without damage. Ideas: Decoy (make one thing the strongest scent), Swap, Rewind (expensive), Echo, Douse (water: puts out fire, makes things conductive, sets up freezes).

## Open
- Special form name and contents.
- Slick surfaces and oil: no form makes them since Slickshot was dropped (2026-12-22). Find them another source, or cut them from Surface and Temperature.
- Network cost is unknown. Main risk: Gravity Well or Zero-G moving many loose physics objects at once. Stress-test that early in a prototype; fire, freezing, slick and arcs should be cheap as one-off events with capped spread.
