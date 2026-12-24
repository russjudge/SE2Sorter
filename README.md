# SE2Sorter

Built with Claude Code

Space Engineers 2 prototype plugin: the Conveyor Sorter works like the one in Space Engineers 1. It is a one-way
conveyor link that can whitelist or blacklist items, in both the large-grid and small-grid sizes.

## Before you run it

This is a prototype plugin, not part of the game. A plugin is code that runs inside Space
Engineers 2 with the same access to your PC as any program you start, and it is not signed or
checked by anyone. Only run it if you trust the person who gave you this zip, and back up any
save you care about first.

## Try it

1. Unzip anywhere. Keep the `Content` folder next to `SE2Sorter.dll`.
2. Double-click `launch.cmd`. It finds Space Engineers 2 through Steam and starts it with the plugin.
   If it can't find Steam, run `.\find-game.ps1 -SteamDir "<folder containing steam.exe>"` once in PowerShell.
3. Load a world (creative is quickest). Build: cargo container -> conveyor -> **Conveyor Sorter** -> conveyor ->
   cargo container, on a powered grid.
4. Open the ship's terminal, go to the **Control** page and select the sorter. Its **Filter** section has
   **Whitelist** (off = blacklist), **Drain all**, **Allow opposite flow**, and a tick list of every item.
5. Move items between the two containers (drag in the inventory screen). Only the direction from the sorter's
   **back** port to its **front** port works, and only for items the filter lets through.

Prefer starting from Steam? Add this to the game's Launch Options instead:
`-plugins:"C:\full\path\to\SE2Sorter.dll"`

## What it does

- **One-way**: items cross the sorter only from its back port to its front port. This holds for everything the
  game moves over conveyors: automatic pushes and pulls between blocks, production blocks fetching inputs, and
  your own transfers in the inventory screen.
- **Whitelist / blacklist**: with Whitelist on, only ticked items pass; with it off, every item except the
  ticked ones passes. A new sorter is a blacklist with nothing ticked, so everything passes, one way.
- **Drain all**: the sorter actively pulls the items its filter allows from the back side and pushes them through
  to the front side, like SE1's "Drain All".
- **Allow opposite flow**: an extra option the game has. It lets items go front -> back without filtering.
  SE1 had no such option; leave it off for SE1 behaviour.
- **Switched off** (the block's on/off switch), the sorter stops being one-way.
- The block is listed as **Conveyor Sorter**, without "(No Functionality)", in every language.
- **Saved with the world**: the filter settings are part of the block, so they are saved, restored on loading, and
  copied with copy/paste and blueprints.

All of this is the game's own conveyor filter, which is already in the game but not yet fitted to the sorter. The
plugin fits it to both sorter sizes while the game loads its definitions. No game file is changed.

## Keys

None. Everything is on the terminal's Control page.

## Known limits

- Prototype: single player only.
- Built against Space Engineers 2 4.1.1.97 (Steam). If a game update changes the sorter block, the plugin leaves
  it alone (and says so in its log) rather than risk worlds not loading.
- **Without the plugin** a world should still load: by the game's code its sorters become the stock block again
  and their filter settings are dropped (saving then loses them for good). Not tested yet: back up first.
- The item list is the game's own: every item, unsorted, no search.

## Logs

- Plugin: `%APPDATA%\SpaceEngineers2\Sorter\`
- Game: `%APPDATA%\SpaceEngineers2\Temp\Logs\` (search for "Plugin NOT loaded" if nothing happens)

## Third-party

Uses [Harmony](https://github.com/pardeike/Harmony) (`0Harmony.dll`), MIT licence - see
`0Harmony-LICENSE.txt`.

## Build from source

`run-game.ps1` builds, deploys a copy to `bin\Deploy` and launches the game.
`package.ps1` makes the shareable zip in `dist\`.
`Content\Sorter\*.def` are the definition files (game JSON); saves refer to their GUIDs, so never change those.
