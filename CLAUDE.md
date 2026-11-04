# CabinetLooter -- working notes for Claude

Opening any filing-cabinet drawer shows every drawer of that cabinet in the one loot panel and
searches them one after another. Optional cluster mode adds the cabinets standing next to it.
Client only, one BepInEx plugin. Repo https://github.com/JoelHauser/CabinetSearch.git (the mod is
called Cabinet Looter, the repo CabinetSearch).

## Next: 1.0.4 / 0.5.4 (committed, not released)

Written 2026-11-03 from the decompiled client. 1.0.4 ran on Reserve the same day and Joel was happy
with it: LogOutput.log has 6 cabinets shown (2 of them clusters), 14 searches and no mod errors, with
slide and cluster mode on. The log has no top-bar X press, so X then SEARCH may not have been
exercised, and it cannot show whether Ctrl+click fell through to another drawer. 0.5.4 is compiled
against 4.0.x but has not been run. What each change is, and what is still worth checking:

- **Drawers slide open as they are searched** (`SlideOpen`, setting on by default): the door calls
  of `MovementState.ExecuteDoorInteraction` (`SetUser`, `LockForInteraction`, `Interact`), not
  `Player.ExecuteInteraction`, which also stands a prone player up and plays the hands' interaction.
  Fika's `FikaPlayer` only sends door packets from that route, so other players do not see these
  drawers move. Check in game: the sound with four drawers, the prompt on a drawer opened this way,
  and whether a Fika host's door sync puts them back.
- **X then SEARCH**: vanilla hides the button once the opened drawer is done, so `ApplyTopBar` shows
  it while `_chainStopped` and drawers are left. `SearchButtonToggled` also re-runs
  `UpdateSearchState`, as the bar could stay on SEARCHING. Vanilla's own handler then runs
  `SearchContents` on the finished opened drawer: from the code, a no-op that holds the slot briefly.
- **Heading clicks**: work on a partly searched drawer with resume off (`IsUnfinished`), and queue if
  the slot is busy (`_queue`, heading says QUEUED; a second click cancels).
- **Rows no longer jump**: a column reserves its grid's height while the grid is hidden.
- **Ctrl+click from the player** falls through to the next searched drawer with room: a prefix on
  `ItemUiContext.QuickFindAppropriatePlace` reorders `_rightPanelItem`, as vanilla uses `.First()`.
  Check with UIFixes on, which also patches that method.

## Latest release: 1.0.3 / 0.5.3 (released 2026-10-21, heading fix confirmed in raid)

1.0.1 and 1.0.2 / 0.5.2 are full releases. 1.0.3 (main) and 0.5.3 (backport-4.0.x) fix two
sp-mod.com reports (mod 3103). The heading fix is confirmed in raid; the 4x4 layout has not been seen in game:

