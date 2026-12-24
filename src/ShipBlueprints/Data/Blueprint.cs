using System;
using System.Collections.Generic;

namespace ShipBlueprints.Data
{
    /// <summary>
    /// One saved design, written as JSON by Json, so every type here is a plain class with public fields.
    ///
    /// Sails and parts are stored by name as well as by index. Mods append sails to
    /// PrefabsDirectory.sails and parts to BoatCustomParts.availableParts, so an index saved with one
    /// mod set can point at something else under another. Names are what the loader matches on;
    /// indices only break ties.
    /// </summary>
    [Serializable]
    public class Blueprint
    {
        /// <summary>Raised only for a change that an older version of the mod would load wrongly.</summary>
        public const int CurrentFormat = 1;

        public int formatVersion = CurrentFormat;
        public string name;

        /// <summary>The boat root's object name without "(Clone)", as in "BOAT medi medium (50)".</summary>
        public string hullKey;

        /// <summary>What players call the hull, as in "Brig". Also the folder the file is saved in.</summary>
        public string hullName;

        public string savedAt;
        public string gameVersion;
        public List<ModStamp> mods = new List<ModStamp>();
        public List<PartChoice> parts = new List<PartChoice>();
        public List<SailSpec> sails = new List<SailSpec>();

        /// <summary>
        /// Hull paint in BoatCustomColors order (frame, hull, cabin, roof, masts): a sail color index,
        /// or -1 for bare wood. Null in a file without it, which leaves the boat's paint as it is.
        /// </summary>
        public List<int> paint;
    }

    [Serializable]
    public class ModStamp
    {
        public string guid;
        public string name;
        public string version;
    }

    [Serializable]
    public class PartChoice
    {
        public int partIndex;
        public int category;
        public int optionIndex;
        public string optionName;

        /// <summary>Every option this part offered when saved. Identifies the part if the list shifted.</summary>
        public List<string> optionNames = new List<string>();
    }

    [Serializable]
    public class SailSpec
    {
        public int prefabIndex;

        /// <summary>The prefab's object name in PrefabsDirectory.sails.</summary>
        public string prefabName;

        /// <summary>
        /// The prefab's sailName. Read from the prefab, not the installed sail, because Shipyard
        /// Expansion renames installed sails with their size ("Gaff (120%)").
        /// </summary>
        public string sailName;

        public int category;
        public int mastIndex;
        public string mastName;
        public float installHeight;
        public float scaleY;
        public float scaleZ;
        public int color;

        /// <summary>Sail.sailArea when saved, for the list summary only.</summary>
        public float area;

        /// <summary>Settings owned by other mods, such as Shipyard Expansion's spar angle.</summary>
        public List<Extra> extras = new List<Extra>();

        public string GetExtra(string mod, string key)
        {
            if (extras == null) return null;
            foreach (Extra extra in extras)
            {
                if (extra != null && extra.mod == mod && extra.key == key) return extra.value;
            }
            return null;
        }

        public bool HasExtrasFrom(string mod)
        {
            if (extras == null) return false;
            foreach (Extra extra in extras)
            {
                if (extra != null && extra.mod == mod) return true;
            }
            return false;
        }

        public void SetExtra(string mod, string key, string value)
        {
            if (extras == null) extras = new List<Extra>();
            foreach (Extra extra in extras)
            {
                if (extra != null && extra.mod == mod && extra.key == key)
                {
                    extra.value = value;
                    return;
                }
            }
            extras.Add(new Extra { mod = mod, key = key, value = value });
        }
    }

    [Serializable]
    public class Extra
    {
        public string mod;
        public string key;
        public string value;
    }
}
