using System;
using System.Linq;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using EFT;
using EFT.HealthSystem;
using EFT.InputSystem;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.Quests;
using EFT.Trading;
using EFT.UI;
using EFT.UI.DragAndDrop;
using EFT.UI.Insurance;
using HarmonyLib;

namespace CabinetLooter
{
    /// <summary>
    /// Six hooks, each on the one place in the client where its job happens:
    ///
    /// 1. <see cref="InteractionContextHelper.OnContainerOpen"/>, which every container's
    ///    Search/Open goes through, is where the cabinet is worked out.
    /// 2. <see cref="ItemUiContext.Configure"/> takes the loot side as a CompoundItem[] already;
    ///    every drawer is put in it so Ctrl+click knows they are all loot.
    /// 3. <see cref="SimpleStashPanel.Show"/> is where the opened drawer reaches the screen; the
    ///    other drawers are added beside it.
    /// 4. <see cref="SimpleStashPanel.Close"/> takes them away again.
    /// 5. <see cref="SearchableView.UpdateSearchState"/> re-shows the "unsearched" overlay over
    ///    the whole scroll area; it is hidden again while the cabinet is shown.
    /// 6. <see cref="ItemUiContext.QuickFindAppropriatePlace"/> sends the player's items to the
    ///    first loot-side container; the drawer with room is put first.
    ///
    /// Nothing here skips or replaces the game's code; every patch runs alongside it.
    /// </summary>
    internal static class Patches
    {
        public static void Apply(Harmony harmony)
        {
            // SPT 5 / IL2CPP: overloads are picked by what they take rather than by an exact type
            // list. The interop signatures use Il2CppSystem.Action and Il2CppReferenceArray<T>, and
            // 1.3.5 already added a parameter to Configure and dropped one from Show; matching on
            // the parameter that matters keeps the hooks on target when that drifts again.
            new OnContainerOpenPatch(Require(AccessTools.Method(typeof(InteractionContextHelper), nameof(InteractionContextHelper.OnContainerOpen)))).Enable();

            // Configure has two overloads; this is the one that takes the loot side.
            new ConfigurePatch(Require(Overload(typeof(ItemUiContext), nameof(ItemUiContext.Configure), "rightPanelItems"))).Enable();

            new ShowPatch(Require(Overload(typeof(SimpleStashPanel), nameof(SimpleStashPanel.Show), "itemContext"))).Enable();

            new ClosePatch(Require(AccessTools.DeclaredMethod(typeof(SimpleStashPanel), nameof(SimpleStashPanel.Close), Type.EmptyTypes))).Enable();

            new UpdateSearchStatePatch(Require(AccessTools.DeclaredMethod(typeof(SearchableView), nameof(SearchableView.UpdateSearchState), Type.EmptyTypes))).Enable();

            new QuickFindPatch(Require(Overload(typeof(ItemUiContext), nameof(ItemUiContext.QuickFindAppropriatePlace), "itemContext"))).Enable();
        }

        /// <summary>The declared overload of <paramref name="name"/> that has a parameter called <paramref name="parameter"/>.</summary>
        private static MethodInfo Overload(Type type, string name, string parameter)
        {
            return AccessTools.GetDeclaredMethods(type)
                .FirstOrDefault(m => m.Name == name && m.GetParameters().Any(p => p.Name == parameter));
        }

        private static MethodInfo Require(MethodInfo method)
        {
            if (method == null)
            {
                throw new MissingMethodException("A patch target was not found in this client.");
            }
            return method;
        }

        private static void OnContainerOpenPrefix(GamePlayerOwner owner, LootableContainer lootableContainer)
        {
            try
            {
                if (owner != null && owner.Player != null && owner.Player.IsYourPlayer)
                {
                    CabinetSession.Prepare(lootableContainer);
                }
            }
            catch (Exception e)
            {
                CabinetLooterPlugin.Logger.LogError("Could not work out the cabinet; this drawer opens as vanilla: " + e);
            }
        }

        private static void ConfigurePostfix(ItemUiContext __instance, Il2CppReferenceArray<CompoundItem> rightPanelItems)
        {
            try
            {
                CompoundItem[] all = CabinetSession.RightPanelItemsFor(rightPanelItems?.ToArray());
                if (all != null)
                {
                    __instance._rightPanelItem = new Il2CppReferenceArray<CompoundItem>(all);
                }
            }
            catch (Exception e)
            {
                CabinetLooterPlugin.Logger.LogError("Could not register the cabinet's drawers for quick move: " + e);
            }
        }

