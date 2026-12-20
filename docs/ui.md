# UI (HUD and menus)

The game's screens: main menu, HUD, pause menu, connecting screen. Not the debug overlay or console (`console-commands.md`). Style: Source, leaning Left 4 Dead: dark see-through rounded boxes, amber text, red for danger, plain word menus bottom left.

## Where things are

| What | Where |
|---|---|
| The four canvases | `AppRoot.prefab`: `MainMenuCanvas` (`MainMenuScreen`), `HUDCanvas` (`HudController`), `PauseCanvas` (`PauseMenuScreen`), `ConnectingOverlay`. `UIRoot` switches them |
| Layout and look | The objects under the canvases: edit them in the prefab |
| Colours | `Data/UI/UI Theme.asset` (`UiTheme`): text, dim text, danger, box, menu and pause backgrounds. Every coloured element has a `UiThemeColour` (role: Text, Dim, Danger, Box, Menu/Pause Background, Menu Item) that takes its colour from there; the HUD uses the same colours for what it changes while playing |
| Font | `UI/Fonts/BarlowCondensed-Regular.ttf` and its TMP asset, `BarlowCondensed-Regular SDF` |
| Sprites | `UI/Sprites/`: Box (rounded, sliced: every panel), White (lines, bars), Ring (revive), Dot (leader line's end), Vignette (hurt flash) |

## Changing it

Edit the objects in `AppRoot.prefab` (open the prefab; the scenes' AppRoot instances should carry no UI overrides). It's laid out for 1920 x 1080, scaled by screen height, anchored to the corners. Keep to the style: dark see-through Box panels, amber text (Barlow Condensed, caps, a little letter spacing), the big numbers bold. **Colours come from the UI Theme**: change them there, not on the objects (a `UiThemeColour` overwrites them). Edits show at once in Play mode and in Prefab Mode; the AppRoot copies in the scenes keep their saved colours in the Editor (applying there would make scene overrides) and pick the theme up when playing. A new coloured element: add `UiThemeColour`, set the theme and a role (alpha below 1 for something fainter, e.g. the crosshair at 0.9). A menu item is a Button on its text with role Menu Item: the theme's dim colour, bright under the mouse. What the HUD colours itself (health number and box, downed title and bar fill, teammate value and row box) has one too, for the Prefab Mode preview; while playing the HUD sets those every frame (red when low, the hurt flash), so it wins. Left without one: the hurt flash (all HUD), the downed screen's black tint, the key icons. The layout was first made by a one-off builder (removed; it's in the git history, commit fd73d2a).

While paused, the HUD's Canvas is switched off (`UIRoot`), not the object: it keeps updating underneath (timers, the downed grey).

## The HUD

| Part | Where | Shows |
|---|---|---|
| Health | bottom left | Out of 100. Red under 30%. The box flashes red when hurt |
| Teammates | above health | Every other player: name, health, or REVIVING / DOWNED (red box) / DEAD |
| Ammo | bottom right | The form's name, the round count. Hidden while holstered |
| Crosshair | middle | Four lines and a dot. Hidden while down or dead |
| Revive ring | round the crosshair | Fills while you revive someone; REVIVING PLAYER 2 under it |
| Prompt | below right of the crosshair | Key icon and verb; a leader line to the part it's for. Hidden while you hold Interact on something that takes a while (a revive; any `IsHeldUse` interactable) |
| Hints | bottom middle | Get out / Drop / Throw, when what you're doing changes, then fade |
| Hurt | screen edges | A red flash per hit (stronger for bigger hits); a slow pulse when low |
| Downed | middle, lower | BLEEDING OUT (seconds, a red bar emptying), BEING REVIVED BY … (a bar filling), DEAD / RESPAWNING IN 5. The world turns grey (a global URP volume the HUD makes; needs Post Processing on the player's camera, warns if off) |

Texts are only rebuilt when what they say changes (no garbage per frame). Bleed-out time, revive progress and the respawn countdown come from `CharacterLife`'s synced clocks (`LifeNet`), so every player's HUD shows them.

Names: `CharacterRoot.DisplayName`, "Player 1" (the host), "Player 2"…, until there are player names.

## Menus

Main menu: HOTSHOT, then HOST GAME, the address box (empty = 127.0.0.1), JOIN GAME, QUIT. Pause: PAUSED, RESUME, DISCONNECT, QUIT. Items are words that brighten under the mouse (a Button tinting its text). Connecting: CONNECTING with animated dots (`UiEllipsis`).
