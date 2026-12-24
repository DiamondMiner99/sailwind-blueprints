using System;
using System.Collections.Generic;
using System.Globalization;
using ShipBlueprints.Compat;
using ShipBlueprints.Data;
using UnityEngine;

namespace ShipBlueprints.Yard
{
    /// <summary>
    /// Turns the boat on the cradle into a blueprint.
    ///
    /// This deliberately repeats SaveableBoatCustomization.GetData instead of calling it. It saves what
    /// the player sees, including sails and parts in the unpaid order, so a design can be saved without
    /// buying it. GetData reads BoatPart.activeOption, the installed part.
    /// </summary>
    internal static class Capture
    {
        public static Blueprint FromCurrentBoat(Shipyard yard, string name, out int skippedSails)
        {
            skippedSails = 0;
            GameObject boat = yard.GetCurrentBoat();
            var refs = boat.GetComponent<BoatRefs>();
            var parts = boat.GetComponent<BoatCustomParts>();

            var blueprint = new Blueprint
            {
                name = name,
                hullKey = HullNames.Key(boat),
                hullName = HullNames.Display(boat),
                savedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                gameVersion = Application.version,
            };

            if (ModDetect.ShipyardExpansionInstalled)
            {
                blueprint.mods.Add(new ModStamp
                {
                    guid = ModDetect.ShipyardExpansionGuid,
                    name = "Shipyard Expansion",
                    version = ModDetect.ShipyardExpansionVersion,
                });
            }

            if (parts != null && parts.availableParts != null)
            {
                int[] ordered = yard.partsInstaller != null ? yard.partsInstaller.GetCurrentOrder()?.orderedOptions : null;
                for (int i = 0; i < parts.availableParts.Count; i++)
                {
                    BoatPart part = parts.availableParts[i];
                    if (part == null || part.partOptions == null) continue;

                    int option = ordered != null && i < ordered.Length ? ordered[i] : part.activeOption;
                    var choice = new PartChoice
                    {
                        partIndex = i,
                        category = part.category,
                        optionIndex = option,
                        optionName = option >= 0 && option < part.partOptions.Count && part.partOptions[option] != null
                            ? part.partOptions[option].optionName
                            : null,
                    };
                    foreach (BoatPartOption partOption in part.partOptions)
                        choice.optionNames.Add(partOption != null ? partOption.optionName : null);

                    blueprint.parts.Add(choice);
                }
            }

            foreach (Mast mast in refs.masts)
            {
                if (mast == null || mast.sails == null) continue;

                foreach (GameObject sailObject in mast.sails)
                {
                    Sail sail = sailObject != null ? sailObject.GetComponent<Sail>() : null;
                    if (sail == null) continue;

                    // A sail on a mast hidden by the parts order is not part of what the player sees,
                    // and the next UpdateOrder destroys it if it is unpaid (Shipyard.cs:128-131).
                    if (!mast.gameObject.activeInHierarchy)
                    {
                        skippedSails++;
                        continue;
                    }

                    blueprint.sails.Add(Describe(sail, mast, Array.IndexOf(refs.masts, mast)));
                }
            }

            // The paint as shown, unpaid paint included, the same as the parts.
            int[] paint = Resolver.CurrentPaint(boat.GetComponent<BoatCustomColors>());
            if (paint != null) blueprint.paint = new List<int>(paint);

            Plugin.Log.LogInfo($"[Capture] '{name}' on {blueprint.hullName}: {blueprint.sails.Count} sail(s), "
                + $"{blueprint.parts.Count} part(s), {skippedSails} sail(s) on hidden masts left out"
                + (blueprint.paint != null ? ", paint " + string.Join(" ", blueprint.paint.ConvertAll(c => c.ToString(CultureInfo.InvariantCulture)).ToArray()) : "")
                + ".");
            return blueprint;
        }

        /// <summary>A sail on the boat, in the form a blueprint stores it.</summary>
        public static SailSpec Describe(Sail sail, Mast mast, int mastIndex)
        {
            GameObject[] prefabs = PrefabsDirectory.instance != null ? PrefabsDirectory.instance.sails : null;
            GameObject prefab = prefabs != null && sail.prefabIndex >= 0 && sail.prefabIndex < prefabs.Length
                ? prefabs[sail.prefabIndex]
                : null;
            Sail prefabSail = prefab != null ? prefab.GetComponent<Sail>() : null;

            var spec = new SailSpec
            {
                prefabIndex = sail.prefabIndex,
                prefabName = prefab != null ? prefab.name : null,
                sailName = prefabSail != null ? prefabSail.sailName : sail.sailName,
                category = (int)sail.category,
                mastIndex = mastIndex,
                mastName = mast.gameObject.name,
                installHeight = sail.GetCurrentInstallHeight(),
                scaleY = sail.GetScaleY(),
                scaleZ = sail.GetScaleZ(),
                color = sail.activeColor,
                area = sail.sailArea,
            };
            SECompat.Capture(sail, spec);
            return spec;
        }
    }
}