        private static void ShowPostfix(SimpleStashPanel __instance, CompoundItem item, ItemContext itemContext)
        {
            CabinetSession.Attach(__instance, item, itemContext);
        }

        private static void UpdateSearchStatePostfix(SearchableView __instance)
        {
            try
            {
                CabinetSession.SearchStateUpdated(__instance);
            }
            catch (Exception e)
            {
                CabinetLooterPlugin.Logger.LogError("Could not hide the unsearched overlay: " + e);
            }
        }

        private static void QuickFindPrefix(ItemUiContext __instance, ItemContext itemContext, ItemController controller)
        {
            try
            {
                CompoundItem[] ordered = CabinetSession.RightPanelItemsForMoving(itemContext.Item, controller);
                if (ordered != null)
                {
                    __instance._rightPanelItem = new Il2CppReferenceArray<CompoundItem>(ordered);
                }
            }
            catch (Exception e)
            {
                CabinetLooterPlugin.Logger.LogError("Could not choose a drawer for the quick move: " + e);
            }
        }

        private static void ClosePrefix(SimpleStashPanel __instance)
        {
            try
            {
                CabinetSession.PanelClosing(__instance);
            }
            catch (Exception e)
            {
                CabinetLooterPlugin.Logger.LogError("Could not close the cabinet's drawers cleanly: " + e);
            }
        }

        /// <summary>SPT 5: ModulePatch, one instance per target; forwards to the method that always did this.</summary>
        private sealed class OnContainerOpenPatch : CabinetLooterTargetPatch
        {
            internal OnContainerOpenPatch(System.Reflection.MethodBase target) : base(target)
            {
            }

            [SPTushonka.Reflection.Patching.PatchPrefix]
            private static void Prefix(GamePlayerOwner owner, LootableContainer lootableContainer) => OnContainerOpenPrefix(owner, lootableContainer);
        }

        /// <summary>SPT 5: ModulePatch, one instance per target; forwards to the method that always did this.</summary>
        private sealed class ConfigurePatch : CabinetLooterTargetPatch
        {
            internal ConfigurePatch(System.Reflection.MethodBase target) : base(target)
            {
            }

            [SPTushonka.Reflection.Patching.PatchPostfix]
            private static void Postfix(ItemUiContext __instance, Il2CppReferenceArray<CompoundItem> rightPanelItems) => ConfigurePostfix(__instance, rightPanelItems);
        }

        /// <summary>SPT 5: ModulePatch, one instance per target; forwards to the method that always did this.</summary>
        private sealed class ShowPatch : CabinetLooterTargetPatch
        {
            internal ShowPatch(System.Reflection.MethodBase target) : base(target)
            {
            }

            [SPTushonka.Reflection.Patching.PatchPostfix]
            private static void Postfix(SimpleStashPanel __instance, CompoundItem item, ItemContext itemContext) => ShowPostfix(__instance, item, itemContext);
        }

        /// <summary>SPT 5: ModulePatch, one instance per target; forwards to the method that always did this.</summary>
        private sealed class ClosePatch : CabinetLooterTargetPatch
        {
            internal ClosePatch(System.Reflection.MethodBase target) : base(target)
            {
            }

            [SPTushonka.Reflection.Patching.PatchPrefix]
            private static void Prefix(SimpleStashPanel __instance) => ClosePrefix(__instance);
        }

        /// <summary>SPT 5: ModulePatch, one instance per target; forwards to the method that always did this.</summary>
        private sealed class UpdateSearchStatePatch : CabinetLooterTargetPatch
        {
            internal UpdateSearchStatePatch(System.Reflection.MethodBase target) : base(target)
            {
            }

            [SPTushonka.Reflection.Patching.PatchPostfix]
            private static void Postfix(SearchableView __instance) => UpdateSearchStatePostfix(__instance);
        }

        /// <summary>SPT 5: ModulePatch, one instance per target; forwards to the method that always did this.</summary>
        private sealed class QuickFindPatch : CabinetLooterTargetPatch
        {
            internal QuickFindPatch(System.Reflection.MethodBase target) : base(target)
            {
            }

            [SPTushonka.Reflection.Patching.PatchPrefix]
            private static void Prefix(ItemUiContext __instance, ItemContext itemContext, ItemController controller) => QuickFindPrefix(__instance, itemContext, controller);
        }
    }
}
