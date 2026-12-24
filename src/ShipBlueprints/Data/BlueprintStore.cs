using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using UnityEngine;

namespace ShipBlueprints.Data
{
    /// <summary>
    /// Blueprint files. One JSON per blueprint, with an optional PNG of the same name beside it, in
    /// BepInEx/config/ShipBlueprints/&lt;hull&gt;/. The config folder is used because installing a
    /// mod update replaces the plugin folder, and blueprints are shared by every save.
    ///
    /// The folder is only for people browsing the files. The list reads every JSON under the root and
    /// filters on the hull recorded inside, so a shared file dropped in the wrong folder still shows up.
    /// </summary>
    internal static class BlueprintStore
    {
        public static string Root => Path.Combine(Paths.ConfigPath, "ShipBlueprints");

        public sealed class Entry
        {
            public string JsonPath;
            public Blueprint Blueprint;

            /// <summary>The file has no sail or part lists, so there is nothing to load. See Read.</summary>
            public bool Incomplete;

            /// <summary>Saved by a later version in a form this one would load wrongly.</summary>
            public bool TooNew => Blueprint.formatVersion > Blueprint.CurrentFormat;

            public bool Loadable => !Incomplete && !TooNew;

            private Texture2D _thumb;
            private bool _thumbLoaded;

            public string PngPath => Path.ChangeExtension(JsonPath, ".png");

            public Texture2D Thumbnail
            {
                get
                {
                    if (_thumbLoaded) return _thumb;
                    _thumbLoaded = true;
                    _thumb = LoadPng(PngPath);
                    return _thumb;
                }
            }

            public void ReleaseThumbnail()
            {
                if (_thumb != null) UnityEngine.Object.Destroy(_thumb);
                _thumb = null;
                _thumbLoaded = false;
            }
        }

        public static List<Entry> ListFor(string hullKey, string hullName)
        {
            var entries = new List<Entry>();
            if (!Directory.Exists(Root)) return entries;

            string[] files;
            try
            {
                files = Directory.GetFiles(Root, "*.json", SearchOption.AllDirectories);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[Store] could not list {Root}: {e.Message}");
                return entries;
            }

            foreach (string file in files)
            {
                Blueprint blueprint = Read(file, out bool incomplete);
                if (blueprint == null || !SameHull(blueprint, hullKey, hullName)) continue;
                entries.Add(new Entry { JsonPath = file, Blueprint = blueprint, Incomplete = incomplete });
            }

            entries.Sort((a, b) => string.Compare(a.Blueprint.name, b.Blueprint.name, StringComparison.OrdinalIgnoreCase));
            return entries;
        }

        /// <summary>
        /// The object name decides, because it survives a mod renaming what players call the hull.
        /// The display name is the fallback for a game update that renames the object.
        /// </summary>
        private static bool SameHull(Blueprint blueprint, string hullKey, string hullName)
        {
            if (!string.IsNullOrEmpty(blueprint.hullKey) && blueprint.hullKey == hullKey) return true;
            return !string.IsNullOrEmpty(blueprint.hullName) && !string.IsNullOrEmpty(hullName)
                && string.Equals(blueprint.hullName, hullName, StringComparison.OrdinalIgnoreCase);
        }

        public static string PathFor(string hullName, string name)
        {
            return Path.Combine(Path.Combine(Root, SafeFileName(hullName)), SafeFileName(name) + ".json");
        }

        public static bool Save(Blueprint blueprint, byte[] png, out string path)
        {
            path = PathFor(blueprint.hullName, blueprint.name);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                // Written to a temporary file first so a crash mid-write cannot leave a truncated blueprint.
                string temp = path + ".tmp";
                File.WriteAllText(temp, Json.Write(blueprint));

                // Read back before an older blueprint of this name is replaced, so a file that lost
                // something in the writing is a failed save and not a surprise at the next load.
                string lost = Lost(blueprint, Read(temp, out bool incomplete), incomplete);
                if (lost != null)
                {
                    File.Delete(temp);
                    Plugin.Log.LogError($"[Store] could not save '{blueprint.name}': the written file {lost}.");
                    return false;
                }

                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);

                string pngPath = Path.ChangeExtension(path, ".png");
                if (png != null) File.WriteAllBytes(pngPath, png);
                else if (File.Exists(pngPath)) File.Delete(pngPath);

