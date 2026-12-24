using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using ShipBlueprints.Data;
using UnityEngine;

namespace ShipBlueprints.Compat
{
    /// <summary>
    /// Reads and writes the per-sail settings Shipyard Expansion adds: spar angle, jib flip and sail
    /// texture. None of them are in the game's own customization data; SE keeps them in
    /// GameState.modData under "SEboatSails.{sceneIndex}", writes that entry from a postfix on
    /// SaveableBoatCustomization.GetData whenever a shipyard is open (CustomizationCleaner2), and reads
    /// it back from a postfix on LoadData. See RememberRig for what that does to Cancel.
    ///
    /// Resolved by type name, so this compiles and runs without SE. Verified against SE 0.12.2:
    /// ShipyardExpansion.SailScaler (Angle, Flipped, flippable, SetAngle, FlipJib(bool)) and
    /// ShipyardExpansion.Scripts.SailTextureChanger (textureIndex, SetTexture(string)). Despite its
    /// name textureIndex is the texture's name; it was a number up to 0.11.
    /// </summary>
    internal static class SECompat
    {
        public const string Mod = "ShipyardExpansion";

        private static bool _resolved;
        private static Type _scaler;
        private static PropertyInfo _angle;
        private static PropertyInfo _flipped;
        private static FieldInfo _flippable;
        private static MethodInfo _setAngle;
        private static MethodInfo _flipJib;

        private static Type _textureChanger;
        private static FieldInfo _textureIndex;
        private static MethodInfo _setTexture;

        public static bool Available
        {
            get
            {
                Resolve();
                return _scaler != null;
            }
        }

        private static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;
            if (!ModDetect.ShipyardExpansionInstalled) return;

            try
            {
                _scaler = AccessTools.TypeByName("ShipyardExpansion.SailScaler");
                if (_scaler != null)
                {
                    _angle = AccessTools.Property(_scaler, "Angle");
                    _flipped = AccessTools.Property(_scaler, "Flipped");
                    _flippable = AccessTools.Field(_scaler, "flippable");
                    _setAngle = AccessTools.Method(_scaler, "SetAngle", new[] { typeof(float) });
                    _flipJib = AccessTools.Method(_scaler, "FlipJib", new[] { typeof(bool) });
                }

                _textureChanger = AccessTools.TypeByName("ShipyardExpansion.Scripts.SailTextureChanger");
                if (_textureChanger != null)
                {
                    _textureIndex = AccessTools.Field(_textureChanger, "textureIndex");
                    _setTexture = AccessTools.Method(_textureChanger, "SetTexture", new[] { typeof(string) });
                }

                if (_scaler == null || _angle == null || _flipped == null || _setAngle == null || _flipJib == null)
                {
                    Plugin.Log.LogWarning("[SE] Shipyard Expansion is installed but its SailScaler is not where "
                        + "this version expects. Spar angles and jib flips will not be saved or loaded.");
                    _scaler = null;
                }
                if (_textureChanger != null && (_textureIndex == null || _textureIndex.FieldType != typeof(string) || _setTexture == null))
                {
                    Plugin.Log.LogWarning("[SE] SailTextureChanger has changed; sail textures will not be saved or loaded.");
                    _textureChanger = null;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[SE] could not resolve Shipyard Expansion's sail classes: " + e.Message);
                _scaler = null;
                _textureChanger = null;
            }
        }

        private static GameObject _rememberedBoat;
        private static string _rememberedKey;
        private static string _rememberedEntry;

        /// <summary>
        /// Keeps a copy of SE's entry for the boat as the order starts, for RestoreRig.
        ///
        /// Since Sailwind 0.41 Shipyard.UpdateOrder calls GetData, so SE's entry follows the unpaid order.
        /// Cancel and Exit then rebuild the sails the player owns (LoadData), and SE gives them the angles,
        /// flips and textures of the order that was just called off, matched by nothing but their place on
        /// the mast. A loaded blueprint changes the whole rig, so nearly every sail would come back wrong.
        /// </summary>
        public static void RememberRig(GameObject boat)
        {
            _rememberedBoat = null;
            if (!ModDetect.ShipyardExpansionInstalled || boat == null || GameState.modData == null) return;

            var saveable = boat.GetComponent<SaveableObject>();
            if (saveable == null) return;
            string key = "SEboatSails." + saveable.sceneIndex;
            if (!GameState.modData.TryGetValue(key, out string entry)) return;

            _rememberedBoat = boat;
            _rememberedKey = key;
            _rememberedEntry = entry;
        }