- **Drawers overlapped with bigger containers** (orion88, on 1.0.2, screenshot
  https://ibb.co/Qj81Bn3X): with a container-size mod making drawers 4x4, the columns were still
  panel width / drawers, so each grid ran under the next and those items could not be clicked.
  `Build` now makes a column at least as wide as the widest drawer grid (`Grid.GridWidth` x 63,
  the cell size `GridView` uses) and wraps drawers that do not fit onto another row of the same
  cabinet. 2x2 cabinets lay out exactly as before (four columns of 149).
- **Headings still jumped left once per launch** (wy189, 2026-10-11, on 1.0.2 and 0.5.2, "only
  during the first search after launching the game"). Cause, from the decompiled
  `SearchableItemView`: an unsearched drawer's grid is hidden until its search reveals it
  (`ShowContents` hands it to the search view; `ShowGrids` runs only on `OnShowGrids`), and ours
  are shown only once searched. On the first cabinet of a launch no grid is on screen, so
  `MeasureHeadingShift` has nothing to measure, the headings sit at shift 0 and jump when the
  first search ends; the static shift hid it for the rest of the session. The measured shift is
  now saved to `BepInEx\config\CabinetLooter.heading-offset.txt` and loaded at launch, so the jump
  can happen at most once per install. The first release of 1.0.3 still jumped on the first cabinet of a fresh install (nothing saved yet); that run measured `Headings shifted -1.75 to line up with Border` (the border_shadow sprite has a 3 px transparent margin). `DefaultHeadingShift = -1.75` is now the starting value when no file is saved. Joel confirmed in raid on 2026-10-21, with the file moved away, that the headings no longer move; the live measurement matched within 0.01, so it logged no shift. v1.0.3 / v0.5.3 were re-tagged onto this code.

`pack.ps1` no longer puts the README in the zip: Joel's rule, never ship a README inside a release zip.

## Releasing

Two lines of releases, always in pairs: `main` for SPT 4.1.x (`v1.0.x`, zip
`CabinetLooter-<ver>.zip`, title "Cabinet Looter <ver>") and `backport-4.0.x` for SPT 4.0.x
(`v0.5.x`, zip `CabinetLooter-<ver>-SPT4.0.x.zip`, title "Cabinet Looter <ver> (SPT 4.0.x)"). A fix
goes to main first and is cherry-picked, then the 4.0.x name table at the top of that branch's
CLAUDE.md is applied to whatever it touches; the version lines always conflict. Notes open with a bold "For SPT
4.x.x" line linking the other line's matching release, then `## Fixed` (or `## Added`) and the same
`## Install` paragraph. The version is in the csproj `<Version>` and `PluginVersion`, and
`pack.ps1` refuses to pack if they disagree. Zips are built only on the home machine.

## This is the `backport-4.0.x` branch

Same code as main 1.0.0 (1cbdb9e), released as **0.5.0** (tag v0.5.0, 2026-10-04), rebuilt for SPT 4.0.x (EFT 0.16.9.4008), whose
Assembly-CSharp is still partly obfuscated. Build with `scripts\pack.ps1 -SPTPath H:\SPT2026`;
the zip is `CabinetLooter-<ver>-SPT4.0.x.zip`. The mod references no spt-* assembly, so SPT's
plugin version gate does not apply. To carry a fix over from main, cherry-pick it, then apply
this table to whatever it touches. Each mapping was confirmed against the 4.0.x client (caller
bodies line for line, unique parameter signature, or matching IL), not guessed from names.

| 4.1.x (main) | 4.0.x | how confirmed |
|---|---|---|
| `ItemContext` / `.Source` | `ItemContextAbstractClass` / property `.ItemContextAbstractClass` | SimpleStashPanel.Show signature; Source getter body |
| `InventorySelectableItemContext` | `GClass3458` | SimpleStashPanel.Show body, same `CreateFromDefaultContext` |
| `DefaultItemContext` | `GClass3453` | subclass list; `GClass3450` (EmptyItemContext) CreateChild news it |
| `SearchableItem` | `SearchableItemItemClass` | declaration line for line |
| `SortingTable`, `ItemController` | `SortingTableItemClass`, `TraderControllerClass` | Show / Configure signatures |
| `InteractionContextHelper.OnContainerOpen` | `GetActionsClass.smethod_22` | only static method with that signature, same param names |
| `ItemUiContext.Configure` args `IEftSession, InsuranceCompany, Trader, QuestController` | `ISession, InsuranceCompanyClass, TraderClass, AbstractQuestControllerClass` | the 12-arg overload |
| `ItemUiContext._rightPanelItem` | `compoundItem_0` | Configure stores `rightPanelItems` at IL_0079 in both |
| `SearchableView.UpdateSearchState` | `method_2` | same `SearchOperations.ItemsChanged` subscription |
| `SearchableItemView._containedGridsView` | `containedGridsView_0` | field diff |
| `SimpleStashPanel._inventoryController` | `inventoryController_0` | field diff |
| `PlayerInventoryController.Player` | `Player_0` | only Player-typed field |
| `DateTimeExtensions.UtcNow` | `EFTDateTimeClass.UtcNow` | |
| `LayersMaskController` | `LayerMaskClass` | owner of `HighPolyWithTerrainMask` |
| `ItemManipulator` | `InteractionsHandlerClass` | owner of `QuickFindAppropriatePlace` and `EMoveItemOrder` |
| `Player.ExecuteInteraction` | `Player.vmethod_1` | same signature, same body |

4.1 made the views' `[SerializeField]` fields public; in 4.0 they are private with the same names
(`_searchButton`, `_searchTimer`, `_unsearchedPanel`, `_filterPanel`, `_simplePanel`,
`_containerName`, `_gridsContainer`, `_containedGridsTemplate`), so they are read through
`FieldRefAccess` at the top of `CabinetSession`. Every string name there was checked against the
4.0.x assembly with Cecil (name and field type). Not yet run in a 4.0.x raid.

## State as it stands

**0.1.0 ran on Reserve on 2026-10-03 and worked** (LogOutput.log): cabinets found, drawers
searched in order, cluster mode found real rows of 2 and 3 side-by-side cabinets. No Cabinet
Looter errors in LogOutput.log or Player.log. Joel reported two problems:

- **Cramped UI.** Headings were 15pt with long "NOT SEARCHED - CLICK TO SEARCH" strings, no spacing,
  and vanilla's "UNSEARCHED" overlay sat across the whole scroll area, over every drawer.
- **Scroll wheel broken with Inventory Walker.** Cause found in code, not yet confirmed in game:
  headings were `Button`s. EFT's UI uses Unity's stock `StandaloneInputModule`, and the Unity
  "Horizontal"/"Vertical" axes include A/D and W/S (read from globalgamemanagers' InputManager).
  A clicked Button stays selected and gets Move events from WASD, which navigated selection onto
  the scrollbar and moved it while walking. "Submit" includes Space, so jumping also clicked it.

**0.1.1 (installed 2026-10-03, not yet run):** headings are a 20px bar (`Headings.cs`), name left
at 12pt, short coloured state right at 11pt, clicked through a plain `IPointerClickHandler`
(`HeadingClick`, never selectable). 6px spacers between drawers; in cluster mode a bold
"CABINET n" title per cabinet. The UNSEARCHED overlay is hidden while a cabinet is shown (postfix
on `SearchableView.UpdateSearchState`). No search is started once the player is dead (a single
post-death NullReferenceException in PlayerInventoryController.CanExecute was seen; its source
is not known, this only rules the mod out of it).

```
scripts\pack.ps1 -SPTPath H:\SPT4.1.X            # build + zip into dist\
scripts\pack.ps1 -SPTPath H:\SPT4.1.X -Install   # also copy into BepInEx\plugins
```
Run through PowerShell, not Bash. Compiles against the **patched** Assembly-CSharp (the build
refuses to run if `Assembly-CSharp.dll.spt-bak` is missing).

**"Did this remove all loot?" (Joel, 2026-10-03, on 0.1.1).** Checked: the mod's only item calls
are SearchContents/StopSearching; Destroy only hits its own UI objects; context Dispose only
unsubscribes events; the widened `_rightPanelItem` is only read (quick move, PlayerCollections).
Loot is generated by the server before the raid. And SPT's Reserve `staticLoot.json` gives the
Drawer template exactly 1 item 100% of the time, every Reserve drawer alwaysSpawn, so empty
drawers there point at the panel not drawing items, not at missing loot. Then a screenshot: 0.1.1 layout looks right, but every drawer of a 2-cabinet cluster read EMPTY.
That label comes from the item itself (`GetFirstLevelItems`, which counts every normal item), so
those drawers really held nothing when the panel opened. The searches did run. The server log
shows the raid got far less container loot: Reserve static items 1484 / 1536 / 1636 in earlier
raids, **948** (595 containers vs ~605) in this one (18:16 UTC). Same server mods loaded. Where the
drawer loot went: **SOLVED, not the mod.** That raid was a Scav raid (`/raid/profile/scavsave`).
SPT's `RaidTimeAdjustmentService` cuts loot for scav raids (location.json `scavRaidTimeSettings`,
Reserve: 95% chance, cut 20-60%, static min 40%) by scaling `StaticLootMultiplier`, and
`LocationLootGenerator.GetWeightedCountOfContainerItems` returns `(int)Math.Round(multiplier *
drawnCount)`. Drawers always draw 1, so a 50% or 60% cut gives round(0.5)=0 / round(0.4)=0
(banker's rounding): every drawer on the map spawns empty. ~36% of Reserve scav raids.

Scroll: the wheel only worked over the grids, not the empty space beside them (no raycast target
there; vanilla's one grid fills the panel). 0.1.2 adds an invisible full-size raycast Image behind
Content's children (`CreateScrollCatcher`, ignoreLayout).

**0.1.2** (installed 2026-10-03, not yet run) = scroll catcher + a debug-only dump: each
drawer's real item count at Build (before any search), and Content's layout 3 s later.

**0.1.2 ran in a PMC raid on Reserve (2026-10-03): worked.** Every drawer held 1 item at Build;
the chain searched all 8 of a cluster; reopening showed the same items, all searched. Layout dump:
Content has VerticalLayoutGroup (controls width+height, no force-expand, spacing 0) and
ContentSizeFitter Preferred/Preferred, pivot top-left; viewport is 632 x 867. A drawer's grid
view is 126 x 128.

**0.1.3 (installed 2026-10-03, not yet run):** Joel asked for drawers side by side. One row per
cabinet (HorizontalLayoutGroup, 8 px spacing), one column per drawer (VerticalLayoutGroup:
32 px two-line heading, then the grid), columns sharing the viewport width (~150 px each for
four). Vanilla's opened-drawer grid view is moved into its column and handed back to Content in
Detach before the rows are destroyed. Searched drawers show "N ITEMS"; the opened drawer's bar
is brighter.

**0.1.4/0.1.5 (installed 2026-10-03, not yet run):** the top bar ("SEARCHING", X, timer) is vanilla's
`SearchableView` and only follows the opened drawer, so it vanished once that drawer finished.
The `UpdateSearchState` postfix now retargets it (`ApplyTopBar`) to whichever cabinet drawer is
searching: `SetEnabled(true)`, active, `SetSearchStatus(true)`, `_searchTimer.Show(op.StartTime)`,
the same calls vanilla makes. Vanilla refreshes it on every `SearchOperations.ItemsChanged`, and 0.1.5
holds it through the switch between drawers too: with no search running but `ChainHasNext()`
(the same test Tick uses to start the next drawer), the bar stays up with the timer at zero. Our own subscription to
`_searchButton.OnSearchStatusChanged` makes X stop every running drawer and the chain
(`_chainStopped`); SEARCH resumes it.

**1.0.0 released on GitHub 2026-10-03** at Joel's request: the 0.1.5 code, version bumped, with a
simpler README and `MOD-PAGE.md` (Forge description). Last version actually run in game is 0.1.2;
the side-by-side layout, the persistent search bar and both scroll fixes have not been seen in a
raid yet. The README and mod page deliberately make no Inventory Walker claim until they have.

**1.0.1 / backport 0.5.1** slide each heading's bar sideways (`AlignHeadings`) to line up with
the leftmost pixel actually drawn in a grid view (the Border sprite, net of its transparent
margin). **Bug report (sp-mod.com comments, wy189, 2026-10-07, on both builds, with a GIF):** the
headings appear, then jump a few pixels left. The GIF showed exactly a 0.25 s delay, which is the
re-measure interval: the first measurement ran in `Build` before Unity had laid out the new rows,
was thrown out, and the shift only arrived with the next one. **1.0.2 on main, 0.5.2 on this
branch (not built or run yet, written on a machine without the SPT install):** `Build` forces a
layout pass on Content before its first Tick, the shift is static (one template, so one value for
the game) and is applied to every heading on every tick, only the measuring is on the timer. No
4.0.x name was involved: the cherry-pick conflicted only on the version lines. Building
and releasing both: see *NEXT* at the top.

## What the next raid test has to look at

1. `BepInEx\LogOutput.log` has `Cabinet Looter 0.5.2 loaded.` (1.0.2 on main) If instead it says the patches
   could not be applied, a target signature has changed.
2. Turn on **Log cabinet details** (F12). Opening a drawer should log `Opened card_file_box_0N ...`
   and `Showing N drawers from 1 cabinet(s).` No `Showing` line means the panel attach failed or
   the identity check (`item != pending.OpenedItem`) did not match.
3. The look of the panel: do headings and the extra 2x2 grids stack under the first drawer in the
   scroll area? Headings were given a fixed 320x24 rect and a LayoutElement because whether
   Content's VerticalLayoutGroup controls child width is not known.
4. Ctrl+click on an item in a non-opened drawer must go to the player, not into the opened drawer.
5. Switch Gear -> Health -> Gear tabs with a cabinet open: the drawers must come back.
6. Test with UIFixes on (it patches `ItemUiContext.QuickFindAppropriatePlace` and references
   `SimpleStashPanel`) and with maschine-AutoCorpseSearch on (it can start container searches too;
   both sides check `SearchOperations` before starting, so they should not double up).

## Verified facts this rests on (2026-10-03)

**Cabinet structure**, read with UnityPy from the scene files of all ten maps (byte-grep a drawer
id across `EscapeFromTarkov_Data\level*` to find the scene, then walk transforms):
- Drawer = `LootableContainer`, template `578f87b7245977356274f2cd`, 2x2 grid, on GameObject
  `card_file_box_0N` (layer 22, own BoxCollider). Cabinet = parent GameObject `card_file`.
- No drawer outside a `card_file`, no parent holding two cabinets. Most have 4 drawers; Lighthouse
  (Treatment), Ground Zero and Streets have some with 1-3.
- All four drawers share one pivot. Order comes from collider bounds, never transform position.
- Server `statics.json` groupIds are area spawn budgets, not cabinets. Drawer ids repeat across maps.

**Client code paths** (`ilspycmd -p` of the patched Assembly-CSharp):
- `InteractionContextHelper.OnContainerOpen(owner, callback, lootableContainer, initialDistance)`:
  every drawer open passes here, then `GamePlayerOwner.ShowInventoryScreenLoot(rootItem)`.
  `Player.Interact(IItemOwner)` is a no-op success outside live EFT.
- `ItemsPanel.Show` -> `SimpleStashPanel.Show(lootItem, ..., sourceContext.CreateChild(lootItem), ...)`
  -> `_simplePanel` (`SearchableItemView`, on the same GameObject as the panel) -> its
  `ContainedGridsView` parented into `_gridsContainer` = `Mask/Scroll Area/Content`, which has a
  VerticalLayoutGroup (prefab in level44, `Common UI/InventoryScreen/Items Panel/Stash Panel/Simple Panel`).
- **In raid the screen's context is `EmptyItemContext`, whose `CreateChild` returns a
  `DefaultItemContext` with no Source.** So `openedContext.Source` is null in raid; siblings get
  `new DefaultItemContext(item, viewType)`, which is what vanilla does there.
- `ItemUiContext.Configure` (12-arg overload) stores `rightPanelItems` in `_rightPanelItem`.
  `QuickFindAppropriatePlace` treats an item not under any of them as player-side, so with only the
  opened drawer registered, Ctrl+click on another drawer's item moves it INTO the opened drawer.
  All drawers are registered, opened one first.
- Search: `PlayerSearchController` keeps a per-raid HashSet of searched items plus per-item known
  flags. `SinglePlayerSearchContentOperation`: 2 s open on first search, 1-2 s per item (Attention
  speeds it). One at a time, two with elite Attention (`CanStartNewSearchOperation`).
  `SearchableView.Close` calls `StopSearching` on its drawer; found items stay found.
- Gear and Health tabs share one `ItemsPanel`, so a tab switch closes and re-shows the panel. The
  session is parked in `_pending` on close so the re-show finds it.

**Fika** (source cloned from project-fika/Fika-Plugin main @118cccb, not installed here):
search operations are not replicated (`ClientInventoryController.Execute` skips
`SinglePlayerSearchContentOperation`); item moves go to the host as descriptors, the host resolves
items by id and runs them, a lost race fails and resyncs that client. No "opened container" check
on the host (`ObservedInventoryController.CanExecute` returns true). Container door packets are
only for the drawer actually opened, which the mod leaves to vanilla.

## Cluster mode

`Cabinets.FindCluster`: one `Physics.OverlapBoxNonAlloc` per cabinet, around the union of its
drawer colliders expanded by the gap, on the opened drawer's own layer (taken from the drawer, not
a named mask). A neighbour is kept only if a ray between the two cabinets' centres
(`LayersMaskController.HighPolyWithTerrainMask`) hits nothing outside the two cabinets'
hierarchies, so a cabinet behind a wall is excluded. Nearest first, capped by config. Runs once per
drawer opening, never on a timer.

Not yet seen in game: whether the drawer BoxColliders are what the overlap finds (layer 22 was read
from the scene), and whether the wall test lets real side-by-side cabinets through.
