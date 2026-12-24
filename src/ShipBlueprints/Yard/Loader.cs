using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ShipBlueprints.Compat;
using ShipBlueprints.Data;
using UnityEngine;

namespace ShipBlueprints.Yard
{
    internal sealed class LoadReport
    {
        public string Name;
        public int Kept;
        public int Ordered;
        public int Removed;
        public int PartsChanged;
        public readonly List<string> Repainted = new List<string>();
        public int ColorFallbacks;
        public bool Failed;
        public readonly Notes Notes = new Notes();
    }

    /// <summary>
    /// Puts a blueprint on the boat as an unpaid shipyard order, using the same calls the shipyard's
    /// own buttons make, so the game prices it, checks collisions and shows it in the order list.
    ///
    /// SaveableBoatCustomization.LoadData is not used, because every sail it creates goes through
    /// Mast.AttachSailToMast, which marks the sail installed (Mast.cs:199), and it writes part options
    /// straight onto the boat (SaveableBoatCustomization.cs:70-73). The whole rig would be free.
    ///
    /// Steps:
    ///  1. Cancel the current order, so the boat is back to what the player owns and no unpaid edits
    ///     or earlier refunds are mixed in.
    ///  2. Keep installed sails identical to a blueprint sail; remove the rest with the stock remove
    ///     call, which refunds half (ShipyardSailInstaller.DestroySail).
    ///  3. Order the part options. Sails come off first because the game refuses to remove a mast
    ///     that still carries sails (BoatCustomParts.CanUninstall).
    ///  4. Order each missing sail with Shipyard.AddNewSail and set its height, size and color.
    ///  5. Paint the boat, the same call as the shipyard's paint buttons.
    /// The player then reviews the total and presses Confirm or Cancel as usual.
    /// </summary>
    internal static class Loader
    {
        public static bool Busy { get; private set; }

        /// <summary>True while sails are being added; see ShipyardHooks.RecheckPatch.</summary>
        public static bool HoldRechecks { get; private set; }

        public static event Action<LoadReport> Finished;

        /// <summary>
        /// How long to keep the shipyard's buttons blocked while ordered sails finish their collision
        /// checks. Real seconds, so a paused game cannot hold them forever.
        /// </summary>
        private const float CheckTimeout = 20f;

        private static Coroutine _routine;

        // The paint the last load put on, while the order it made is still open.
        private static int?[] _loadedPaint;

        // Private in ShipyardUI. Called rather than copied so a mod that changes which sails a mast
        // takes is respected.
        private static readonly MethodInfo SailMastCompatible = AccessTools.Method(typeof(ShipyardUI), "SailMastCompatible");

        public static bool Begin(Blueprint blueprint)
        {
            // Checked here and not in Run: Busy blocks every shipyard button, so Run must never be able to
            // fail before its finally.
            if (Busy || blueprint == null || Plugin.Instance == null) return false;
            if (GameState.currentShipyard == null || GameState.currentShipyard.GetCurrentBoat() == null) return false;
            Busy = true;
            _routine = Plugin.Instance.StartCoroutine(Run(blueprint));
            return true;
        }

        /// <summary>The order was paid for, called off or started: nothing on the boat is from an unpaid load now.</summary>
        public static void OnOrderReset() => _loadedPaint = null;

        /// <summary>Stops a load in progress. Called when the boat leaves the shipyard.</summary>
        public static void Abort()
        {
            if (!Busy) return;
            if (_routine != null && Plugin.Instance != null) Plugin.Instance.StopCoroutine(_routine);
            _routine = null;
            Busy = false;
            HoldRechecks = false;
            Plugin.Log.LogWarning("[Load] stopped because the boat left the shipyard.");
        }

