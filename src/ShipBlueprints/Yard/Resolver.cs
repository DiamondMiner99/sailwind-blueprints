using System;
using System.Collections.Generic;
using ShipBlueprints.Compat;
using ShipBlueprints.Data;
using UnityEngine;

namespace ShipBlueprints.Yard
{
    internal sealed class PlannedSail
    {
        public SailSpec Spec;
        public string Label;
        public Mast Mast;
        public int PrefabIndex;

        /// <summary>The entry in this yard's own sail list, or null when the yard does not sell it.</summary>
        public GameObject YardPrefab;

        /// <summary>The color to order it in: the saved one, or the yard's first color when that is not offered.</summary>
        public int Color;
        public bool ColorOffered;

        /// <summary>An installed sail identical to this one, which is kept instead of ordering a new one.</summary>
        public SailSpec Kept;

        /// <summary>The same sail on the boat. Only set for a load, not for a preview.</summary>
        public Sail Existing;

        /// <summary>Kept, but in a color that cannot be changed to the saved one here.</summary>
        public bool KeepsOtherColor => Kept != null && !ColorOffered && Kept.color != Spec.color;
    }

    internal sealed class Plan
    {
        public Blueprint Blueprint;

        /// <summary>The option to order for every part on the live boat, or null when it has none.</summary>
        public int[] PartOptions;

        public readonly List<PlannedSail> Sails = new List<PlannedSail>();

        /// <summary>
        /// The paint for each part of BoatCustomColors, or null for a part the load leaves alone.
        /// Null when the blueprint has no paint or the boat cannot be painted.
        /// </summary>
        public int?[] Paint;

        public readonly Notes Notes = new Notes();
    }

    /// <summary>Player-facing lines, with repeats folded into a count.</summary>
    internal sealed class Notes
    {
        private readonly List<string> _order = new List<string>();
        private readonly Dictionary<string, int> _counts = new Dictionary<string, int>();

        public void Add(string line)
        {
            if (_counts.TryGetValue(line, out int count))
            {
                _counts[line] = count + 1;
                return;
            }
            _counts[line] = 1;
            _order.Add(line);
        }

        public void AddRange(Notes other)
        {
            foreach (string line in other._order)
            {
                for (int i = 0; i < other._counts[line]; i++) Add(line);
            }
        }

        public int Count => _order.Count;

        public IEnumerable<string> Lines()
        {
            foreach (string line in _order)
            {
                int count = _counts[line];
                yield return count > 1 ? $"{line} (x{count})" : line;
            }
        }
    }

    internal sealed class Preview
    {
        public int Keep;
        public int Order;
        public int NotSold;
        public int Remove;
        public int PartsChanged;
        public readonly List<string> Repainted = new List<string>();
        public float Area;
        public Notes Notes;
    }

    /// <summary>
    /// Matches a blueprint against the boat on the cradle and the shipyard it is in. Nothing here
    /// changes the boat; Loader applies the result.
    /// </summary>
    internal static class Resolver
    {
        /// <summary>Paint is what the player has paid for: a color already on the boat needs no yard to sell it.</summary>
        public static Plan Resolve(Blueprint blueprint, Shipyard yard, int[] paint)
        {
            GameObject boat = yard.GetCurrentBoat();
            var plan = new Plan { Blueprint = blueprint };

            ResolveParts(blueprint, boat.GetComponent<BoatCustomParts>(), plan);
            ResolveSails(blueprint, boat.GetComponent<BoatRefs>(), yard, plan);
            ResolvePaint(blueprint, boat.GetComponent<BoatCustomColors>(), paint, yard, plan);

            if (!SECompat.Available)
            {
                foreach (SailSpec spec in blueprint.sails)
                {
                    if (!spec.HasExtrasFrom(SECompat.Mod)) continue;
                    plan.Notes.Add("Saved with Shipyard Expansion. Spar angles, jib flips and sail textures "
                        + "stay at their defaults without it.");
                    break;
                }
            }
            return plan;
        }

