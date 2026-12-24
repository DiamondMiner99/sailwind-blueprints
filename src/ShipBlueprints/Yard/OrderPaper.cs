using System.Collections.Generic;
using UnityEngine;

namespace ShipBlueprints.Yard
{
    /// <summary>
    /// Hides the shipyard's "Current order" paper while the Blueprints panel is open over it.
    ///
    /// Its pieces are hidden one by one rather than their parent, because the Clean Ship and Repair
    /// Ship buttons on the other side of the screen are children of the same object. Nothing in the
    /// game, Shipyard Expansion or NANDTweaks switches these pieces on or off (NANDTweaks moves the
    /// parent), so what is hidden here is exactly what has to be shown again. The order itself carries
    /// on: ShipyardUIOrderText writes its text whether or not it is showing.
    /// </summary>
    internal static class OrderPaper
    {
        private static readonly List<GameObject> Hidden = new List<GameObject>();

        public static void Hide()
        {
            Show();
            ShipyardUI ui = ShipyardUI.instance;
            if (ui == null || ui.shipyardOrderText == null) return;
            Transform paper = ui.shipyardOrderText.transform.parent;
            // The order text has only ever been a child of its own panel. If that changes, hiding its
            // siblings could take the whole shipyard screen with it.
            if (paper == null || paper == ui.transform || paper.parent == ui.transform)
            {
                Plugin.Log.LogWarning("[Order] the order paper is not where it is expected; it stays up behind the Blueprints panel.");
                return;
            }

            foreach (Transform piece in paper)
            {
                if (!piece.gameObject.activeSelf || IsHullService(piece)) continue;
                piece.gameObject.SetActive(false);
                Hidden.Add(piece.gameObject);
            }
        }

        public static void Show()
        {
            foreach (GameObject piece in Hidden)
            {
                if (piece != null) piece.SetActive(true);
            }
            Hidden.Clear();
        }

        private static bool IsHullService(Transform piece)
        {
            var button = piece.GetComponent<ShipyardButton>();
            return button != null && (button.function == ShipyardButton.ButtonFunction.cleanHull
                || button.function == ShipyardButton.ButtonFunction.repair);
        }
    }
}