        private static IEnumerator Run(Blueprint blueprint)
        {
            var report = new LoadReport { Name = blueprint.name };
            Shipyard yard = GameState.currentShipyard;
            GameObject boat = yard.GetCurrentBoat();
            Plugin.Log.LogInfo($"[Load] '{blueprint.name}' onto '{boat.name}' at '{yard.name}'.");

            bool completed = false;
            try
            {
                HoldRechecks = true;
                bool cleaning = yard.IncludeHullCleaning();
                bool repair = yard.IncludeRepair();
                var colors = boat.GetComponent<BoatCustomColors>();
                int[] picked = Resolver.CurrentPaint(colors);
                int?[] loaded = _loadedPaint;

                if (!Step(report, "cancel the current order", () =>
                {
                    // The same as every shipyard button does. No mast is selected after a load, and a sail
                    // picked from a list left open would have none to go on (Shipyard.AddNewSail throws).
                    ShipyardUI.instance.HideNewSailButtons();
                    ShipyardUI.instance.CloseSailCategoryMenu();
                    yard.CancelOrder();
                }))
                    yield break;
                // CancelOrder destroys and rebuilds every sail; Destroy only takes effect at the end of the frame.
                yield return Plugin.Instance.StartCoroutine(Settle());
                if (!StillHere(yard, boat, report)) yield break;

                Plan plan = null;
                List<KeyValuePair<Mast, Sail>> leftovers = null;
                if (!Step(report, "read the blueprint", () =>
                {
                    plan = Resolver.Resolve(blueprint, yard, Resolver.CurrentPaint(colors));
                    leftovers = Resolver.ClaimExisting(plan, boat.GetComponent<BoatRefs>());
                }))
                    yield break;
                report.Notes.AddRange(plan.Notes);

                if (!Step(report, "remove sails", () => RemoveAndKeep(yard, plan, leftovers, report))) yield break;
                RelinkTopsails(boat);
                if (!Step(report, "order parts", () => OrderParts(yard, boat, plan, report))) yield break;
                // Lets newly shown masts finish enabling before sails are hung on them.
                yield return Plugin.Instance.StartCoroutine(Settle());

                foreach (PlannedSail planned in plan.Sails)
                {
                    if (planned.Existing != null) continue;
                    if (!StillHere(yard, boat, report)) yield break;

                    bool ordered = false;
                    if (!Step(report, "order " + planned.Label, () => ordered = OrderSail(yard, boat, planned, report)))
                        continue;

                    // AddNewSail starts a coroutine that repositions the SELECTED sail a frame later
                    // (ShipyardSailInstaller.ColPosFix). Waiting keeps it on this sail.
                    if (ordered) yield return Plugin.Instance.StartCoroutine(Settle());
                }

                if (!StillHere(yard, boat, report)) yield break;
                HoldRechecks = false;
                // A paint failure is reported but the order is still finished.
                Step(report, "paint the boat", () => ApplyPaint(colors, plan.Paint, picked, loaded, report));
                RelinkTopsails(boat);
                if (!Step(report, "finish the order", () => Finish(yard, cleaning, repair, report))) yield break;

                // Stock lets Confirm through for a sail whose check has not started yet, and
                // InstallSail then refuses it (ShipyardSailInstaller.cs:320-323) after the money is
                // taken. The shipyard's buttons stay blocked until every ordered sail is checked.
                float giveUpAt = Time.realtimeSinceStartup + CheckTimeout;
                while (GameState.currentShipyard == yard && AnySailUnchecked(boat) && Time.realtimeSinceStartup < giveUpAt)
                    yield return null;

                if (GameState.currentShipyard == yard)
                {
                    if (AnySailUnchecked(boat))
                        report.Notes.Add("Some sails are still being checked for collisions. Wait for the order list to settle before confirming.");
                    Step(report, "update the order", () => yard.UpdateOrder());
                }
                completed = true;
            }
            finally
            {
                // Every planned stop above has already said why. Anything else is an exception, which
                // Unity logs.
                if (!completed && !report.Failed)
                {
                    report.Failed = true;
                    report.Notes.Add("Loading stopped partway. The log has details.");
                }
                Busy = false;
                HoldRechecks = false;
                _routine = null;
                Plugin.Log.LogInfo($"[Load] '{report.Name}' done: kept {report.Kept}, ordered {report.Ordered}, "
                    + $"removed {report.Removed}, parts changed {report.PartsChanged}, repainted {report.Repainted.Count}, failed {report.Failed}.");
                foreach (string line in report.Notes.Lines()) Plugin.Log.LogInfo("[Load]   " + line);

                try
                {
                    Finished?.Invoke(report);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError("[Load] report handler failed: " + e);
                }
            }
        }

        private static IEnumerator Settle()
        {
            yield return new WaitForEndOfFrame();
            if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
            yield return null;
        }