        /// <summary>
        /// Pairs each planned sail with an installed sail on the same mast that is identical to it, and
        /// returns every sail on the boat that nothing claimed.
        /// </summary>
        public static List<KeyValuePair<Mast, Sail>> ClaimExisting(Plan plan, BoatRefs refs)
        {
            var leftovers = new List<KeyValuePair<Mast, Sail>>();
            for (int i = 0; i < refs.masts.Length; i++)
            {
                Mast mast = refs.masts[i];
                if (mast == null || mast.sails == null) continue;

                foreach (GameObject sailObject in mast.sails)
                {
                    Sail sail = sailObject != null ? sailObject.GetComponent<Sail>() : null;
                    if (sail == null) continue;

                    PlannedSail claim = sail.IsInstalled() ? Claim(plan, mast, Capture.Describe(sail, mast, i)) : null;
                    if (claim != null) claim.Existing = sail;
                    else leftovers.Add(new KeyValuePair<Mast, Sail>(mast, sail));
                }
            }
            return leftovers;
        }

        /// <summary>The first planned sail on this mast that is the same as one on the boat, now kept for it, or null.</summary>
        private static PlannedSail Claim(Plan plan, Mast mast, SailSpec onBoat)
        {
            foreach (PlannedSail planned in plan.Sails)
            {
                if (planned.Kept != null || planned.Mast != mast || !SameSail(onBoat, planned)) continue;
                planned.Kept = onBoat;
                return planned;
            }
            return null;
        }

        /// <summary>
        /// What loading would do, for the list's detail view. Worked out against the boat without its
        /// unpaid order, which a load cancels first.
        /// </summary>
        public static Preview BuildPreview(Blueprint blueprint, Shipyard yard)
        {
            GameObject boat = yard.GetCurrentBoat();
            OwnedRig owned = OwnedRig.Of(boat);
            Plan plan = Resolve(blueprint, yard, owned.Paint);

            var preview = new Preview { Notes = new Notes() };
            preview.Notes.AddRange(plan.Notes);

            foreach (SailSpec spec in blueprint.sails) preview.Area += spec.area;

            Mast[] masts = boat.GetComponent<BoatRefs>().masts;
            foreach (SailSpec sail in owned.Sails)
            {
                if (Claim(plan, masts[sail.mastIndex], sail) == null) preview.Remove++;
            }

            int colorFallbacks = 0, colorsKept = 0;
            foreach (PlannedSail planned in plan.Sails)
            {
                if (planned.Kept != null)
                {
                    preview.Keep++;
                    if (planned.KeepsOtherColor) colorsKept++;
                }
                else if (planned.YardPrefab == null)
                {
                    preview.NotSold++;
                    preview.Notes.Add($"{planned.Label}: not sold at this shipyard.");
                }
                else
                {
                    preview.Order++;
                    if (!planned.ColorOffered) colorFallbacks++;
                }
            }
            if (colorFallbacks > 0)
                preview.Notes.Add($"{colorFallbacks} sail(s) use a color this shipyard does not offer and would get its default color.");
            if (colorsKept > 0) preview.Notes.Add(KeptColorNote(colorsKept));

            var parts = boat.GetComponent<BoatCustomParts>();
            if (plan.PartOptions != null && parts != null)
            {
                for (int i = 0; i < plan.PartOptions.Length; i++)
                {
                    if (plan.PartOptions[i] != parts.availableParts[i].activeOption) preview.PartsChanged++;
                }
            }

            if (plan.Paint != null)
            {
                for (int i = 0; i < plan.Paint.Length; i++)
                {
                    if (plan.Paint[i].HasValue && plan.Paint[i].Value != owned.Paint[i]) preview.Repainted.Add(PaintName(i));
                }
            }
            return preview;
        }

        public static string KeptColorNote(int count)
        {
            return $"{count} installed sail(s) keep their color because the saved color is not offered here.";
        }

        /// <summary>The boat's paint as shown, unpaid paint included, or null when it has none to read.</summary>
        public static int[] CurrentPaint(BoatCustomColors colors)
        {
            if (colors == null) return null;
            try
            {
                return colors.GetCurrentColors();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[Paint] could not read the boat's paint: " + e.Message);
                return null;
            }
        }

        /// <summary>The shipyard's own word for each paint part, from its order lines (Shipyard.UpdateOrder).</summary>
        public static string PaintName(int part)
        {
            switch (part)
            {
                case 0: return "frame";
                case 1: return "hull";
                case 2: return "cabin";
                case 3: return "roof";
                case 4: return "masts";
                default: return "part " + part;
            }
        }

