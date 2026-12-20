# UI (HUD and menus)

The game's screens: main menu, HUD, pause menu, connecting screen. Not the debug overlay or console (`console-commands.md`). Style: Source, leaning Left 4 Dead: dark see-through rounded boxes, amber text, red for danger, plain word menus bottom left.

## Where things are

| What | Where |
|---|---|
| The four canvases | `AppRoot.prefab`: `MainMenuCanvas` (`MainMenuScreen`), `HUDCanvas` (`HudController`), `PauseCanvas` (`PauseMenuScreen`), `ConnectingOverlay`. `UIRoot` switches them |
| The look | `Data/UI/UI Theme.asset` (`UiTheme`): font, colours, sizes, sprites |
| The layout | `Scripts/Editor/UI/UiBuilder.cs`, run from **Tools > Hotshot > Rebuild UI** |
| Font | `UI/Fonts/BarlowCondensed-Regular.ttf`, its TMP asset beside it (made by the rebuild) |
| Sprites | `UI/Sprites/` (Box, White, Ring, Dot, Vignette), made by the rebuild once; edit freely |

## Changing it

Change the theme (or the builder for layout), then **Tools > Hotshot > Rebuild UI**. The rebuild keeps the four canvases and their scripts (and their settings, e.g. the HUD's Key Icon Set), throws away everything under them, builds it again and rewires every reference and button. **Hand edits under the canvases are lost on the next rebuild.** It's all laid out for 1920 x 1080, scaled by screen height, anchored to the corners.

## The HUD

| Part | Where | Shows |
|---|---|---|
| Health | bottom left | Out of 100. Red under 30%. The box flashes red when hurt |
| Teammates | above health | Every other player: name, health, or REVIVING / DOWNED (red box) / DEAD |
| Ammo | bottom right | The form's name, the round count. Hidden while holstered |
| Crosshair | middle | Four lines and a dot. Hidden while down or dead |
| Revive ring | round the crosshair | Fills while you revive someone; REVIVING PLAYER 2 under it |
| Prompt | below right of the crosshair | Key icon and verb; a leader line to the part it's for |
| Hints | bottom middle | Get out / Drop / Throw, when what you're doing changes, then fade |
| Hurt | screen edges | A red flash per hit (stronger for bigger hits); a slow pulse when low |
| Downed | middle, lower | BLEEDING OUT (seconds, a red bar emptying), BEING REVIVED BY … (a bar filling), DEAD / RESPAWNING IN 5. The world turns grey (a global URP volume the HUD makes; needs Post Processing on the player's camera, warns if off) |

Texts are only rebuilt when what they say changes (no garbage per frame). Bleed-out time, revive progress and the respawn countdown come from `CharacterLife`'s synced clocks (`LifeNet`), so every player's HUD shows them.

Names: `CharacterRoot.DisplayName`, "Player 1" (the host), "Player 2"…, until there are player names.

## Menus

Main menu: HOTSHOT, then HOST GAME, the address box (empty = 127.0.0.1), JOIN GAME, QUIT. Pause: PAUSED, RESUME, DISCONNECT, QUIT. Items are words that brighten under the mouse (a Button tinting its text). Connecting: CONNECTING with animated dots (`UiEllipsis`).
