# Cabinet Looter

Open any drawer of a filing cabinet and loot the whole cabinet from one window.

In vanilla every drawer is its own container: open it, search it, close it, open the next. With
Cabinet Looter, opening any drawer shows all of that cabinet's drawers side by side and searches
them one after another.

## Features

- **The whole cabinet in one window.** Every drawer gets its own grid, with a heading showing its
  state: not searched, searching, partly searched, empty, or how many items it holds.
- **Normal searching.** Drawers are searched at the usual speed with your Search and Attention
  skills. Items still turn up one by one.
- **The loot is untouched.** Each drawer keeps the loot the raid gave it. Nothing is rerolled,
  copied, deleted or moved into your inventory for you.
- **Progress is kept.** Closing the window interrupts searching, as in vanilla. Opening any drawer
  of that cabinet again picks up where it left off.
- **The search bar follows along.** SEARCHING and the timer stay up until the last drawer is done.
  The X stops the whole cabinet, and SEARCH carries on with what is left.
- **Drawers slide open as they are searched,** with their sound, so a looted cabinet looks looted.
- **Click a drawer's heading** to start or stop that drawer on its own. If another search is running,
  it waits its turn.
- **Cabinet clusters (optional, off by default).** Also show the cabinets standing right beside
  the one you opened, one row per cabinet. Cabinets on the other side of a wall are left out.

## Settings

Press F12 in game (BepInEx Configuration Manager).

| Setting | Default | |
| --- | --- | --- |
| Show the whole cabinet | on | Off restores vanilla. |
| Search every drawer automatically | on | Off: click a heading to search a drawer. |
| Resume half-searched drawers | on | Vanilla makes you press Search again. |
| Slide drawers open as they are searched | on | Off: only the drawer you opened moves. |
| Include cabinets standing next to it | off | Cluster mode. |
| Largest gap between cabinets (metres) | 0.3 | Measured side to side. |
| Most cabinets in a cluster | 4 | The nearest ones are kept. |
| Log cabinet details | off | For bug reports: writes what it found to `BepInEx\LogOutput.log`. |

## Install

Unzip over your SPT folder so `CabinetLooter.dll` lands in `BepInEx\plugins`. Client only, no
server part. **This is the SPT 4.0.x backport** (branch `backport-4.0.x`); for SPT 4.1.x use the
main release.

## Good to know

- Ctrl+click on an item in any drawer moves it to your inventory. Ctrl+click from your inventory
  puts the item in the drawer you opened or, if that is full, the next searched drawer with room.
- Empty drawers in a scav raid are SPT, not this mod: when SPT cuts a scav raid's loot by half
  or more, every one-item container on the map (every drawer) spawns empty.
- Fika: not tested yet. Searching is per player and taking items goes through the host as usual,
  so it should behave like two players at one container always have. Other players only see the
  drawer you opened slide open, not the rest.

## Building

```
scripts\pack.ps1 -SPTPath H:\SPT2026            # build and zip into dist\ (needs a 4.0.x install)
scripts\pack.ps1 -SPTPath H:\SPT2026 -Install   # also copy into BepInEx\plugins
```

Run from PowerShell. Compiles against the SPT-patched `Assembly-CSharp.dll`, so start the game
through the SPT Launcher once before the first build.
