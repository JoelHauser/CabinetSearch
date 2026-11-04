using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.InventoryLogic.Operations;
using EFT.UI;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CabinetLooter
{
    /// <summary>
    /// One opened cabinet (or cluster), from the moment a drawer is opened until the loot panel
    /// closes.
    ///
    /// How the loot panel is extended. Vanilla shows the opened drawer through the panel's
    /// <see cref="SearchableItemView"/>, which drops the drawer's <see cref="ContainedGridsView"/>
    /// into the scroll area's <c>Content</c> object. Content has a VerticalLayoutGroup (read off
    /// the prefab in level44), so every other drawer gets its own heading and its own grid view
    /// added to Content, and they stack and scroll with the first. Each grid view is bound to its
    /// real drawer item through its own item context, exactly as vanilla binds the first, so
    /// dragging, quick moves, filters and the hidden "?" items all behave as they do in vanilla.
    ///
    /// The search button and timer in the panel's top bar belong to the opened drawer and are left
    /// alone. The big "UNSEARCHED" overlay is hidden while the cabinet is shown, because it covers
    /// the whole scroll area and so every drawer, not just the one it is about; each drawer's
    /// heading says its own state instead, and clicking a heading starts or stops that drawer.
    /// </summary>
    internal sealed class CabinetSession
    {
        private sealed class Entry
        {
            public LootableContainer Container;
            public SearchableItemItemClass Item;
            public int CabinetIndex;
            public int DrawerIndex;
            public bool IsOpened;

            public DrawerHeading Heading;
            public ContainedGridsView Grids;
            public ItemContextAbstractClass RawContext;
            public GClass3458 Context;
            public bool GridsShown;

            /// <summary>Seen searching since the last tick; a search that then vanishes unfinished was stopped.</summary>
            public bool WasSearching;

            /// <summary>Stopped by the player, or failed. Not started again automatically while the panel is open.</summary>
            public bool Stopped;

            /// <summary>Started by this mod once already. A drawer is never auto-started twice per showing.</summary>
            public bool Started;

            public string Label => "DRAWER " + (DrawerIndex + 1) + (IsOpened ? " (OPENED)" : string.Empty);

            public string LogName => "cabinet " + (CabinetIndex + 1) + " drawer " + (DrawerIndex + 1);
        }

        // 4.0.x names. SPT 4.0's Assembly-CSharp keeps the views' serialized fields private (4.1
        // made them public) and leaves the plain fields obfuscated, so every one is reached here.
        // FieldRefAccess throws when the class loads if a name is wrong, so a mismatch fails loudly.
        private static readonly AccessTools.FieldRef<SearchableItemView, ContainedGridsView> ContainedGridsViewRef =
            AccessTools.FieldRefAccess<SearchableItemView, ContainedGridsView>("containedGridsView_0");

        private static readonly AccessTools.FieldRef<SearchableItemView, ContainedGridsView> ContainedGridsTemplateRef =
            AccessTools.FieldRefAccess<SearchableItemView, ContainedGridsView>("_containedGridsTemplate");

        private static readonly AccessTools.FieldRef<SearchableItemView, Transform> GridsContainerRef =
            AccessTools.FieldRefAccess<SearchableItemView, Transform>("_gridsContainer");

        private static readonly AccessTools.FieldRef<SimpleStashPanel, InventoryController> PanelInventoryControllerRef =
            AccessTools.FieldRefAccess<SimpleStashPanel, InventoryController>("inventoryController_0");

        private static readonly AccessTools.FieldRef<SimpleStashPanel, FilterPanel> PanelFilterRef =
            AccessTools.FieldRefAccess<SimpleStashPanel, FilterPanel>("_filterPanel");

        private static readonly AccessTools.FieldRef<SimpleStashPanel, SearchableItemView> PanelSimplePanelRef =
            AccessTools.FieldRefAccess<SimpleStashPanel, SearchableItemView>("_simplePanel");

        private static readonly AccessTools.FieldRef<SimpleStashPanel, TextMeshProUGUI> PanelContainerNameRef =
            AccessTools.FieldRefAccess<SimpleStashPanel, TextMeshProUGUI>("_containerName");

        private static readonly AccessTools.FieldRef<SearchableView, SearchButton> SearchButtonRef =
            AccessTools.FieldRefAccess<SearchableView, SearchButton>("_searchButton");

        private static readonly AccessTools.FieldRef<SearchableView, TimerText> SearchTimerRef =
            AccessTools.FieldRefAccess<SearchableView, TimerText>("_searchTimer");

        private static readonly AccessTools.FieldRef<SearchableView, UnityEngine.UI.Button> UnsearchedPanelRef =
            AccessTools.FieldRefAccess<SearchableView, UnityEngine.UI.Button>("_unsearchedPanel");

        /// <summary>Built when a drawer is opened, waiting for its loot panel.</summary>
        private static CabinetSession _pending;

        /// <summary>The session whose sections are on screen.</summary>
        private static CabinetSession _current;

        private readonly List<Entry> _display;
        private readonly List<Entry> _searchOrder;
        private readonly int _cabinetCount;

        /// <summary>Titles and spacers, everything added to Content that is not a drawer's heading or grids.</summary>
        private readonly List<GameObject> _decorations = new List<GameObject>();

        private SimpleStashPanel _panel;
        private SearchableView _searchableView;
        private InventoryController _inventoryController;
        private IPlayerSearchController _searcher;
        private FilterPanel _filterPanel;
        private Transform _content;

        /// <summary>Vanilla's grid view for the opened drawer, while it sits in one of our columns.</summary>
        private ContainedGridsView _openedGrids;

        /// <summary>Unsubscribes our listener from the top bar's search button and its X.</summary>
        private Action _unsubscribeSearchButton;

        /// <summary>The player pressed the top bar's X: no more automatic searches this showing.</summary>
        private bool _chainStopped;

        /// <summary>Drawers whose heading was clicked while the search slot was busy, oldest first.</summary>
        private readonly List<Entry> _queue = new List<Entry>();

        private const float ColumnSpacing = 8f;
        private const float MinColumnWidth = 132f;

        /// <summary>One grid cell in UI units, as GridView lays them out.</summary>
        private const float GridCellSize = 63f;

        /// <summary>A grid view's frame above its cells: a 2x2 drawer's view is 126 x 128.</summary>
        private const float GridFrameHeight = 2f;

        /// <summary>
        /// How far every heading bar is slid sideways to line up with the grids' frames. Kept for
        /// the whole game, not per panel: every grid view comes from the one template, so the
        /// shift is the same for every cabinet, and a panel that starts with it never shows its
        /// headings moving. Also saved to a file and read back at the next launch: it can only
        /// be measured against a grid on screen, and vanilla hides a drawer's grid until it has
        /// been searched, so on the first cabinet after launch the headings sat unshifted through
        /// the whole first search and then jumped (reported on 1.0.2).
        /// </summary>
        private static float _headingShift = LoadHeadingShift();

        private static string HeadingShiftFile => Path.Combine(BepInEx.Paths.ConfigPath, "CabinetLooter.heading-offset.txt");

        private static float LoadHeadingShift()
        {
            try
            {
                if (File.Exists(HeadingShiftFile)
                    && float.TryParse(File.ReadAllText(HeadingShiftFile).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float shift)
                    && Mathf.Abs(shift) <= 20f)
                {
                    return shift;
                }
            }
            catch (Exception e)
            {
                CabinetLooterPlugin.Debug("Could not read the saved heading offset: " + e.Message);
            }
            return DefaultHeadingShift;
        }

        /// <summary>
        /// The shift as measured in game (SPT 4.1.x, 2026-10-21: "Headings shifted -1.75 to line up
        /// with Border", the border_shadow sprite's 3 px transparent margin). Used until a
        /// measurement is saved, so even the first cabinet after a fresh install starts lined up.
        /// </summary>
        private const float DefaultHeadingShift = -1.75f;

        private static void SaveHeadingShift(float shift)
        {
            try
            {
                File.WriteAllText(HeadingShiftFile, shift.ToString("R", CultureInfo.InvariantCulture));
            }
            catch (Exception e)
            {
                CabinetLooterPlugin.Debug("Could not save the heading offset: " + e.Message);
            }
        }

        /// <summary>When AlignHeadings next measures.</summary>
        private float _nextAlignAt;

        /// <summary>When the one-shot layout dump is due (debug logging only); 0 once written.</summary>
        private float _layoutDumpAt;

        private CabinetSession(List<Entry> display, int cabinetCount)
        {
            _display = display;
            _cabinetCount = cabinetCount;
            Entry opened = display.First(e => e.IsOpened);
            _searchOrder = new List<Entry> { opened };
            _searchOrder.AddRange(display.Where(e => e != opened));
        }

        public SearchableItemItemClass OpenedItem => _display.First(e => e.IsOpened).Item;

        public CompoundItem[] AllItems => _searchOrder.Select(e => (CompoundItem)e.Item).ToArray();

        private Player LocalPlayer => (_inventoryController as Player.PlayerInventoryController)?.Player_0;

        // ------------------------------------------------------------------ lifecycle

        /// <summary>From the OnContainerOpen prefix: the player is about to open this drawer's loot.</summary>
        public static void Prepare(LootableContainer opened)
        {
            _pending = null;
            if (!CabinetLooterPlugin.Enabled.Value || !Cabinets.IsDrawer(opened) || !Cabinets.IsUsable(opened))
            {
                return;
            }

            Cabinet cabinet = Cabinets.FindCabinet(opened);
            List<Cabinet> cabinets = CabinetLooterPlugin.IncludeNeighbours.Value
                ? Cabinets.FindCluster(cabinet, opened, CabinetLooterPlugin.NeighbourGap.Value, CabinetLooterPlugin.MaxCabinets.Value)
                : new List<Cabinet> { cabinet };

            var display = new List<Entry>();
            for (int c = 0; c < cabinets.Count; c++)
            {
                for (int d = 0; d < cabinets[c].Drawers.Count; d++)
                {
                    LootableContainer drawer = cabinets[c].Drawers[d];
                    display.Add(new Entry
                    {
                        Container = drawer,
                        Item = (SearchableItemItemClass)drawer.ItemOwner.RootItem,
                        CabinetIndex = c,
                        DrawerIndex = d,
                        IsOpened = drawer == opened
                    });
                }
            }

            CabinetLooterPlugin.Debug("Opened " + opened.name + " (" + opened.Id + "): "
                                      + string.Join("; ", cabinets.Select(Cabinets.Describe)));

            // A cabinet with a single usable drawer is just a container; leave it to vanilla.
            if (display.Count < 2)
            {
                return;
            }
            _pending = new CabinetSession(display, cabinets.Count);
        }

        /// <summary>
        /// From the ItemUiContext.Configure postfix. Vanilla registers only the opened drawer as
        /// the loot side. Quick move (Ctrl+click) treats any item not inside a registered loot
        /// container as player-side, so an item in another drawer would be "moved to the loot",
        /// that is, into the opened drawer. Registering every drawer makes Ctrl+click send it to
        /// the player. The opened drawer stays first, so Ctrl+click from the player still targets it.
        /// </summary>
        public static CompoundItem[] RightPanelItemsFor(CompoundItem[] rightPanelItems)
        {
            // Configure runs from the screen's OnShowStart, which should be before the panel
            // shows; the session on screen is checked as well so the order does not matter.
            if (rightPanelItems == null || rightPanelItems.Length != 1)
            {
                return null;
            }
            if (_pending != null && rightPanelItems[0] == _pending.OpenedItem)
            {
                return _pending.AllItems;
            }
            if (_current != null && rightPanelItems[0] == _current.OpenedItem)
            {
                return _current.AllItems;
            }
            // Some other loot screen: a drawer that was being opened never showed.
            _pending = null;
            return null;
        }

        /// <summary>
        /// From the ItemUiContext.QuickFindAppropriatePlace prefix. Vanilla only ever offers an item
        /// from the player the first loot-side container, so Ctrl+click failed on a full opened
        /// drawer however much room the others had. This puts the drawer that should take the item
        /// first: the opened one if it has room, otherwise the next searched one that does. A drawer
        /// not searched yet is passed over, as its grid is hidden and the item would vanish into it.
        /// Returns null for an item coming out of the cabinet, or with no cabinet on screen.
        /// </summary>
        public static CompoundItem[] RightPanelItemsForMoving(Item item, TraderControllerClass controller)
        {
            CabinetSession current = _current;
            if (current == null || current._searcher == null || current._searchOrder.Any(e => item.IsChildOf(e.Item)))
            {
                return null;
            }

            CompoundItem[] all = current.AllItems;
            if (CanTake(item, controller, all[0]))
            {
                return all;
            }
            Entry other = current._searchOrder.Skip(1).FirstOrDefault(e => current._searcher.IsSearched(e.Item) && CanTake(item, controller, e.Item));
            if (other == null)
            {
                return all;
            }
            return new CompoundItem[] { other.Item }.Concat(all.Where(i => i != other.Item)).ToArray();
        }

        private static bool CanTake(Item item, TraderControllerClass controller, CompoundItem drawer)
        {
            return InteractionsHandlerClass.QuickFindAppropriatePlace(item, controller, new[] { drawer },
                InteractionsHandlerClass.EMoveItemOrder.MoveToAnotherSide, simulate: true).Succeeded;
        }

        /// <summary>From the SimpleStashPanel.Show postfix: the opened drawer is now on screen.</summary>
        public static void Attach(SimpleStashPanel panel, CompoundItem item, ItemContextAbstractClass itemContext)
        {
            CabinetSession pending = _pending;
            if (pending == null || item != pending.OpenedItem)
            {
                return;
            }
            _pending = null;

            _current?.Detach();
            _current = pending;
            try
            {
                pending.Build(panel, itemContext);
            }
            catch (Exception e)
            {
                CabinetLooterPlugin.Log.LogError("Could not add the cabinet's other drawers to the loot panel: " + e);
                pending.Detach();
            }
        }

        /// <summary>From the SimpleStashPanel.Close prefix.</summary>
        public static void PanelClosing(SimpleStashPanel panel)
        {
            CabinetSession current = _current;
            if (current != null && current._panel == panel)
            {
                current.Detach();
                // The Gear and Health tabs share one items panel, so switching tab closes this
                // panel and shows it again for the same drawer. Keep the session for that
                // re-show. It is dropped as soon as anything else opens (Prepare, or Configure
                // with other loot), and a fresh opening of this drawer rebuilds it anyway.
                _pending = current;
            }
        }

        /// <summary>
        /// From the SearchableView.UpdateSearchState postfix. Vanilla re-shows the overlay on every
        /// change of the opened drawer's search state; hide it again while the cabinet is up.
        /// </summary>
        public static void SearchStateUpdated(SearchableView view)
        {
            CabinetSession current = _current;
            if (current != null && current._searchableView == view)
            {
                HideOverlay(view);
                current.ApplyTopBar();
            }
        }

        public static void TickCurrent()
        {
            CabinetSession current = _current;
            if (current == null)
            {
                return;
            }
            try
            {
                current.Tick();
            }
            catch (Exception e)
            {
                CabinetLooterPlugin.Log.LogError("Cabinet search failed; the remaining drawers will not be searched automatically: " + e);
                current.Detach();
            }
        }

        // ------------------------------------------------------------------ building the panel

        private void Build(SimpleStashPanel panel, ItemContextAbstractClass openedContext)
        {
            // A re-show (tab switch) starts the chain again: closing the panel interrupted any
            // search, as vanilla's does. Only the player's own stops are kept.
            foreach (Entry entry in _display)
            {
                entry.Started = false;
                entry.WasSearching = false;
                entry.GridsShown = false;
            }

            _chainStopped = false;
            _queue.Clear();
            _panel = panel;
            _searchableView = panel.GetComponent<SearchableView>();
            if (_searchableView != null && SearchButtonRef(_searchableView) != null)
            {
                _unsubscribeSearchButton = SearchButtonRef(_searchableView).OnSearchStatusChanged.Subscribe(SearchButtonToggled);
            }
            _inventoryController = PanelInventoryControllerRef(panel);
            _searcher = _inventoryController?.SearchController as IPlayerSearchController;
            _filterPanel = PanelFilterRef(panel);

            SearchableItemView view = PanelSimplePanelRef(panel);
            Transform content = GridsContainerRef(view);
            _content = content;
            if (_searcher == null || content == null)
            {
                throw new InvalidOperationException(
                    $"panel not as expected: searcher {_searcher != null}, content {content != null}");
            }

            // The other drawers' contexts are made the way the screen made the opened drawer's.
            // In raid the screen's own context is an EmptyItemContext, whose CreateChild returns
            // a DefaultItemContext with no Source; then the same constructor is used directly.
            ItemContextAbstractClass screenContext = openedContext.ItemContextAbstractClass;

            // One row per cabinet, its drawers side by side, so a whole cabinet (and a cluster of
            // up to four) is visible without scrolling. Columns share the visible width of the
            // scroll area (Content's parent): four 2x2 drawers need 126 px each, and the panel
            // is about 630 px wide. A column is never narrower than the widest drawer's grid
            // (63 px a cell): with a container-size mod making drawers 4x4, the columns overlapped
            // and items under the next drawer could not be clicked (reported on 1.0.2). Drawers
            // that do not fit across then wrap onto another row of the same cabinet.
            float available = content.parent is RectTransform viewport ? viewport.rect.width - 8f : 0f;
            if (available < 300f)
            {
                available = 600f;
            }
            int drawersPerCabinet = Math.Max(1, _display.Max(e => e.DrawerIndex) + 1);
            float gridWidth = GridCellSize * _display.Max(e => e.Item.Grids.Length > 0 ? e.Item.Grids.Max(g => g.GridWidth) : 0);
            float minColumnWidth = Mathf.Max(MinColumnWidth, gridWidth);
            int perRow = Mathf.Clamp(Mathf.FloorToInt((available + ColumnSpacing) / (minColumnWidth + ColumnSpacing)), 1, drawersPerCabinet);
            float columnWidth = Mathf.Max(minColumnWidth, Mathf.Floor((available - ColumnSpacing * (perRow - 1)) / perRow));

            TextMeshProUGUI fontSource = PanelContainerNameRef(panel);
            int index = 0;
            Transform row = null;
            int inRow = 0;
            for (int i = 0; i < _display.Count; i++)
            {
                Entry entry = _display[i];
                if (entry.DrawerIndex == 0 || inRow >= perRow)
                {
                    if (entry.DrawerIndex == 0 && i > 0)
                    {
                        AddDecoration(DrawerHeading.CreateSpacer(content, 10f), ref index);
                    }
                    if (entry.DrawerIndex == 0 && _cabinetCount > 1)
                    {
                        AddDecoration(DrawerHeading.CreateTitle(content, fontSource, available, "CABINET " + (entry.CabinetIndex + 1)), ref index);
                    }
                    GameObject rowObject = DrawerHeading.CreateRow(content, ColumnSpacing);
                    AddDecoration(rowObject, ref index);
                    row = rowObject.transform;
                    inRow = 0;
                }
                inRow++;

                // A column keeps its grid's height from the start. The grid is hidden until its
                // search reveals it, and without this each reveal pushed the rows below it down.
                int gridRows = entry.Item.Grids.Length > 0 ? entry.Item.Grids.Max(g => g.GridHeight) : 0;
                float gridHeight = gridRows > 0 ? GridCellSize * gridRows + GridFrameHeight : 0f;
                Transform column = DrawerHeading.CreateColumn(row, columnWidth, gridHeight).transform;
                entry.Heading = DrawerHeading.Create(column, fontSource, columnWidth, entry.IsOpened, () => HeadingClicked(entry));

                if (entry.IsOpened)
                {
                    // Vanilla's own grid view for the opened drawer, moved into its column. It is
                    // handed back to Content on Detach, before the column is destroyed, so vanilla
                    // still owns and disposes it.
                    _openedGrids = ContainedGridsViewRef(view);
                    if (_openedGrids != null)
                    {
                        _openedGrids.transform.SetParent(column, false);
                    }
                    continue;
                }

                entry.RawContext = screenContext != null
                    ? screenContext.CreateChild(entry.Item)
                    : new GClass3453(entry.Item, openedContext.ViewType);
                entry.Context = (entry.RawContext as GClass3458)
                                ?? GClass3458.CreateFromDefaultContext(entry.RawContext);

                ContainedGridsView grids = ContainedGridsView.CreateGrids(entry.Item, ContainedGridsTemplateRef(view));
                if (grids != null)
                {
                    grids.gameObject.SetActive(false);
                    grids.transform.SetParent(column, false);
                    entry.Grids = grids;
                }
            }

            // The scroll wheel reaches the scroll area only through whatever UI element the mouse is
            // over. Vanilla's single grid fills the panel, so that is always something; here the
            // space beside the 2x2 grids is empty and the wheel did nothing over it. An invisible
            // full-size target behind everything gives the wheel something to land on there; it
            // handles no events itself, so they bubble up to the scroll area.
            GameObject catcher = DrawerHeading.CreateScrollCatcher(content);
            catcher.transform.SetAsFirstSibling();
            _decorations.Add(catcher);

            if (_searchableView != null)
            {
                HideOverlay(_searchableView);
            }

            CabinetLooterPlugin.Debug($"Showing {_display.Count} drawers from {_cabinetCount} cabinet(s), {perRow} to a row, columns {columnWidth:F0} wide (widest grid {gridWidth:F0}).");
            foreach (Entry entry in _display)
            {
                // What the drawer actually holds, straight from the item, whatever the panel shows.
                List<Item> items = entry.Item.GetFirstLevelItems().ToList();
                CabinetLooterPlugin.Debug($"  {entry.LogName}{(entry.IsOpened ? " (opened)" : string.Empty)}: "
                                          + $"{items.Count} item(s) [{string.Join(", ", items.Select(i => i.TemplateId.ToString()))}], "
                                          + $"searched {_searcher.IsSearched(entry.Item)}, unknown items {_searcher.ContainsUnknownItems(entry.Item)}");
            }

            // Lay the new rows out now rather than at the end of the frame, so the AlignHeadings in
            // the Tick below measures the grids where they will be drawn. Against the stale layout
            // the measurement was thrown out, the headings were drawn unshifted until the next
            // one a quarter second later, and then visibly jumped left (reported on 1.0.1).
            if (content is RectTransform contentRect)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);
            }
            _nextAlignAt = 0f;

            _layoutDumpAt = CabinetLooterPlugin.DebugLogging.Value ? Time.unscaledTime + 3f : 0f;
            Tick();
        }

        private void AddDecoration(GameObject decoration, ref int index)
        {
            decoration.transform.SetSiblingIndex(index++);
            _decorations.Add(decoration);
        }

        private static void HideOverlay(SearchableView view)
        {
            if (UnsearchedPanelRef(view) != null && UnsearchedPanelRef(view).gameObject.activeSelf)
            {
                UnsearchedPanelRef(view).gameObject.SetActive(false);
            }
        }

        private void Detach()
        {
            if (_current == this)
            {
                _current = null;
            }

            _unsubscribeSearchButton?.Invoke();
            _unsubscribeSearchButton = null;

            // Vanilla's grid view goes back where vanilla put it before our rows are destroyed,
            // or it would be destroyed with them under vanilla's feet.
            if (_openedGrids != null && _content != null)
            {
                _openedGrids.transform.SetParent(_content, false);
            }
            _openedGrids = null;

            foreach (Entry entry in _display)
            {
                try
                {
                    // Closing the window interrupts a search, as vanilla does when its view
                    // closes. Found items stay found. The opened drawer's search is stopped by
                    // vanilla's own view, so it is left alone here.
                    if (!entry.IsOpened && _searcher != null && IsSearching(entry))
                    {
                        _searcher.StopSearching(entry.Item.Id);
                    }
                    if (entry.Grids != null)
                    {
                        if (entry.GridsShown)
                        {
                            entry.Grids.Close();
                        }
                        UnityEngine.Object.Destroy(entry.Grids.gameObject);
                    }
                    entry.Grids = null;
                    entry.Context?.Dispose();
                    entry.RawContext?.Dispose();
                    entry.Context = null;
                    entry.RawContext = null;
                    if (entry.Heading != null && entry.Heading.Root != null)
                    {
                        UnityEngine.Object.Destroy(entry.Heading.Root);
                    }
                    entry.Heading = null;
                }
                catch (Exception e)
                {
                    CabinetLooterPlugin.Log.LogError("Could not tidy up " + entry.LogName + ": " + e);
                }
            }

            foreach (GameObject decoration in _decorations)
            {
                if (decoration != null)
                {
                    UnityEngine.Object.Destroy(decoration);
                }
            }
            _decorations.Clear();

            // The overlay is not restored here: vanilla recomputes it on the next showing.
            _panel = null;
            _searchableView = null;
        }

        // ------------------------------------------------------------------ searching

        private void Tick()
        {
            if (_panel == null)
            {
                // Destroyed without closing (the raid ended under it).
                Detach();
                return;
            }
            if (!_panel.gameObject.activeInHierarchy)
            {
                // Hidden behind another tab; carry on when it shows again.
                return;
            }

            foreach (Entry entry in _display)
            {
                bool searching = IsSearching(entry);
                if (searching)
                {
                    entry.WasSearching = true;
                }
                else if (entry.WasSearching)
                {
                    entry.WasSearching = false;
                    if (NeedsSearch(entry))
                    {
                        // The search ended with items still hidden: the player pressed stop, or it
                        // failed. Either way, do not start it again by ourselves.
                        entry.Stopped = true;
                        CabinetLooterPlugin.Debug(entry.LogName + " stopped before it finished.");
                    }
                }

                if (!entry.GridsShown && entry.Grids != null && _searcher.IsSearched(entry.Item))
                {
                    entry.Grids.Show(entry.Item, entry.Context, _inventoryController, _filterPanel, ItemUiContext.Instance);
                    entry.GridsShown = true;
                }

                UpdateHeading(entry, searching);
            }

            AlignHeadings();

            if (_layoutDumpAt > 0f && Time.unscaledTime >= _layoutDumpAt)
            {
                _layoutDumpAt = 0f;
                DumpLayout();
            }

            if (CanStartSearch())
            {
                Entry next = NextSearch();
                if (next != null)
                {
                    _queue.Remove(next);
                    StartSearch(next);
                }
            }
        }

        /// <summary>
        /// The drawer to search when the slot is free: a clicked heading first, then, unless the
        /// chain is off or stopped, the next drawer in order.
        /// </summary>
        private Entry NextSearch()
        {
            _queue.RemoveAll(e => IsSearching(e) || !IsUnfinished(e));
            if (_queue.Count > 0)
            {
                return _queue[0];
            }
            if (!CabinetLooterPlugin.AutoSearch.Value || _chainStopped)
            {
                return null;
            }
            return _searchOrder.FirstOrDefault(e => !e.Started && !e.Stopped && !IsSearching(e) && NeedsSearch(e));
        }

        /// <summary>
        /// Lines every heading's left edge up with the left edge of what is drawn below it. The
        /// grid view's own box starts exactly at the column's left edge, same as the heading, but
        /// its frame is drawn a little outside that box, so measured against the box (1.0.1) the
        /// gap was zero and the frame still stuck out a pixel or two left of the heading. So this
        /// measures the leftmost thing actually drawn in the grid view. Every grid view comes from
        /// the one template, so the gap measured on any shown grid applies to every heading,
        /// including drawers whose grid is still hidden. Measured when the panel is built (after a
        /// forced layout pass) and then a few times a second, not every frame, as it walks the grid
        /// view's graphics; the shift itself is applied every tick, so a heading never waits for
        /// the next measurement to get it.
        /// </summary>
        private void AlignHeadings()
        {
            if (Time.unscaledTime >= _nextAlignAt)
            {
                _nextAlignAt = Time.unscaledTime + 0.25f;
                MeasureHeadingShift();
            }

            foreach (Entry entry in _display)
            {
                entry.Heading?.Shift(_headingShift);
            }
        }

        private void MeasureHeadingShift()
        {
            foreach (Entry entry in _display)
            {
                ContainedGridsView grids = entry.IsOpened ? _openedGrids : entry.Grids;
                if (entry.Heading == null || grids == null || !grids.gameObject.activeInHierarchy)
                {
                    continue;
                }
                Graphic leftmost = LeftmostGraphic(grids, out float left);
                if (leftmost == null)
                {
                    continue;
                }
                float gap = entry.Heading.LeftEdgeGap(left);
                if (Mathf.Abs(gap) > 20f)
                {
                    // Not a pixel of drift: something other than the plain grid frame. Leave it.
                    continue;
                }
                if (Mathf.Abs(gap - _headingShift) >= 0.01f)
                {
                    _headingShift = gap;
                    SaveHeadingShift(gap);
                    CabinetLooterPlugin.Debug($"Headings shifted {gap:F2} to line up with {leftmost.name} ({leftmost.GetType().Name}) of {entry.LogName}.");
                }
                break;
            }
        }

        /// <summary>
        /// The leftmost visible graphic inside a grid view, and where its drawn pixels start in
        /// world space. Not just its box: the grid's "Border" image is a sprite with a few units
        /// of transparent margin, and lining up with its box (1.0.2) overshot by that margin.
        /// </summary>
        private static Graphic LeftmostGraphic(ContainedGridsView grids, out float left)
        {
            Graphic best = null;
            left = float.MaxValue;
            grids.GetComponentsInChildren(false, GraphicsBuffer);
            foreach (Graphic graphic in GraphicsBuffer)
            {
                if (!graphic.enabled || graphic.color.a <= 0.01f || graphic.canvasRenderer.cull)
                {
                    continue;
                }
                RectTransform rect = graphic.rectTransform;
                rect.GetWorldCorners(Corners);
                float boxLeft = Corners[0].x;
                if (boxLeft >= left)
                {
                    // Drawn pixels never start left of the box, so this one cannot win.
                    continue;
                }
                float drawnLeft = boxLeft + TransparentMargin(graphic) * rect.lossyScale.x;
                if (drawnLeft < left)
                {
                    left = drawnLeft;
                    best = graphic;
                }
            }
            GraphicsBuffer.Clear();
            return best;
        }

        /// <summary>
        /// How far, in the graphic's own units, its first drawn pixels sit inside its box's left
        /// edge: the sprite's transparent left margin, scaled the way the Image draws it.
        /// </summary>
        private static float TransparentMargin(Graphic graphic)
        {
            if (!(graphic is Image image) || image.sprite == null)
            {
                return 0f;
            }
            Sprite sprite = image.sprite;
            float pixels = SpriteLeftMargin(sprite);
            if (pixels <= 0f)
            {
                return 0f;
            }
            bool bordered = (image.type == Image.Type.Sliced || image.type == Image.Type.Tiled) && sprite.border.x >= pixels;
            float units = bordered
                ? pixels / Mathf.Max(0.0001f, image.pixelsPerUnit)
                : pixels * image.rectTransform.rect.width / Mathf.Max(1f, sprite.rect.width);
            if (CabinetLooterPlugin.DebugLogging.Value && LoggedMargins.Add(sprite))
            {
                CabinetLooterPlugin.Debug($"Sprite {sprite.name} of {graphic.name}: {pixels:F0} px transparent on the left, {units:F2} units as drawn ({image.type}).");
            }
            return units;
        }

        private static readonly Dictionary<Sprite, float> SpriteMargins = new Dictionary<Sprite, float>();
        private static readonly HashSet<Sprite> LoggedMargins = new HashSet<Sprite>();

        /// <summary>
        /// Pixels from a sprite's left edge to its first clearly drawn column, read across the
        /// middle row. Game textures are not CPU-readable, so the sprite is copied through a
        /// temporary render texture once and the result cached.
        /// </summary>
        private static float SpriteLeftMargin(Sprite sprite)
        {
            if (SpriteMargins.TryGetValue(sprite, out float cached))
            {
                return cached;
            }
            float margin = 0f;
            try
            {
                Texture2D texture = sprite.texture;
                Rect area = sprite.textureRect;
                int width = Mathf.RoundToInt(area.width);
                int height = Mathf.RoundToInt(area.height);
                if (texture != null && width > 0 && height > 0)
                {
                    RenderTexture target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                    RenderTexture previous = RenderTexture.active;
                    Graphics.Blit(texture, target,
                        new Vector2(area.width / texture.width, area.height / texture.height),
                        new Vector2(area.x / texture.width, area.y / texture.height));
                    RenderTexture.active = target;
                    var row = new Texture2D(width, 1, TextureFormat.RGBA32, false);
                    row.ReadPixels(new Rect(0, height / 2, width, 1), 0, 0);
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(target);
                    Color32[] pixels = row.GetPixels32();
                    UnityEngine.Object.Destroy(row);

                    byte strongest = 0;
                    foreach (Color32 pixel in pixels)
                    {
                        strongest = Math.Max(strongest, pixel.a);
                    }
                    int first = 0;
                    while (first < pixels.Length && pixels[first].a * 2 < strongest)
                    {
                        first++;
                    }
                    if (first < pixels.Length)
                    {
                        // A tightly packed sprite has its transparent edge trimmed off already.
                        margin = sprite.textureRectOffset.x + first;
                    }
                }
            }
            catch (Exception e)
            {
                CabinetLooterPlugin.Debug($"Could not read sprite {sprite.name}: {e.Message}");
            }
            SpriteMargins[sprite] = margin;
            return margin;
        }

        private static readonly List<Graphic> GraphicsBuffer = new List<Graphic>();
        private static readonly Vector3[] Corners = new Vector3[4];

        /// <summary>
        /// Debug only, once per showing, a few seconds in: what Content's layout does and where
        /// every child ended up. Written so a panel that looks empty can be told apart from
        /// drawers that are empty: items listed at Build with grids here sized 0 or off screen
        /// is a layout fault, not missing loot.
        /// </summary>
        private void DumpLayout()
        {
            if (_content == null)
            {
                return;
            }
            var content = (RectTransform)_content;
            var group = _content.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            var fitter = _content.GetComponent<UnityEngine.UI.ContentSizeFitter>();
            CabinetLooterPlugin.Debug($"Layout: Content size {content.rect.size}, pivot {content.pivot}, anchored {content.anchoredPosition}; "
                                      + (group != null
                                          ? $"group controls width {group.childControlWidth} height {group.childControlHeight}, expands width {group.childForceExpandWidth} height {group.childForceExpandHeight}, spacing {group.spacing}; "
                                          : "no VerticalLayoutGroup; ")
                                      + (fitter != null ? $"fitter {fitter.horizontalFit}/{fitter.verticalFit}" : "no ContentSizeFitter"));
            if (_content.parent is RectTransform viewport)
            {
                CabinetLooterPlugin.Debug($"Layout: viewport {viewport.name} size {viewport.rect.size}");
            }
            DumpChildren(_content, "  ", 3);
        }

        private static void DumpChildren(Transform parent, string indent, int depth)
        {
            for (int i = 0; i < parent.childCount; i++)
            {
                var child = (RectTransform)parent.GetChild(i);
                CabinetLooterPlugin.Debug($"Layout: {indent}[{i}] {child.name} active {child.gameObject.activeSelf} size {child.rect.size} at {child.anchoredPosition}");
                if (depth > 1 && child.name.StartsWith("CabinetLooter"))
                {
                    DumpChildren(child, indent + "  ", depth - 1);
                }
            }
        }

        /// <summary>
        /// Keeps the top bar's "SEARCHING", X and timer up for whichever drawer of the cabinet is
        /// being searched. Vanilla's bar only ever follows the opened drawer, so it vanished as soon
        /// as that one finished while the others were still being searched. Runs after every
        /// vanilla refresh of the bar (it refreshes on every search starting or ending); when the
        /// opened drawer itself is searching, or nothing is, vanilla's own state stands.
        /// </summary>
        private void ApplyTopBar()
        {
            if (_searchableView == null || _searcher == null || _panel == null)
            {
                return;
            }

            SearchContentOperation operation = null;
            Entry active = null;
            foreach (Entry entry in _searchOrder)
            {
                operation = _searcher.SearchOperations.FirstOrDefault(op => op.Item == entry.Item);
                if (operation != null)
                {
                    active = entry;
                    break;
                }
            }
            if (active != null && active.IsOpened)
            {
                return;
            }

            SearchButton button = SearchButtonRef(_searchableView);
            DateTime startTime;
            if (active != null)
            {
                startTime = operation.StartTime;
            }
            else if (ChainHasNext())
            {
                // Between two drawers: one search has ended and the chain starts the next on
                // its next tick. Keep the bar up through that switch, timer at zero.
                startTime = EFTDateTimeClass.UtcNow;
            }
            else
            {
                // X was pressed and drawers are left. Vanilla hides the button once the opened drawer
                // is done, which it usually is as it goes first, and SEARCH could not be pressed
                // to carry on. Vanilla's refresh has already put the timer away.
                if (button != null && _chainStopped && CabinetLooterPlugin.AutoSearch.Value && _searchOrder.Any(NeedsSearch))
                {
                    button.SetEnabled(true);
                    button.gameObject.SetActive(true);
                    button.SetSearchStatus(false);
                }
                return;
            }

            // The same three calls, in the same order, that vanilla makes for a running search.
            if (button != null)
            {
                button.SetEnabled(true);
                button.gameObject.SetActive(true);
                button.SetSearchStatus(true);
            }
            if (SearchTimerRef(_searchableView) != null)
            {
                SearchTimerRef(_searchableView).Show(startTime);
            }
        }

        /// <summary>
        /// The chain will start another drawer on its next tick: the same test Tick applies,
        /// so the bar is never held up for a search that will not come.
        /// </summary>
        private bool ChainHasNext()
        {
            return CanStartSearch() && NextSearch() != null;
        }

        /// <summary>
        /// The top bar's button or its X. Vanilla's own handler only acts on the opened drawer;
        /// this one makes X stop the whole cabinet: the running searches and the rest of the chain.
        /// Pressing SEARCH again lets the chain carry on.
        /// </summary>
        private void SearchButtonToggled(bool search)
        {
            if (_searcher == null || _panel == null)
            {
                return;
            }
            if (!search)
            {
                _chainStopped = true;
                _queue.Clear();
                foreach (Entry entry in _display)
                {
                    if (!entry.IsOpened && IsSearching(entry))
                    {
                        entry.Stopped = true;
                        _searcher.StopSearching(entry.Item.Id);
                    }
                }
                CabinetLooterPlugin.Debug("Search stopped from the top bar; no more automatic searches this showing.");

                // The refresh vanilla ran for the search it stopped still saw the chain running, and
                // none may follow if nothing else was searching: the bar would stay on SEARCHING.
                _searchableView?.method_2();
            }
            else
            {
                _chainStopped = false;
                foreach (Entry entry in _display)
                {
                    entry.Stopped = false;
                    entry.Started = false;
                }
            }
        }

        /// <summary>
        /// A search can start: the searcher has a free slot, and the player is alive. A search
        /// operation yields a frame before it runs, so one started in the frame the player dies
        /// would run against a disposed player.
        /// </summary>
        private bool CanStartSearch()
        {
            if (!_searcher.CanSearch || !_searcher.CanStartNewSearchOperation())
            {
                return false;
            }
            Player player = LocalPlayer;
            return player == null || (player.HealthController != null && player.HealthController.IsAlive);
        }

        private void HeadingClicked(Entry entry)
        {
            if (_searcher == null || _panel == null)
            {
                return;
            }
            if (IsSearching(entry))
            {
                entry.Stopped = true;
                _searcher.StopSearching(entry.Item.Id);
            }
            else if (_queue.Remove(entry))
            {
                entry.Stopped = true;
            }
            else if (IsUnfinished(entry))
            {
                entry.Stopped = false;
                if (CanStartSearch())
                {
                    StartSearch(entry);
                }
                else
                {
                    _queue.Add(entry);
                }
            }
        }

        private void StartSearch(Entry entry)
        {
            entry.Started = true;
            entry.WasSearching = true;
            CabinetLooterPlugin.Debug("Searching " + entry.LogName + " (" + entry.Container.Id + ").");
            _searcher.SearchContents(entry.Item);
            SlideOpen(entry);
        }

        /// <summary>
        /// Slides a drawer open as its search starts, with its sound, so a looted cabinet looks
        /// looted. These are the door calls of MovementState.ExecuteDoorInteraction, without the
        /// rest of it: that also stands a prone player up and plays the hands' interaction, once
        /// for every drawer. Fika only sends doors through that route, so under Fika the other
        /// players do not see these drawers move. Purely cosmetic, so a failure stops nothing.
        /// </summary>
        private void SlideOpen(Entry entry)
        {
            if (!CabinetLooterPlugin.SlideDrawersOpen.Value || entry.IsOpened || entry.Container == null
                || entry.Container.DoorState != EDoorState.Shut)
            {
                return;
            }
            try
            {
                Player player = LocalPlayer;
                if (player != null)
                {
                    entry.Container.SetUser(player);
                    entry.Container.LockForInteraction();
                    entry.Container.Interact(new InteractionResult(EInteractionType.Open));
                }
            }
            catch (Exception e)
            {
                CabinetLooterPlugin.Log.LogError("Could not slide " + entry.LogName + " open: " + e);
            }
        }

        private bool IsSearching(Entry entry)
        {
            return _searcher.SearchOperations.Any(op => op.Item == entry.Item);
        }

        /// <summary>
        /// Never searched, or (with the resume option) searched but interrupted before every
        /// item was found. The same test the game's own search operation uses.
        /// </summary>
        private bool NeedsSearch(Entry entry)
        {
            if (!_searcher.IsSearched(entry.Item))
            {
                return true;
            }
            return CabinetLooterPlugin.ResumePartial.Value && _searcher.ContainsUnknownItems(entry.Item);
        }

        /// <summary>
        /// Items still hidden, whatever the resume option says. The option only governs starting a
        /// search by itself; a click on a drawer's heading always works.
        /// </summary>
        private bool IsUnfinished(Entry entry)
        {
            return !_searcher.IsSearched(entry.Item) || _searcher.ContainsUnknownItems(entry.Item);
        }

        private void UpdateHeading(Entry entry, bool searching)
        {
            if (entry.Heading == null)
            {
                return;
            }

            if (searching)
            {
                entry.Heading.Set(entry.Label, "SEARCHING", DrawerHeading.SearchingColor);
            }
            else if (_queue.Contains(entry))
            {
                entry.Heading.Set(entry.Label, "QUEUED", DrawerHeading.QueuedColor);
            }
            else if (!_searcher.IsSearched(entry.Item))
            {
                entry.Heading.Set(entry.Label, "NOT SEARCHED", DrawerHeading.NotSearchedColor);
            }
            else if (_searcher.ContainsUnknownItems(entry.Item))
            {
                entry.Heading.Set(entry.Label, "PARTLY SEARCHED", DrawerHeading.PartlyColor);
            }
            else if (!entry.Item.GetFirstLevelItems().Any())
            {
                entry.Heading.Set(entry.Label, "EMPTY", DrawerHeading.EmptyColor);
            }
            else
            {
                int count = entry.Item.GetFirstLevelItems().Count();
                entry.Heading.Set(entry.Label, count == 1 ? "1 ITEM" : count + " ITEMS", DrawerHeading.FoundColor);
            }
        }
    }
}