        /// <summary>Puts the copy back. Call before the game rebuilds the boat from before the order.</summary>
        public static void RestoreRig(GameObject boat)
        {
            if (boat == null || boat != _rememberedBoat || GameState.modData == null) return;
            GameState.modData[_rememberedKey] = _rememberedEntry;
        }

        public static void Capture(Sail sail, SailSpec spec)
        {
            if (!Available) return;
            try
            {
                Component scaler = sail.GetComponent(_scaler);
                if (scaler != null)
                {
                    spec.SetExtra(Mod, "angle", ((float)_angle.GetValue(scaler, null)).ToString("R", CultureInfo.InvariantCulture));
                    spec.SetExtra(Mod, "flipped", (bool)_flipped.GetValue(scaler, null) ? "true" : "false");
                }

                Component changer = _textureChanger != null ? sail.GetComponent(_textureChanger) : null;
                if (changer != null)
                {
                    string texture = (string)_textureIndex.GetValue(changer);
                    if (!string.IsNullOrEmpty(texture)) spec.SetExtra(Mod, "textureName", texture);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[SE] could not read settings of '{sail.name}': {e.Message}");
            }
        }

        /// <summary>
        /// True when a live sail has the spar angle and flip a blueprint asks for. Neither can be changed
        /// on an installed sail (SE only shows those buttons for uninstalled sails), so an installed
        /// sail that differs has to be replaced, not adjusted.
        /// </summary>
        public static bool ShapeMatches(Sail sail, SailSpec spec)
        {
            if (!Available || !spec.HasExtrasFrom(Mod)) return true;
            try
            {
                Component scaler = sail.GetComponent(_scaler);
                if (scaler == null) return true;

                if (TryFloat(spec.GetExtra(Mod, "angle"), out float angle)
                    && Mathf.Abs(Mathf.DeltaAngle((float)_angle.GetValue(scaler, null), angle)) > 0.5f)
                    return false;

                bool wantFlipped = spec.GetExtra(Mod, "flipped") == "true";
                return (bool)_flipped.GetValue(scaler, null) == wantFlipped;
            }
            catch
            {
                return true;
            }
        }

        /// <summary>
        /// Applies the spar angle and jib flip to a sail that was just ordered. Call after the scale is
        /// set, because FlipJib positions the flipped sail from its scaled height.
        /// </summary>
        public static void ApplyShape(Sail sail, SailSpec spec)
        {
            if (!Available || !spec.HasExtrasFrom(Mod)) return;
            try
            {
                Component scaler = sail.GetComponent(_scaler);
                if (scaler == null) return;

                if (TryFloat(spec.GetExtra(Mod, "angle"), out float angle))
                    _setAngle.Invoke(scaler, new object[] { angle });

                // A freshly ordered sail starts unflipped, so only a flip needs applying.
                bool canFlip = _flippable == null || (bool)_flippable.GetValue(scaler);
                if (spec.GetExtra(Mod, "flipped") == "true" && canFlip)
                    _flipJib.Invoke(scaler, new object[] { true });
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[SE] could not apply angle or flip to '{sail.name}': {e.Message}");
            }
        }

        /// <summary>Sail textures are free to change on any sail, so this is used on kept sails too.</summary>
        public static void ApplyTexture(Sail sail, SailSpec spec)
        {
            if (_textureChanger == null || !Available || !spec.HasExtrasFrom(Mod)) return;
            try
            {
                Component changer = sail.GetComponent(_textureChanger);
                if (changer == null) return;

                // SE logs an error and changes nothing for a texture it does not have.
                string wanted = spec.GetExtra(Mod, "textureName");
                if (!string.IsNullOrEmpty(wanted) && (string)_textureIndex.GetValue(changer) != wanted)
                    _setTexture.Invoke(changer, new object[] { wanted });
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[SE] could not apply texture to '{sail.name}': {e.Message}");
            }
        }

        private static bool TryFloat(string text, out float value)
        {
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
