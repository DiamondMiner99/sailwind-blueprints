using System.Collections.Generic;
using ShipBlueprints.Data;
using UnityEngine;

namespace ShipBlueprints.Yard
{
    /// <summary>
    /// The sails and paint the player has paid for, noted each time the shipyard starts a fresh order
    /// (Shipyard.ResetOrder). A load cancels the open order before anything else, so this is what it
    /// starts from. The boat itself shows the unpaid order: sails it adds are on the masts and sails it
    /// removes are already gone. Parts are not here because BoatPart.activeOption stays the paid one.
    /// </summary>
    internal sealed class OwnedRig
    {
        public readonly List<SailSpec> Sails = new List<SailSpec>();

        /// <summary>In BoatCustomColors order, or null when the boat has none to read.</summary>
        public int[] Paint;

        private static GameObject _boat;
        private static OwnedRig _noted;

        /// <summary>Call when an order has just been started, while the boat is only what is paid for.</summary>
        public static void Note(GameObject boat)
        {
            _boat = null;
            _noted = null;
            if (boat == null) return;
            // Every sail, installed or not: canceling rebuilds the boat from this same moment
            // (Shipyard.originalData) and marks all of them installed.
            _noted = Read(boat, installedOnly: false);
            _boat = boat;
        }

        public static OwnedRig Of(GameObject boat)
        {
            return _noted != null && _boat == boat ? _noted : Read(boat, installedOnly: true);
        }

        private static OwnedRig Read(GameObject boat, bool installedOnly)
        {
            var rig = new OwnedRig { Paint = Resolver.CurrentPaint(boat.GetComponent<BoatCustomColors>()) };
            Mast[] masts = boat.GetComponent<BoatRefs>().masts;
            for (int i = 0; i < masts.Length; i++)
            {
                Mast mast = masts[i];
                // The same masts SaveableBoatCustomization.GetData reads.
                if (mast == null || mast.sails == null || !mast.gameObject.activeSelf) continue;
                foreach (GameObject sailObject in mast.sails)
                {
                    Sail sail = sailObject != null ? sailObject.GetComponent<Sail>() : null;
                    if (sail == null || (installedOnly && !sail.IsInstalled())) continue;
                    rig.Sails.Add(Capture.Describe(sail, mast, i));
                }
            }
            return rig;
        }
    }
}