        /// <summary>The renderers BoatCustomColors.ApplyColor paints for a part index (see LoadColors).</summary>
        public static bool Paintable(BoatCustomColors colors, int part)
        {
            MeshRenderer[] renderers;
            switch (part)
            {
                case 0: renderers = colors.trims; break;
                case 1: renderers = colors.mainHulls; break;
                case 2: renderers = colors.upperHulls; break;
                case 3: renderers = colors.roofs; break;
                case 4: renderers = colors.masts; break;
                default: return false;
            }
            // ApplyPartColor sets the painted material's color even with no renderers, and a hull without
            // the part may have no material for it. The shipyard hides such a part's paint buttons.
            return renderers != null && renderers.Length > 0;
        }

        /// <summary>
        /// Paint the shipyard sells, the same as its paint buttons: bare wood or one of its colors.
        /// Anything else leaves that part as it is.
        /// </summary>
        private static void ResolvePaint(Blueprint blueprint, BoatCustomColors colors, int[] current, Shipyard yard, Plan plan)
        {
            if (blueprint.paint == null || colors == null || current == null) return;

            Color[] palette = PrefabsDirectory.instance != null ? PrefabsDirectory.instance.sailColors : null;
            int count = current.Length;
            plan.Paint = new int?[count];
            int notOffered = 0;

            for (int i = 0; i < count && i < blueprint.paint.Count; i++)
            {
                if (!Paintable(colors, i)) continue;
                int wanted = blueprint.paint[i];
                if (wanted == -1)
                {
                    plan.Paint[i] = -1;
                    continue;
                }

                bool valid = palette != null && wanted >= 0 && wanted < palette.Length;
                bool offered = ModDetect.AllSailColorsInstalled || !Settings.YardColorsOnly.Value
                    || (yard.availableSailColors != null && Array.IndexOf(yard.availableSailColors, wanted) >= 0);
                // Already that color, bought somewhere that offers it: kept, the same as an installed sail.
                if (valid && (offered || current[i] == wanted)) plan.Paint[i] = wanted;
                else notOffered++;
            }

            if (notOffered > 0)
                plan.Notes.Add($"{notOffered} paint color{(notOffered == 1 ? " is" : "s are")} not offered at this shipyard, "
                    + $"so {(notOffered == 1 ? "that part keeps its" : "those parts keep their")} paint.");
        }

        /// <summary>
        /// Same prefab, height and size, and for Shipyard Expansion the same spar angle and flip. Color
        /// and texture are left out because both can be changed on an installed sail for free.
        /// </summary>
        private static bool SameSail(SailSpec onBoat, PlannedSail planned)
        {
            if (onBoat.prefabIndex != planned.PrefabIndex) return false;

            SailSpec spec = planned.Spec;
            if (Mathf.Abs(onBoat.installHeight - spec.installHeight) > 0.05f) return false;
            if (spec.scaleY > 0f && (Mathf.Abs(onBoat.scaleY - spec.scaleY) > 0.01f
                || Mathf.Abs(onBoat.scaleZ - spec.scaleZ) > 0.01f))
                return false;

            return SECompat.ShapeMatches(onBoat, spec);
        }

        private static void ResolveParts(Blueprint blueprint, BoatCustomParts parts, Plan plan)
        {
            if (parts == null || parts.availableParts == null || parts.availableParts.Count == 0)
            {
                if (blueprint.parts.Count > 0) plan.Notes.Add("This boat has no part options, so the blueprint's parts are skipped.");
                return;
            }

            int count = parts.availableParts.Count;
            plan.PartOptions = new int[count];
            for (int i = 0; i < count; i++) plan.PartOptions[i] = parts.availableParts[i].activeOption;

            var used = new bool[count];
            foreach (PartChoice choice in blueprint.parts)
            {
                if (choice == null) continue;
                string label = string.IsNullOrEmpty(choice.optionName) ? "A part option" : $"Part option \"{choice.optionName}\"";

                int live = FindPart(parts, choice, used);
                int option = live >= 0 ? FindOption(parts.availableParts[live], choice) : -1;
                if (option < 0)
                {
                    plan.Notes.Add($"{label} does not exist on this boat.");
                    continue;
                }

                used[live] = true;
                plan.PartOptions[live] = option;
            }
        }