                Plugin.Log.LogInfo($"[Store] saved '{blueprint.name}' for {blueprint.hullName} to {path} "
                    + $"({blueprint.sails.Count} sail(s), {blueprint.parts.Count} part(s)).");
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Store] could not save '{blueprint.name}' to {path}: {e}");
                return false;
            }
        }

        public static bool Delete(Entry entry)
        {
            try
            {
                entry.ReleaseThumbnail();
                if (File.Exists(entry.JsonPath)) File.Delete(entry.JsonPath);
                if (File.Exists(entry.PngPath)) File.Delete(entry.PngPath);
                Plugin.Log.LogInfo($"[Store] deleted {entry.JsonPath}");
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Store] could not delete {entry.JsonPath}: {e.Message}");
                return false;
            }
        }

        private static string Lost(Blueprint wanted, Blueprint written, bool incomplete)
        {
            if (written == null || incomplete) return "could not be read back";
            if (written.sails.Count != wanted.sails.Count) return $"has {written.sails.Count} of {wanted.sails.Count} sails";
            if (written.parts.Count != wanted.parts.Count) return $"has {written.parts.Count} of {wanted.parts.Count} parts";
            return null;
        }

        /// <summary>
        /// The blueprint in a file, or null. Incomplete is set when the file has no sail or part list at
        /// all. Such a file must not be taken for a design with no sails: loading one strips the boat.
        /// A bare hull saves empty lists.
        /// </summary>
        private static Blueprint Read(string file, out bool incomplete)
        {
            incomplete = false;
            try
            {
                if (new FileInfo(file).Length > MaxFile) throw new InvalidDataException("the file is too large for a blueprint");
                Blueprint blueprint = FromJson(File.ReadAllText(file), out incomplete);
                if (blueprint == null)
                {
                    Plugin.Log.LogWarning($"[Store] {file} is not a blueprint; skipped.");
                    return null;
                }
                if (incomplete) Plugin.Log.LogWarning($"[Store] {file} has no sails or parts in it; it is listed but cannot be loaded.");
                if (string.IsNullOrEmpty(blueprint.name)) blueprint.name = Path.GetFileNameWithoutExtension(file);
                return blueprint;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[Store] could not read {file}: {e.Message}");
                return null;
            }
        }

        // A real blueprint is about 20 KB and a thousand or so values, and its longest list is a few dozen
        // sails or parts. Codes come from strangers, and a short one can unpack to hundreds of thousands of
        // empty sails, which would be written out in full and read again each time the panel opens.
        private const long MaxFile = 2 * 1024 * 1024;
        private const int MaxValues = 50000;
        private const int MaxLength = 500;

        /// <summary>Whether there are more values than left, or a list or text longer than MaxLength.</summary>
        private static bool Oversized(object parsed, ref int left)
        {
            if (--left < 0) return true;
            if (parsed is string text) return text.Length > MaxLength;
            if (parsed is List<object> list)
            {
                if (list.Count > MaxLength) return true;
                foreach (object item in list)
                {
                    if (Oversized(item, ref left)) return true;
                }
            }
            else if (parsed is Dictionary<string, object> map)
            {
                foreach (object value in map.Values)
                {
                    if (Oversized(value, ref left)) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The blueprint in a JSON text, or null when it is some other JSON. Throws FormatException, or
        /// InvalidDataException when it is too big to be one.
        /// </summary>
        private static Blueprint FromJson(string text, out bool incomplete)
        {
            incomplete = false;
            object parsed = Json.Parse(text);
            int left = MaxValues;
            if (Oversized(parsed, ref left)) throw new InvalidDataException("too large for a blueprint");
            Blueprint blueprint = Json.To<Blueprint>(parsed);
            if (blueprint == null || (string.IsNullOrEmpty(blueprint.hullKey) && string.IsNullOrEmpty(blueprint.hullName))) return null;

            // Only a hand-edited file has these; nothing after this has to expect them.
            blueprint.mods.RemoveAll(mod => mod == null);
            blueprint.parts.RemoveAll(part => part == null);
            blueprint.sails.RemoveAll(sail => sail == null);

            var keys = (Dictionary<string, object>)parsed;
            incomplete = !(keys.TryGetValue("sails", out object sails) && sails != null
                && keys.TryGetValue("parts", out object parts) && parts != null);
            return blueprint;
        }

        /// <summary>
        /// Saves the blueprint in a code (see ShareCode) under its own name, or with a number after it
        /// when that name is taken. One that is already saved is not saved twice; its path is returned
        /// with added false. Throws FormatException with a line for the player.
        /// </summary>
        public static Blueprint Import(string text, string hullKey, string hullName, out string path, out bool added)
        {
            Blueprint blueprint;
            bool incomplete;
            string json = ShareCode.Decode(text);
            try
            {
                blueprint = FromJson(json, out incomplete);
            }
            catch (FormatException e)
            {
                throw new FormatException("The code is damaged. Ask for it again.", e);
            }
            catch (InvalidDataException e)
            {
                throw new FormatException("That is too large to be a blueprint.", e);
            }
            if (blueprint == null) throw new FormatException("The clipboard does not hold a blueprint code.");
            if (incomplete) throw new FormatException("That blueprint has no sails or parts in it.");
            if (blueprint.formatVersion > Blueprint.CurrentFormat)
                throw new FormatException("That blueprint needs a newer version of Ship Blueprints.");

            blueprint.name = OneLine(blueprint.name, NameLength);
            if (blueprint.name.Length == 0) blueprint.name = "Imported";
            blueprint.hullName = OneLine(blueprint.hullName, NameLength);
            // The same hull goes in the same folder here, whatever the sender's game calls it.
            if (blueprint.hullKey == hullKey) blueprint.hullName = hullName;
            else if (blueprint.hullName.Length == 0) blueprint.hullName = OneLine(blueprint.hullKey, NameLength);

            string wanted = Contents(blueprint);
            foreach (Entry entry in ListFor(blueprint.hullKey, blueprint.hullName))
            {
                if (!entry.Loadable || Contents(entry.Blueprint) != wanted) continue;
                path = entry.JsonPath;
                added = false;
                return entry.Blueprint;
            }

            string name = blueprint.name;
            for (int i = 2; Taken(PathFor(blueprint.hullName, blueprint.name)); i++)
            {
                string number = " (" + i + ")";
                blueprint.name = name.Substring(0, Math.Min(name.Length, NameLength - number.Length)).TrimEnd() + number;
            }

            if (!Save(blueprint, null, out path)) throw new FormatException("Could not save it. The log has details.");
            added = true;
            return blueprint;
        }

        /// <summary>The longest name the panel's field takes.</summary>
        public const int NameLength = 48;

        /// <summary>What a blueprint puts on a boat, for telling whether two are the same.</summary>
        private static string Contents(Blueprint blueprint)
        {
            return blueprint.hullKey + Json.Write(blueprint.parts, compact: true) + Json.Write(blueprint.sails, compact: true)
                + Json.Write(blueprint.paint, compact: true);
        }

        private static bool Taken(string jsonPath) => File.Exists(jsonPath) || File.Exists(Path.ChangeExtension(jsonPath, ".png"));

        private static string OneLine(string text, int length)
        {
            var chars = (text ?? "").ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (char.IsControl(chars[i])) chars[i] = ' ';
            }
            string line = new string(chars).Trim();
            return line.Length > length ? line.Substring(0, length).TrimEnd() : line;
        }

        private static Texture2D LoadPng(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                var texture = new Texture2D(2, 2, TextureFormat.RGB24, false);
                if (texture.LoadImage(File.ReadAllBytes(path))) return texture;
                UnityEngine.Object.Destroy(texture);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[Store] could not read thumbnail {path}: {e.Message}");
            }
            return null;
        }

        public static string SafeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Unnamed";
            char[] invalid = Path.GetInvalidFileNameChars();
            var chars = name.Trim().ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(invalid, chars[i]) >= 0) chars[i] = '_';
            }
            string safe = new string(chars).TrimEnd('.', ' ');
            if (safe.Length > 80) safe = safe.Substring(0, 80);
            if (safe.Length == 0) return "Unnamed";
            // Windows opens a device for these names, with or without an extension.
            string stem = safe.Split('.')[0].TrimEnd(' ');
            return Array.IndexOf(ReservedNames, stem.ToUpperInvariant()) >= 0 ? "_" + safe : safe;
        }

        private static readonly string[] ReservedNames =
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };
    }
}
