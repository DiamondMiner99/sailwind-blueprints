using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace ShipBlueprints.Data
{
    /// <summary>
    /// The game has no display names for boats. Stock boat roots carry their save index in their
    /// object name ("BOAT medi medium (50)"), and Shipyard Expansion and NANDTweaks key on the same
    /// numbers. Same table as Sailwind Rich Presence.
    /// </summary>
    internal static class HullNames
    {
        private static readonly Dictionary<int, string> Stock = new Dictionary<int, string>
        {
            { 10, "Dhow" },
            { 20, "Sanbuq" },
            // Sailwind 0.39, on sale in Oasis. Its object name is "BOAT dhow large (30)", but "dhow" there is
            // the internal family label for the Al'Ankh line - the hull is a bigger sanbuq, not a big dhow.
            { 30, "Large Sanbuq" },
            { 40, "Cog" },
            { 50, "Brig" },
            { 70, "Jong" },
            { 80, "Junk" },
            { 90, "Kakam" },
        };

        private static readonly Dictionary<string, string> Modded =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "LEOPARD", "HMS Leopard" },
            };

        private static readonly Regex Bracketed = new Regex(@"\(([^)]*)\)", RegexOptions.CultureInvariant);

        /// <summary>The boat root's name without "(Clone)". Blueprints only load onto a matching key.</summary>
        public static string Key(GameObject boat)
        {
            return boat.name.Replace("(Clone)", "").Trim();
        }

        public static string Display(GameObject boat)
        {
            var saveable = boat.GetComponent<SaveableObject>();
            if (saveable != null && Stock.TryGetValue(saveable.sceneIndex, out string name)) return name;

            foreach (Match match in Bracketed.Matches(boat.name))
            {
                if (int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                    && Stock.TryGetValue(index, out name))
                    return name;
            }

            string bare = Bracketed.Replace(boat.name, "").Trim();
            if (bare.StartsWith("BOAT ", StringComparison.OrdinalIgnoreCase)) bare = bare.Substring(5).Trim();
            if (Modded.TryGetValue(bare, out name)) return name;
            if (bare.Length < 2) return Key(boat);
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(bare.ToLowerInvariant());
        }
    }
}
