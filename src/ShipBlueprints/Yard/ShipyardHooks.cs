using System;
using HarmonyLib;
using ShipBlueprints.Compat;
using UnityEngine;

namespace ShipBlueprints.Yard
{
    internal static class ShipyardHooks
    {
        [HarmonyPatch(typeof(Shipyard), "AdmitShip")]
        private static class AdmitShipPatch
        {
            private static void Postfix()
            {
                try
                {
                    BlueprintsButton.Ensure();
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("[Hooks] could not add the Blueprints button: " + e.Message);
                }
            }
        }

        // The order starts from the boat as it is now. ResetOrder's own GetData call has just had Shipyard
        // Expansion write its entry for exactly that boat.
        [HarmonyPatch(typeof(Shipyard), "ResetOrder")]
        private static class ResetOrderPatch
        {
            private static void Postfix(Shipyard __instance)
            {
                try
                {
                    SECompat.RememberRig(__instance.GetCurrentBoat());
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("[Hooks] could not note Shipyard Expansion's sail settings: " + e.Message);
                }

                try
                {
                    Loader.OnOrderReset();
                    OwnedRig.Note(__instance.GetCurrentBoat());
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("[Hooks] could not note the sails on the boat: " + e.Message);
                }
            }
        }

        // The Cancel button, leaving the shipyard and the start of a load all go through here.
        [HarmonyPatch(typeof(Shipyard), nameof(Shipyard.CancelOrder))]
        private static class CancelOrderPatch
        {
            private static void Prefix(Shipyard __instance)
            {
                try
                {
                    SECompat.RestoreRig(__instance.GetCurrentBoat());
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("[Hooks] could not put back Shipyard Expansion's sail settings: " + e.Message);
                }
            }
        }

        // Prefix: DischargeShip starts with CancelOrder, which rebuilds every sail a load might be touching.
        [HarmonyPatch(typeof(Shipyard), nameof(Shipyard.DischargeShip))]
        private static class DischargeShipPatch
        {
            private static void Prefix()
            {
                Loader.Abort();
                UI.BlueprintPanel.Close();
            }
        }

        // Every sail a load orders would start its own recheck (ApplySailPosition calls this), and each
        // recheck walks mast.sails across several frames with yields inside the loop
        // (ShipyardSailInstaller.DoRecheck). The next sail added changes the list under the walk, which
        // dies with "Collection was modified" and leaves the sails after it unchecked. Loader holds
        // them while it adds sails and runs a single recheck once they are all on.
        [HarmonyPatch(typeof(ShipyardSailInstaller), nameof(ShipyardSailInstaller.RecheckAllSailsCols))]
        private static class RecheckPatch
        {
            private static bool Prefix()
            {
                return !Loader.HoldRechecks;
            }
        }
    }

    /// <summary>
    /// Keeps clicks, drags, the scroll wheel and typing on the Blueprints panel from also reaching the
    /// shipyard behind it. IMGUI does not consume anything the game reads through Input.
    /// </summary>
    internal static class InputGuard
    {
        private static bool AnyPanelUnderMouse => UI.BlueprintPanel.MouseOverPanel;

        /// <summary>
        /// The mouse is over a panel, a name is being typed, or a load is running. A mouse press outside
        /// the panel ends the typing, so it goes through; the panel only hears of it after this.
        /// </summary>
        private static bool PointerBlocked => AnyPanelUnderMouse || Loader.Busy
            || (UI.BlueprintPanel.Typing && !Input.GetMouseButtonDown(0));

        private static AccessTools.FieldRef<MouseButtonPointer, GoPointerButton> _pointedAt;
        private static bool _pointedAtResolved;

        /// <summary>
        /// Resolved on first use and never thrown from: these prefixes run on every shipyard click, so
        /// a missing field must cost this guard, not the shipyard's buttons.
        /// </summary>
        private static void ClearPointedAt(MouseButtonPointer pointer)
        {
            if (!_pointedAtResolved)
            {
                _pointedAtResolved = true;
                try
                {
                    _pointedAt = AccessTools.FieldRefAccess<MouseButtonPointer, GoPointerButton>("pointedAtButton");
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("[Input] MouseButtonPointer.pointedAtButton not found; clicks on the panel "
                        + "may also press shipyard buttons behind it. " + e.Message);
                }
            }
            if (_pointedAt != null) _pointedAt(pointer) = null;
        }

        // LateUpdate raycasts the shipyard's buttons from the mouse here and then presses the one it found
        // on mouse-down or the pick-up key (MouseButtonPointer.cs:120-145).
        [HarmonyPatch(typeof(MouseButtonPointer), "DoRaycast")]
        private static class RaycastPatch
        {
            private static bool Prefix(MouseButtonPointer __instance)
            {
                if (!PointerBlocked) return true;
                ClearPointedAt(__instance);
                return false;
            }
        }

        // Up to Sailwind 0.41 the raycast ran in FixedUpdate, which can skip a frame, so the button it found
        // last is cleared here too before the click check reads it.
        [HarmonyPatch(typeof(MouseButtonPointer), "LateUpdate")]
        private static class ClickPatch
        {
            private static void Prefix(MouseButtonPointer __instance)
            {
                if (PointerBlocked) ClearPointedAt(__instance);
            }
        }

        // A left press anywhere turns on camera look (ShipyardCameraRotator.cs:18-22).
        [HarmonyPatch(typeof(ShipyardCameraRotator), "Update")]
        private static class CameraRotatePatch
        {
            private static bool Prefix()
            {
                return !(AnyPanelUnderMouse && Input.GetMouseButtonDown(0));
            }
        }

        // The scroll wheel zooms the shipyard camera (BoatCamera.cs:190-192).
        [HarmonyPatch(typeof(BoatCamera), "UpdateZoom")]
        private static class ZoomPatch
        {
            private static bool Prefix()
            {
                return !(GameState.currentShipyard != null && AnyPanelUnderMouse);
            }
        }

        // Keys 1 and 3 resize the selected sail (ShipyardSailInstaller.cs:20-33), which during a load is
        // the sail being ordered.
        [HarmonyPatch(typeof(ShipyardSailInstaller), nameof(ShipyardSailInstaller.Update))]
        private static class SailKeysPatch
        {
            private static bool Prefix()
            {
                return !UI.BlueprintPanel.Typing && !Loader.Busy;
            }
        }

        // Keys 1 to 5 move items in and out of the player's inventory, in a shipyard too.
        [HarmonyPatch(typeof(InventoryHotkeys), "Update")]
        private static class InventoryKeysPatch
        {
            private static bool Prefix()
            {
                return !UI.BlueprintPanel.Typing;
            }
        }

        // The player's body is still standing at the port, and the shipyard leaves its walk, jump and
        // crouch keys on. GetKeyUp is left alone so that a key let go of is seen to be let go of.
        [HarmonyPatch(typeof(GameInput), nameof(GameInput.GetKey), typeof(InputName))]
        private static class KeyPatch
        {
            private static bool Prefix(ref bool __result)
            {
                return KeyUnlessTyping(ref __result);
            }
        }

        [HarmonyPatch(typeof(GameInput), nameof(GameInput.GetKeyDown), typeof(InputName))]
        private static class KeyDownPatch
        {
            private static bool Prefix(ref bool __result)
            {
                return KeyUnlessTyping(ref __result);
            }
        }

        private static bool KeyUnlessTyping(ref bool result)
        {
            if (!UI.BlueprintPanel.Typing) return true;
            result = false;
            return false;
        }
    }
}