        /// <summary>
        /// The live part a saved choice refers to. The saved index is trusted first when the part still
        /// offers the same options; otherwise the options identify it, because Shipyard Expansion
        /// inserts parts into the list and shifts every index after them.
        /// </summary>
        private static int FindPart(BoatCustomParts parts, PartChoice choice, bool[] used)
        {
            List<BoatPart> live = parts.availableParts;
            bool InRange(int i) => i >= 0 && i < live.Count && !used[i] && live[i] != null && live[i].partOptions != null;

            if (InRange(choice.partIndex) && SameOptions(live[choice.partIndex], choice.optionNames)) return choice.partIndex;

            int found = Unique(live.Count, i => InRange(i) && SameOptions(live[i], choice.optionNames));
            if (found >= 0) return found;

            if (string.IsNullOrEmpty(choice.optionName)) return -1;

            if (InRange(choice.partIndex) && Offers(live[choice.partIndex], choice.optionName)) return choice.partIndex;

            return Unique(live.Count, i => InRange(i) && live[i].category == choice.category && Offers(live[i], choice.optionName));
        }

        private static int FindOption(BoatPart part, PartChoice choice)
        {
            List<BoatPartOption> options = part.partOptions;
            bool InRange(int i) => i >= 0 && i < options.Count && options[i] != null;

            if (string.IsNullOrEmpty(choice.optionName)) return InRange(choice.optionIndex) ? choice.optionIndex : -1;
            if (InRange(choice.optionIndex) && options[choice.optionIndex].optionName == choice.optionName) return choice.optionIndex;

            for (int i = 0; i < options.Count; i++)
            {
                if (InRange(i) && options[i].optionName == choice.optionName) return i;
            }
            return -1;
        }

        private static bool SameOptions(BoatPart part, List<string> names)
        {
            if (names == null || names.Count == 0 || part.partOptions.Count != names.Count) return false;
            for (int i = 0; i < names.Count; i++)
            {
                string liveName = part.partOptions[i] != null ? part.partOptions[i].optionName : null;
                if (liveName != names[i]) return false;
            }
            return true;
        }

        private static bool Offers(BoatPart part, string optionName)
        {
            foreach (BoatPartOption option in part.partOptions)
            {
                if (option != null && option.optionName == optionName) return true;
            }
            return false;
        }

        /// <summary>The only index that passes, or -1 when none or several do.</summary>
        private static int Unique(int count, Func<int, bool> test)
        {
            int found = -1;
            for (int i = 0; i < count; i++)
            {
                if (!test(i)) continue;
                if (found >= 0) return -1;
                found = i;
            }
            return found;
        }

        private static void ResolveSails(Blueprint blueprint, BoatRefs refs, Shipyard yard, Plan plan)
        {
            GameObject[] prefabs = PrefabsDirectory.instance != null ? PrefabsDirectory.instance.sails : null;
            if (prefabs == null)
            {
                if (blueprint.sails.Count > 0) plan.Notes.Add("The game's sail list is not ready, so no sails can be loaded.");
                return;
            }

            // Each prefab's Sail, looked up once rather than once per saved sail.
            var prefabSails = new Sail[prefabs.Length];
            for (int i = 0; i < prefabs.Length; i++) prefabSails[i] = prefabs[i] != null ? prefabs[i].GetComponent<Sail>() : null;

            foreach (SailSpec spec in blueprint.sails)
            {
                if (spec == null) continue;
                string label = string.IsNullOrEmpty(spec.sailName) ? "A sail" : spec.sailName;

                int prefabIndex = FindPrefab(prefabs, prefabSails, spec);
                if (prefabIndex < 0)
                {
                    plan.Notes.Add($"{label}: not in this game. The mod that added it may not be installed.");
                    continue;
                }

                Mast mast = FindMast(refs, spec);
                if (mast == null)
                {
                    plan.Notes.Add($"{label}: its mast does not exist on this boat.");
                    continue;
                }

                var planned = new PlannedSail
                {
                    Spec = spec,
                    Label = label,
                    Mast = mast,
                    PrefabIndex = prefabIndex,
                    YardPrefab = FindYardPrefab(yard, prefabs[prefabIndex], prefabIndex),
                };
                ResolveColor(yard, spec.color, planned);
                plan.Sails.Add(planned);
            }
        }