        private static bool Step(LoadReport report, string what, Action action)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception e)
            {
                report.Failed = true;
                report.Notes.Add($"Could not {what}. The log has details.");
                Plugin.Log.LogError($"[Load] could not {what}: {e}");
                return false;
            }
        }

        private static bool AnySailUnchecked(GameObject boat)
        {
            if (boat == null) return false;
            foreach (Mast mast in boat.GetComponent<BoatRefs>().masts)
            {
                if (mast == null || mast.sails == null || !mast.gameObject.activeInHierarchy) continue;
                foreach (GameObject sailObject in mast.sails)
                {
                    Sail sail = sailObject != null ? sailObject.GetComponent<Sail>() : null;
                    if (sail == null || sail.IsInstalled()) continue;
                    SailConnections connections = sail.GetComponent<SailConnections>();
                    if (connections != null && connections.colChecker != null && !connections.colChecker.readyToInstall) return true;
                }
            }
            return false;
        }

        private static bool StillHere(Shipyard yard, GameObject boat, LoadReport report)
        {
            if (yard != null && boat != null && GameState.currentShipyard == yard && yard.GetCurrentBoat() == boat) return true;
            report.Failed = true;
            report.Notes.Add("Loading stopped because the boat left the shipyard.");
            return false;
        }

        private static void RemoveAndKeep(Shipyard yard, Plan plan, List<KeyValuePair<Mast, Sail>> leftovers, LoadReport report)
        {
            foreach (KeyValuePair<Mast, Sail> pair in leftovers)
            {
                yard.sailInstaller.DestroySail(pair.Key, pair.Value);
                report.Removed++;
            }

            int colorsKept = 0;
            foreach (PlannedSail planned in plan.Sails)
            {
                if (planned.Existing == null) continue;
                report.Kept++;
                if (planned.KeepsOtherColor) colorsKept++;

                // Stock lets any sail be recolored (ShipyardSailInstaller.ChangeSailColor has no
                // installed check). A color this yard does not offer is left as it is.
                if (planned.ColorOffered && planned.Existing.activeColor != planned.Spec.color)
                    planned.Existing.ChangeSailColor(planned.Spec.color);
                SECompat.ApplyTexture(planned.Existing, planned.Spec);
            }
            if (colorsKept > 0) report.Notes.Add(Resolver.KeptColorNote(colorsKept));
        }

        /// <summary>
        /// Shipyard Expansion ties a square sail on a topmast to the one on the mast below
        /// (TopsailPatch), but only looks when the topmast's own sails change. After the sail below is
        /// replaced, a kept topsail would follow one that is gone and throw every frame
        /// (SquareTopsailAngleMirror.LateUpdate).
        /// </summary>
        private static void RelinkTopsails(GameObject boat)
        {
            if (!ModDetect.ShipyardExpansionInstalled) return;
            foreach (Mast mast in boat.GetComponent<BoatRefs>().masts)
            {
                if (mast == null || mast.sails == null || !mast.gameObject.activeInHierarchy) continue;
                if (!mast.sails.Exists(sail => sail != null && sail.GetComponent<Sail>().squareSail)) continue;
                try
                {
                    mast.UpdateControllerAttachments();
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning($"[Load] could not relink the sails on '{mast.name}': {e.Message}");
                }
            }
        }

        private static void OrderParts(Shipyard yard, GameObject boat, Plan plan, LoadReport report)
        {
            if (plan.PartOptions != null)
            {
                int[] ordered = yard.partsInstaller.GetCurrentOrder().orderedOptions;
                for (int i = 0; i < plan.PartOptions.Length && i < ordered.Length; i++)
                {
                    if (ordered[i] == plan.PartOptions[i]) continue;
                    ordered[i] = plan.PartOptions[i];
                    report.PartsChanged++;
                }
            }

            // The same pair ShipyardPartsInstaller.ChangeOrderedOption ends with. UpdateOrder applies the
            // order to the boat (BoatCustomParts.RefreshPartsWithOrder) and prices it.
            yard.sailInstaller.RecheckAllSailsCols();
            yard.UpdateOrder();

            if (yard.partsInstaller.GetOrderError())
                report.Notes.Add("Some part options cannot be installed together. The order list marks them with (ERROR).");
        }

        private static bool OrderSail(Shipyard yard, GameObject boat, PlannedSail planned, LoadReport report)
        {
            Mast mast = planned.Mast;
            if (mast == null || !mast.gameObject.activeInHierarchy)
            {
                report.Notes.Add($"{planned.Label}: its mast is not fitted.");
                return false;
            }

            // Same test the shipyard uses to show a mast's button (ShipyardUI.MastAcceptsSails).
            BoatPartOption option = mast.GetComponent<BoatPartOption>();
            if (option != null && !option.canInstall)
            {
                report.Notes.Add($"{planned.Label}: its mast cannot be fitted with these parts.");
                return false;
            }

            if (planned.YardPrefab == null)
            {
                report.Notes.Add($"{planned.Label}: not sold at this shipyard.");
                return false;
            }

            if (mast.sails.Count >= mast.maxSails)
            {
                report.Notes.Add($"{planned.Label}: its mast is already full.");
                return false;
            }

            int mastIndex = Array.IndexOf(boat.GetComponent<BoatRefs>().masts, mast);
            if (mastIndex < 0) return false;
            yard.SelectMast(mastIndex);

            if (!MastTakes(planned.YardPrefab))
            {
                report.Notes.Add($"{planned.Label}: its mast does not take that kind of sail.");
                return false;
            }

            yard.AddNewSail(planned.YardPrefab);
            Sail sail = yard.sailInstaller.GetCurrentSail();
            if (sail == null || sail.IsInstalled() || sail.prefabIndex != planned.PrefabIndex)
            {
                report.Notes.Add($"{planned.Label}: the shipyard did not accept it.");
                return false;
            }

            SailSpec spec = planned.Spec;

            // LoadScale is how the game restores a saved size (Mast.LoadSail), and Shipyard Expansion
            // postfixes it with its absolute scale, so it works with and without SE.
            if (spec.scaleY > 0f && spec.scaleZ > 0f)
            {
                // It scales the model's offset too, and expects the prefab's. SE has already scaled a sail
                // that was too tall for the mast (its auto-fit), and a second time over would misplace it.
                sail.cloth.transform.parent.localPosition =
                    planned.YardPrefab.GetComponent<Sail>().cloth.transform.parent.localPosition;
                sail.LoadScale(spec.scaleY, spec.scaleZ);
            }

            // Spritsail masts fix the height (ShipyardSailInstaller.MoveHeldSail refuses to move them).
            // No higher than its move buttons go: MoveHeldSail(0) below only pulls a sail up from under the
            // mast's foot, and a blueprint from someone else can ask for any height.
            float height = Mathf.Min(spec.installHeight, mast.mastHeight + 0.1f);
            if (!mast.onlySquareSails) sail.ChangeInstallHeight(height - sail.GetCurrentInstallHeight());

            SECompat.ApplyShape(sail, spec);

            // Clamps the height to the mast and repositions, the same as a nudge of the move buttons.
            yard.sailInstaller.MoveHeldSail(0f);

            yard.ChangeSailColor(planned.Color);
            SECompat.ApplyTexture(sail, spec);
            if (!planned.ColorOffered) report.ColorFallbacks++;

            report.Ordered++;
            return true;
        }

        private static bool MastTakes(GameObject prefab)
        {
            try
            {
                if (SailMastCompatible != null && ShipyardUI.instance != null)
                    return (bool)SailMastCompatible.Invoke(ShipyardUI.instance, new object[] { prefab });
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[Load] could not ask the shipyard whether a mast takes a sail: " + e.Message);
            }
            return true;
        }

        private static void Finish(Shipyard yard, bool cleaning, bool repair, LoadReport report)
        {
            yard.sailInstaller.SelectMast(null);

            // CancelOrder cleared these; put back what the player had ticked.
            if (cleaning != yard.IncludeHullCleaning()) yard.CleanHull();
            if (repair != yard.IncludeRepair()) yard.RepairHull();

            if (report.ColorFallbacks > 0)
                report.Notes.Add($"{report.ColorFallbacks} sail(s) got this shipyard's default color because the saved color is not offered here.");

            yard.sailInstaller.RecheckAllSailsCols();
            yard.UpdateOrder();

            ShipyardUI ui = ShipyardUI.instance;
            // Part options were written into the order directly, so an open parts page still shows the
            // old names. Switching to the sails page closes it; opening it again reads the order.
            ui.ChangeMenuCategory(-1);
            ui.shipyardOrderText.currentTopLine = 0;
            ui.shipyardOrderText.DisplayCurrentText();
            ui.RefreshButtons();
        }

        /// <summary>
        /// CancelOrder put back the paint the boat was bought with. Each part gets the blueprint's paint,
        /// or the paint the player had picked before the load where the blueprint leaves it alone. Paint an
        /// earlier unpaid load put on (loaded) is not the player's pick and goes with that load's order.
        /// The shipyard prices paint against what was bought (Shipyard.UpdateOrder, run in Finish), so it
        /// is in the order.
        /// </summary>
        private static void ApplyPaint(BoatCustomColors colors, int?[] planned, int[] picked, int?[] loaded, LoadReport report)
        {
            int[] now = Resolver.CurrentPaint(colors);
            if (now == null) return;
            _loadedPaint = planned;
            for (int i = 0; i < now.Length; i++)
            {
                if (!Resolver.Paintable(colors, i)) continue;
                int? wanted = planned != null && i < planned.Length ? planned[i] : null;
                int target = wanted ?? CarriedOver(i, now, picked, loaded);
                if (target == now[i]) continue;

                colors.ApplyColor(i, target);
                if (wanted.HasValue) report.Repainted.Add(Resolver.PaintName(i));
            }
        }

        private static int CarriedOver(int part, int[] now, int[] picked, int?[] loaded)
        {
            if (picked == null || part >= picked.Length) return now[part];
            bool fromLoad = loaded != null && part < loaded.Length && loaded[part] == picked[part];
            return fromLoad ? now[part] : picked[part];
        }
    }
}
