using System;
using UnityEngine;

namespace ShipBlueprints.Yard
{
    /// <summary>
    /// The "Blueprints" button in the shipyard's own UI. It is a copy of the Exit shipyard button, so it
    /// has the game's paper and lettering, and it opens the Blueprints panel.
    ///
    /// The shipyard UI is world-space geometry, not a canvas, so there is no layout to add a button to.
    /// The copy sits to the right of Exit in the top left corner, the one part of the screen no shipyard
    /// page uses. It is a child of Exit because NANDTweaks moves Exit to suit the screen's shape
    /// (ShipyardUITweaks.UpdatePositions), and this way the two move together.
    /// </summary>
    internal class BlueprintsButton : GoPointerButton
    {
        private static BlueprintsButton _instance;

        public static void Ensure()
        {
            if (_instance != null || ShipyardUI.instance == null) return;

            ShipyardButton anchor = FindExit();
            if (anchor == null)
            {
                Plugin.Log.LogWarning("[Button] no Exit button found in the shipyard UI; the Blueprints button was not added.");
                return;
            }

            // Copied while inactive so nothing on the copy wakes up before the original's button
            // behavior is removed from it.
            bool wasActive = anchor.gameObject.activeSelf;
            anchor.gameObject.SetActive(false);
            GameObject copy = Instantiate(anchor.gameObject, anchor.transform.parent);
            anchor.gameObject.SetActive(wasActive);
            copy.name = "ShipBlueprintsButton";

            foreach (GoPointerButton inherited in copy.GetComponents<GoPointerButton>())
                DestroyImmediate(inherited);

            // GoPointerButton.Start adds an outline component, and the copy carries the original's. A
            // second one would draw a second outline.
            foreach (Component component in copy.GetComponents<Component>())
            {
                if (component != null && component.GetType().Name == "Outline") DestroyImmediate(component);
            }

            // Offsets are in button sizes. In the Exit button's own space its size is its mesh's size.
            MeshFilter filter = anchor.GetComponent<MeshFilter>();
            Vector3 size = filter != null && filter.sharedMesh != null ? filter.sharedMesh.bounds.size : Vector3.one;
            copy.transform.SetParent(anchor.transform, false);
            copy.transform.localRotation = Quaternion.identity;
            copy.transform.localScale = Vector3.one;
            copy.transform.localPosition = new Vector3(size.x * Settings.ButtonOffsetX.Value, size.y * Settings.ButtonOffsetY.Value, 0f);

            _instance = copy.AddComponent<BlueprintsButton>();
            _instance.lookText = "Blueprints";

            TextMesh label = copy.GetComponentInChildren<TextMesh>(true);
            if (label != null) label.text = "Blueprints";

            copy.SetActive(true);
            Plugin.Log.LogInfo($"[Button] added beside '{anchor.name}' ({anchor.function}).");
        }

        private static ShipyardButton FindExit()
        {
            foreach (ShipyardButton button in ShipyardUI.instance.GetComponentsInChildren<ShipyardButton>(true))
            {
                if (button != null && button.function == ShipyardButton.ButtonFunction.exitShipyard) return button;
            }
            return null;
        }

        public override void OnActivate()
        {
            try
            {
                UI.BlueprintPanel.Toggle();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[Button] could not open the Blueprints panel: " + e);
            }
        }
    }
}