        /// <summary>
        /// By prefab object name first, with the saved index breaking a tie. Then by the prefab's sail
        /// name and category, for a mod that renamed its prefabs between versions.
        /// </summary>
        private static int FindPrefab(GameObject[] prefabs, Sail[] prefabSails, SailSpec spec)
        {
            bool IndexInRange = spec.prefabIndex >= 0 && spec.prefabIndex < prefabs.Length && prefabs[spec.prefabIndex] != null;

            if (!string.IsNullOrEmpty(spec.prefabName))
            {
                if (IndexInRange && prefabs[spec.prefabIndex].name == spec.prefabName) return spec.prefabIndex;
                int byName = Unique(prefabs.Length, i => prefabs[i] != null && prefabs[i].name == spec.prefabName);
                if (byName >= 0) return byName;
            }

            if (!string.IsNullOrEmpty(spec.sailName))
            {
                bool Same(int i) => prefabSails[i] != null && prefabSails[i].sailName == spec.sailName
                    && (int)prefabSails[i].category == spec.category;

                if (IndexInRange && Same(spec.prefabIndex)) return spec.prefabIndex;
                return Unique(prefabs.Length, Same);
            }

            // A hand-written file with no names at all: the index is all there is.
            return string.IsNullOrEmpty(spec.prefabName) && IndexInRange ? spec.prefabIndex : -1;
        }

        private static Mast FindMast(BoatRefs refs, SailSpec spec)
        {
            Mast[] masts = refs.masts;
            if (masts == null) return null;

            Mast atIndex = spec.mastIndex >= 0 && spec.mastIndex < masts.Length ? masts[spec.mastIndex] : null;
            if (atIndex != null && (string.IsNullOrEmpty(spec.mastName) || atIndex.gameObject.name == spec.mastName)) return atIndex;

            if (!string.IsNullOrEmpty(spec.mastName))
            {
                int byName = Unique(masts.Length, i => masts[i] != null && masts[i].gameObject.name == spec.mastName);
                if (byName >= 0) return masts[byName];
            }

            // The name changed but the slot still holds a mast. Mast indices are fixed per hull
            // (BoatRefs.RegisterMast stores each mast at its orderIndex), so this is usually the same mast.
            return atIndex;
        }

        /// <summary>
        /// The yard's own entry for this sail. Shipyard.sailPrefabs is the list the stock "add sail"
        /// buttons are built from (ShipyardUI.ShowNewSailButtons), and Shipyard Expansion adds its
        /// sails to it too, so membership is what "sold here" means for stock and for SE.
        /// </summary>
        private static GameObject FindYardPrefab(Shipyard yard, GameObject directoryPrefab, int prefabIndex)
        {
            if (yard.sailPrefabs != null)
            {
                foreach (GameObject prefab in yard.sailPrefabs)
                {
                    if (prefab == null) continue;
                    Sail sail = prefab.GetComponent<Sail>();
                    if (sail == null || sail.obsolete) continue;
                    if (prefab == directoryPrefab || sail.prefabIndex == prefabIndex) return prefab;
                }
            }
            return Settings.YardSailsOnly.Value ? null : directoryPrefab;
        }

        private static void ResolveColor(Shipyard yard, int wanted, PlannedSail planned)
        {
            Color[] colors = PrefabsDirectory.instance.sailColors;
            bool valid = colors != null && wanted >= 0 && wanted < colors.Length;
            bool offered = ModDetect.AllSailColorsInstalled || !Settings.YardColorsOnly.Value
                || (yard.availableSailColors != null && Array.IndexOf(yard.availableSailColors, wanted) >= 0);

            planned.ColorOffered = valid && offered;
            if (planned.ColorOffered)
            {
                planned.Color = wanted;
                return;
            }

            // Stock AddNewSail gives every new sail this color (ShipyardSailInstaller.cs:58).
            planned.Color = yard.availableSailColors != null && yard.availableSailColors.Length > 0
                ? yard.availableSailColors[0]
                : 0;
        }
    }
}
