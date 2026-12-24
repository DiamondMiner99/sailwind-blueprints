using System;
using System.Collections;
using UnityEngine;

namespace ShipBlueprints.UI
{
    /// <summary>
    /// A picture of the boat from the shipyard camera as the player has it framed. Camera.main only
    /// draws the world; the shipyard's paper UI belongs to the separate "UI camera" and the panel is
    /// IMGUI, so neither ends up in the picture.
    /// </summary>
    internal static class Thumbnail
    {
        public sealed class Result
        {
            public byte[] Png;
        }

        private const int Width = 384;

        public static IEnumerator Capture(Result result)
        {
            yield return new WaitForEndOfFrame();

            Camera camera = Camera.main;
            if (camera == null)
            {
                Plugin.Log.LogWarning("[Thumbnail] no main camera; saving without a picture.");
                yield break;
            }

            // Screen proportions, so the camera renders the view the player sees without stretching it.
            int height = Mathf.Clamp(Mathf.RoundToInt(Width * (float)Screen.height / Mathf.Max(1, Screen.width)), 120, 384);

            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture target = null;
            Texture2D image = null;
            try
            {
                target = RenderTexture.GetTemporary(Width, height, 24);
                camera.targetTexture = target;
                camera.Render();

                RenderTexture.active = target;
                image = new Texture2D(Width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, Width, height), 0, 0);
                image.Apply();
                result.Png = image.EncodeToPNG();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[Thumbnail] could not take the picture: " + e.Message);
                result.Png = null;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                if (target != null) RenderTexture.ReleaseTemporary(target);
                if (image != null) UnityEngine.Object.Destroy(image);
            }
        }
    }
}
