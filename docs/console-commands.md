# Hotshot console commands

Dec 16, 2026 · @Robert Parker

The debug console runs typed commands, Minecraft style: a verb first, then targets and arguments. It replaces the debug menu; debug builds and the editor only.

## Using the console

Press the **backquote** key (`` ` ``, left of 1) to open the console at the top of the screen; press it again or **Esc** to close it. With Shift it types `~` instead of closing. While it’s open, the cursor is free and gameplay input stops, so it’s also how you click the debug overlay’s chips, tags and buttons.

| Key | Does |
| --- | --- |
| Enter | Runs the line. The console stays open, so you can run several in a row. |
| Tab | Completes the last word on the line from the suggestions, wherever the cursor is. |
| ↑ / ↓ | Steps through earlier commands (history is kept between sessions). |
| Esc | Closes the console. |

**Suggestions.** As you type, a list under the input line offers what can come next: command names first, then each argument (types, targets, choices). It always shows the command’s usage, with the argument you’re on highlighted.

**The log.** Every command prints what it did, or why it didn’t, in the area above the input line: normal results in white, warnings in amber, errors in red. `clear` empties it.

**Writing commands.** A command is a verb, then its arguments, separated by spaces: `spawn claimant ^ ^ ^10 80`. Words are case-insensitive. Text with spaces goes in double quotes: `bind f5 "spawn claimant"`. In usage lines, `<angle brackets>` are required and `[square brackets]` are optional.

## Positions

A position is three values, x y z, in metres. Each value can be written one of three ways, and they can be mixed per axis.

| Form | Means | Example | Result |
| --- | --- | --- | --- |
| A number | A world coordinate | `10 2 -35` | Exactly at x 10, y 2, z -35 |
| `~` or `~n` | Relative to you, along world axes (x east, y up, z north) | `~ ~3 ~` | 3 m above you |
| `^` or `^n` | Relative to where you’re looking: left, up, forward | `^ ^ ^8` | 8 m straight ahead of your eyes |

- `~` and `^` alone mean 0: `~ ~ ~` is where you stand, `^ ^ ^` is your eyes.
- Don’t mix `^` with the other forms in one position: `^ 0 ^5` is an error.
- **Left out**, a position is the point under your crosshair, the surface your view hits within 200 m. Nothing hit: an error asks for a position.
- `~` is measured from your feet; `^` from your eyes.

Examples: `spawn food ~ ~ ~` (at your feet), `spawn claimant ^ ^ ^12` (12 m ahead), `tp @s ~ ~50 ~` (50 m straight up), `tp @l 0 20 0` (the thing you’re looking at, to the world origin, 20 m up).

## Targets

Commands that act on things take a **target**: a selector that picks zero or more of them. Targets are the same things the debug overlay shows.

| Selector | Picks | How many |
| --- | --- | --- |
| `@s` | **You**: the player who ran the command | 1 |
| `@p` | **The nearest other player** to you | 0 or 1 |
| `@l` | **What you’re looking at**: the thing your crosshair is on, or if it’s on nothing, the one whose tag is nearest the middle of the screen, within 80 m (never yourself; seated, the crosshair looks past your own vehicle; works with the overlay off, and ignores the kinds it hides, so it can differ from the overlay’s panel) | 0 or 1 |
| `@e` | **Everything** | any |
| `@e[type=…]` | **Everything of one type** | any |

**Types** for `@e[type=…]`:

| Type | Is |
| --- | --- |
| `claimant` | Every claimant, alive or dead |
| `npc` | Every non-player character |
| `player` | Every player, you included |
| `vehicle` | Every vehicle |

- Unlike Minecraft, `@p` never picks you; use `@s` for yourself.
- A selector that picks nothing is an error, and the command does nothing: `knockdown: @l: you're not looking at anything`.
- A misspelt type gets a suggestion: `@e: no type 'claimat' (did you mean claimant?)`.
- A command that only makes sense for some types skips the rest and says so: `flip @e` reports `flipped 1 vehicle; skipped 4 claimants, 2 players (not a vehicle)`.

Examples: `knockdown @l`, `remove @e[type=claimant]`, `tp @p @s`, `give @e[type=player] ammo`.

## All commands

| Command | Usage | Does |
| --- | --- | --- |
| `spawn` | `spawn <claimant \| npc \| food \| well \| havoc \| orb \| charge \| metalbox> [x y z] [biomass]` | Spawns something |
| `remove` | `remove <targets>` | Despawns them |
| `kill` | `kill <targets>` | Kills them |
| `revive` | `revive <targets>` | Gets the downed up, brings dead players back |
| `knockdown` | `knockdown <targets>` | Knocks them off their feet |
| `stun` | `stun <targets> [seconds]` | Takes away their control for a while |
| `wet` | `wet [x y z] [seconds]` | Soaks what's there |
| `ignite` | `ignite [ground] [x y z]` | Sets fire to what's there |
| `freeze` | `freeze [x y z]` | Freezes what's there |
| `superheat` | `superheat [x y z] [percent]` | Heats what's there until it explodes |
| `havoc` | `havoc [x y z] [radius] [seconds]` | Makes gravity go wild for what's there |
| `shock` | `shock [x y z] [charge]` | Lightning that jumps between things |
| `tp` | `tp <targets> <x y z \| target>` | Moves them |
| `flip` | `flip <targets>` | Rights vehicles |
| `give` | `give <targets> <ammo \| forms>` | Refills ammo, or unlocks every gun form |
| `timescale` | `timescale [speed]` | Shows or sets game speed |
| `bind` | `bind <key> <"command">` | Runs a command on a key |
| `fx` | `fx` | Lists the effect pools |
| `unbind` | `unbind <key \| all>` | Removes binds |
| `binds` | `binds` | Lists binds |
| `help` | `help [command]` | Lists commands, or shows one in full |
| `clear` | `clear` | Empties the log |

Everything that changes the game runs on the host; see Host, clients and errors.

## Command reference

### spawn

`spawn claimant [x y z] [biomass]` · `spawn npc [x y z]` · `spawn food [x y z]` · `spawn well [x y z]` · `spawn havoc [x y z]` · `spawn orb [x y z]` · `spawn charge [x y z]` · `spawn metalbox [x y z]`

Spawns a claimant, a dummy NPC, a test body (food), a gravity well, a havoc core, a zero-g orb or a Pressure Cooker's charge, stuck to what's there (all end by themselves), or a metal box to shock. Host only.

- **x y z**: where (see Positions). Left out: the point under your crosshair.
- **biomass** (claimants only): within the claimant profile’s Min to Max Biomass (3 to 207 now); left out, its Starting Biomass (20 now). It sets the claimant’s size. A claimant hunts the vehicle nearest where it spawns, so there has to be one.
- Biomass comes after the position, so setting it means writing a position too: `spawn claimant ^ ^ ^10 80`.

```
spawn claimant
spawn claimant ^ ^ ^15 120
spawn npc ~ ~ ~4
spawn food 12 0 -40
spawn havoc
spawn orb
spawn charge
spawn well
```

### remove

`remove <targets>`

Despawns them, without dying or ragdolling. Players and vehicles can’t be removed (claimants hunt vehicles). Host only.

```
remove @l
remove @e[type=claimant]
remove @e[type=npc]
```

### kill

`kill <targets>`

Kills them through their health, as if shot: a claimant dies and stays as a body, a vehicle is wrecked, an NPC dies where it is (its body is cleared away after a minute), a player goes down (pulled out of any seat). Kill someone downed to finish them. Playing alone, a downed player dies at once: nobody can revive them. Host only.

```
kill @l
kill @e[type=claimant]
kill @e[type=vehicle]
```

### revive

`revive <targets>`

Downed players get up where they lie with their revive health (30); dead players come back at the PlayerSpawn with full health, without waiting. NPCs stay dead; anyone alive is skipped. Host only.

```
revive @s
revive @e[type=player]
```

### knockdown

`knockdown <targets>`

Knocks characters into a ragdoll and throws claimants off what they hold. Seated characters and characters already down are skipped; claimants never are. Host only.

```
knockdown @s
knockdown @l
knockdown @e[type=npc]
```

### stun

`stun <targets> [seconds]`

Takes away their control for 0.1 to 60 seconds (3 if left out). Characters go limp, claimants let go of everything, and vehicles ignore the driver and roll on. A longer stun replaces a shorter one. Seated characters are skipped (stun the vehicle instead), and so are dead claimants. Host only.

```
stun @s
stun @l 5
stun @e[type=vehicle] 3
```

### wet

`wet [x y z] [seconds]`

Soaks everything within 2 m of the point for 1 to 300 seconds (10 if left out), crates included. Seconds come after the position, so setting them means writing one. Host only.

```
wet
wet ~ ~1 ~
wet ^ ^ ^5 60
```

### ignite

`ignite [ground] [x y z]`

Sets fire to the thing nearest the point, within 2 m; says so if it won't burn (metal, wet, frozen, or burnt a moment ago). With `ground`, it leaves a fire on the ground there instead. Host only.

```
ignite
ignite ~ ~1 ~
ignite ground
```

### freeze

`freeze [x y z]`

Freezes the thing nearest the point solid, within 2 m; says so if it can't (frozen already, or thawed a moment ago). The vehicle's tyres ice over instead. The cold blows from you (into your face, if it's you): icicles point that way. Host only.

```
freeze
freeze ~ ~1 ~
```

### superheat

`superheat [x y z] [percent]`

Superheats the thing nearest the point, within 2 m. Percent is 1 to 100 (100 if left out): at 100 it explodes, from 60 it's white-hot and any hit sets it off. The vehicle gets a burst of boost instead. Host only.

```
superheat
superheat ^ ^ ^5 80
```

### havoc

`havoc [x y z] [radius] [seconds]`

The thing nearest the point, within 2 m, is thrown about for 2 seconds, or 0.5 to 20. With a radius (1 to 20 m), everything that near is, you included. The vehicle is only shoved about. Host only.

```
havoc
havoc ^ ^ ^6 5
havoc ~ ~1 ~
havoc ^ ^ ^6 5 4
```

### shock

`shock [x y z] [charge]`

Lightning strikes the thing nearest the point, within 2 m, and jumps to up to 4 more, losing a fifth of its strength each time. It does 10 damage. Charge is 1 to 1000 (130 if left out): 100 stuns a person, 300 the vehicle. Prints what it went through. Host only.

```
shock
shock ~ ~1 ~
shock ^ ^ ^5 400
```

### tp

`tp <targets> <x y z>` · `tp <targets> <target>`

Moves them to a position, or to another thing (which must pick exactly one). Works on players, NPCs, claimants and vehicles. Players and NPCs are stood upright; a seated character gets out first. Host only.

```
tp @s ~ ~30 ~
tp @l ^ ^ ^5
tp @p @s
tp @e[type=vehicle] @s
```

### flip

`flip <targets>`

Rights vehicles: upright, lifted 1.5 m, facing the way they faced, stopped. Others are skipped. Host only.

```
flip @l
flip @e[type=vehicle]
```

### give

`give <targets> ammo` · `give <targets> forms`

**ammo** fills every gun family’s pool; **forms** unlocks every form of every family. Characters only. Host only.

```
give @s ammo
give @s forms
give @e[type=player] ammo
```

### fx

`fx`

Lists the effect pools on this machine (any machine, not only the host): for each pooled effect, how many are playing and waiting, how many copies were made and reused, and how many were cut short because more than 64 played at once. Made should stop growing once the game has warmed up.

```
fx
```

### help and clear

`help` lists every command with its usage. `help <command>` shows one in full, with examples. `help spawn` reads the biomass range and default from the claimant profile. `clear` empties the log.

```
help
help tp
clear
```

## Variables and binds

### Variables

A variable is a setting with a value. Its name alone prints the value; its name and a value sets it.

| Variable | Range | Default | Is |
| --- | --- | --- | --- |
| `timescale` | 0 to 4 | 1 | Game speed: 0.25 is quarter speed, 0 stops time. Host only; applies to every machine (late joiners too), and goes back to 1 when the game ends. |

```
timescale
timescale 0.25
timescale 1
```

Variables don’t persist: every session starts at the defaults.

### Binds

`bind <key> "<command>"` runs a command whenever that key is pressed with the console closed. Binds are saved on this machine between sessions.

- **Keys:** F1 to F12 and the number-pad keys. Keys the game already uses (WASD, E, Q, 1 to 4, F3, P...) are refused, with a note.
- **The command** is any line you could type, in double quotes. It runs as if typed, so `^` and the crosshair mean where you’re looking when you press the key.
- `unbind <key>` removes one bind, `unbind all` removes them all, and `binds` lists them.

```
bind f5 "spawn claimant ^ ^ ^15 60"
bind f6 "remove @e[type=claimant]"
bind f7 "knockdown @l"
binds
unbind f7
```

## Host, clients and errors

**Where commands run.** Anything that changes the game (`spawn`, `remove`, `kill`, `knockdown`, `tp`, `flip`, `give`, `timescale`) runs on the host. Typed on a client, it’s sent to the host, which runs it as that player: `@s`, `@l`, `~`, `^` and the crosshair all mean that client’s player and view. The host’s reply prints in the client’s log. Clients can do this only in debug builds; release builds have no console.

**Local commands** run on your own machine: `help`, `clear`, `bind`, `unbind`, `binds`.

**Errors** say which command and what’s wrong, and nothing changes:

| You type | You see |
| --- | --- |
| `spwan claimant` | `unknown command 'spwan' (did you mean spawn?)` |
| `spawn dragon` | `spawn: no kind 'dragon' (claimant, food, npc)` |
| `spawn claimant ^ ^ ^10 900` | `spawn: biomass 900 is out of range (3 to 207)` |
| `knockdown @l` (looking at the sky) | `knockdown: @l: you're not looking at anything` |
| `remove @e[type=claimat]` | `remove: @e: no type 'claimat' (did you mean claimant?)` |
| `remove @s` | `remove: players can't be removed` |
| `tp @s` | `tp: missing a position or target (tp <targets> <x y z \| target>)` |

**Partial results.** When a target picks some things a command can’t act on, it acts on the rest and says what it skipped: `kill @e` reports `killed 4 claimants, wrecked 1 vehicle; skipped 2 claimants (already dead)`.
