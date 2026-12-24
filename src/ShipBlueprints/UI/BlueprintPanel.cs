using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using ShipBlueprints.Data;
using ShipBlueprints.Yard;
using UnityEngine;

namespace ShipBlueprints.UI
{
    /// <summary>
    /// The Blueprints panel: save the boat on the cradle under a name, and pick a saved blueprint for
    /// this hull to see what loading it would do, load it, or delete it.
    ///
    /// Every state change a click causes is deferred to the end of OnGUI. IMGUI lays each event out in
    /// a separate pass before handling it, and changing what gets drawn in between is what produces
    /// "Getting control N's position in a group with only M controls".
    /// </summary>
    internal class BlueprintPanel : MonoBehaviour
    {
        private const string NameControl = "ShipBlueprints.Name";
        private const float Width = 420f;
        private const float Margin = 24f;
        private const float MaxHeight = 680f;

        /// <summary>Seconds after the first press in which a second one is taken for a double click.</summary>
        private const float DoubleClick = 0.35f;

        private static BlueprintPanel _instance;

        private bool _open;
        private Rect _rect;
        private bool _toggleRequested;
        private bool _typing;
        private bool _saving;
        private Action _deferred;

        private string _hullKey;
        private string _hullName;
        private string _name = "";

        private List<BlueprintStore.Entry> _entries = new List<BlueprintStore.Entry>();
        private BlueprintStore.Entry _selected;
        private Preview _preview;

        // The blueprint whose Delete button has been pressed once and now reads "Confirm delete".
        private BlueprintStore.Entry _pendingDelete;
        private float _pendingDeleteSince;
        private Rect _deleteRect;

        private string _pendingOverwrite;
        private readonly List<string> _status = new List<string>();

        private Vector2 _listScroll;
        private Vector2 _detailScroll;

        public static bool MouseOverPanel
        {
            get
            {
                if (_instance == null || !_instance._open) return false;
                Vector3 mouse = Input.mousePosition;
                return _instance._rect.Contains(new Vector2(mouse.x, Screen.height - mouse.y));
            }
        }

        public static bool Typing => _instance != null && _instance._open && _instance._typing;

        public static bool IsOpen => _instance != null && _instance._open;

        /// <summary>
        /// Opens or closes the panel at the next Update. Applied there rather than at once because the
        /// call can come from another panel's OnGUI, and this panel appearing between IMGUI's layout
        /// pass and the event it laid out for is a layout error.
        /// </summary>
        public static void Toggle()
        {
            if (_instance == null) return;
            _instance._toggleRequested = true;
        }

        public static void Close()
        {
            if (_instance == null) return;
            _instance._toggleRequested = false;
            if (!_instance._open) return;
            _instance._open = false;
            _instance._typing = false;
            _instance._pendingDelete = null;
            OrderPaper.Show();
            _instance.ReleaseThumbnails();
            GUIUtility.keyboardControl = 0;
        }

        private void Awake()
        {
            _instance = this;
            Loader.Finished += OnLoadFinished;
        }

        private void OnDestroy()
        {
            Loader.Finished -= OnLoadFinished;
            OrderPaper.Show();
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            if (_toggleRequested)
            {
                _toggleRequested = false;
                if (_open) Close();
                else Open();
            }
            if (_open && GameState.currentShipyard == null) Close();
        }

        private void Open()
        {
            Shipyard yard = GameState.currentShipyard;
            GameObject boat = yard != null ? yard.GetCurrentBoat() : null;
            if (boat == null) return;

            _hullKey = HullNames.Key(boat);
            _hullName = HullNames.Display(boat);
            _open = true;
            _pendingDelete = null;
            _pendingOverwrite = null;
            _status.Clear();
            OrderPaper.Hide();
            Refresh(null);
        }

        private void Refresh(string selectPath)
        {
            _pendingDelete = null;
            ReleaseThumbnails();
            _entries = BlueprintStore.ListFor(_hullKey, _hullName);
            _selected = null;
            _preview = null;

            if (selectPath == null) return;
            foreach (BlueprintStore.Entry entry in _entries)
            {
                if (string.Equals(Path.GetFullPath(entry.JsonPath), Path.GetFullPath(selectPath), StringComparison.OrdinalIgnoreCase))
                {
                    Select(entry);
                    return;
                }
            }
        }

        private void ReleaseThumbnails()
        {
            foreach (BlueprintStore.Entry entry in _entries) entry.ReleaseThumbnail();
        }

        private void Select(BlueprintStore.Entry entry)
        {
            _selected = entry;
            _pendingDelete = null;
            _preview = null;
            if (entry == null || !entry.Loadable || GameState.currentShipyard == null) return;

            try
            {
                _preview = Resolver.BuildPreview(entry.Blueprint, GameState.currentShipyard);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Panel] could not work out what loading '{entry.Blueprint.name}' would do: {e}");
            }
        }

        private void OnGUI()
        {
            if (!_open || GameState.currentShipyard == null) return;
            Styles.Ensure();

            Event current = Event.current;
            float margin = Styles.Px(Margin);
            float width = Mathf.Min(Styles.Px(Width), Screen.width - margin * 2f);

            // At the left edge, over the order paper (see OrderPaper).
            float height = Mathf.Min(Screen.height - margin * 2f, Styles.Px(MaxHeight));
            _rect = new Rect(margin, (Screen.height - height) * 0.5f, width, height);

            // A click anywhere else gives the keyboard back to the game.
            if (current.type == EventType.MouseDown && !_rect.Contains(current.mousePosition))
                GUIUtility.keyboardControl = 0;

            Color cursor = GUI.skin.settings.cursorColor;
            GUI.skin.settings.cursorColor = Styles.Ink;

            GUI.Box(_rect, GUIContent.none, Styles.Panel);
            GUILayout.BeginArea(new Rect(_rect.x + Styles.Px(16f), _rect.y + Styles.Px(12f), _rect.width - Styles.Px(32f), _rect.height - Styles.Px(24f)));
            // A press anywhere but on the red button, in the panel or out of it, calls the delete off. The raw
            // type, because inside the area a press outside it has the type Ignore.
            if (current.rawType == EventType.MouseDown && _pendingDelete != null && !_deleteRect.Contains(current.mousePosition))
                _pendingDelete = null;

            DrawHeader();
            DrawSaveRow();
            DrawList();
            DrawDetails();
            DrawFooter();
            GUILayout.EndArea();

            GUI.skin.settings.cursorColor = cursor;

            if (current.type == EventType.Repaint) _typing = GUI.GetNameOfFocusedControl() == NameControl;

            if (_deferred != null && current.type != EventType.Layout)
            {
                Action action = _deferred;
                _deferred = null;
                action();
            }
        }

        private void DrawHeader()
        {
            GUILayout.Label("Blueprints: " + _hullName, Styles.Title);
            GUILayout.Space(Styles.Px(6f));
        }

        private void DrawSaveRow()
        {
            GUILayout.Label("Save this boat as", Styles.Small);
            GUILayout.BeginHorizontal();

            // Return saves, the same as the button. Checked before the field draws, while the field
            // still holds focus for this event.
            Event current = Event.current;
            if (current.type == EventType.KeyDown && (current.keyCode == KeyCode.Return || current.keyCode == KeyCode.KeypadEnter)
                && GUI.GetNameOfFocusedControl() == NameControl)
            {
                _deferred = RequestSave;
                current.Use();
            }

            GUI.SetNextControlName(NameControl);
            _name = GUILayout.TextField(_name ?? "", BlueprintStore.NameLength, Styles.Field, GUILayout.ExpandWidth(true), GUILayout.Height(Styles.Px(28f)));

            GUI.enabled = CanAct && !string.IsNullOrEmpty(_name) && _name.Trim().Length > 0;
            if (GUILayout.Button("Save", Styles.Button, GUILayout.Width(Styles.Px(72f)), GUILayout.Height(Styles.Px(28f)))) _deferred = RequestSave;
            GUI.enabled = true;

            GUILayout.EndHorizontal();

            if (_pendingOverwrite != null)
            {
                GUILayout.Label($"\"{_pendingOverwrite}\" is already saved for this hull.", Styles.Body);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Replace it", Styles.Button)) _deferred = () => DoSave(_pendingOverwrite);
                if (GUILayout.Button("Keep it", Styles.Button)) _deferred = () => _pendingOverwrite = null;
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(Styles.Px(8f));
        }

        private void DrawList()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(_entries.Count == 0 ? "Nothing saved for this hull yet." : "Saved", Styles.Heading);
            GUILayout.FlexibleSpace();
            GUI.enabled = CanAct;
            if (GUILayout.Button("Import", Styles.Button, GUILayout.Width(Styles.Px(84f)), GUILayout.Height(Styles.Px(28f)))) _deferred = DoImport;
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            _listScroll = GUILayout.BeginScrollView(_listScroll, GUILayout.ExpandHeight(true));
            foreach (BlueprintStore.Entry entry in _entries) DrawRow(entry);
            GUILayout.EndScrollView();
        }

        private void DrawRow(BlueprintStore.Entry entry)
        {
            GUILayout.BeginHorizontal(entry == _pendingDelete ? Styles.RowDanger : entry == _selected ? Styles.RowSelected : Styles.Row);

            Rect thumbRect = GUILayoutUtility.GetRect(Styles.Px(96f), Styles.Px(60f), GUILayout.Width(Styles.Px(96f)), GUILayout.Height(Styles.Px(60f)));
            Texture2D thumbnail = Settings.SaveThumbnails.Value ? entry.Thumbnail : null;
            if (Event.current.type == EventType.Repaint)
            {
                if (thumbnail != null) GUI.DrawTexture(thumbRect, thumbnail, ScaleMode.ScaleAndCrop);
                else Styles.Empty.Draw(thumbRect, false, false, false, false);
            }

            GUILayout.Space(Styles.Px(8f));
            GUILayout.BeginVertical();
            GUILayout.Label(entry.Blueprint.name, Styles.Heading);
            GUILayout.Label(entry.Incomplete ? "Damaged file" : entry.TooNew ? "From a newer version" : Summary(entry.Blueprint), Styles.Small);
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();

            Rect row = GUILayoutUtility.GetLastRect();
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && row.Contains(e.mousePosition))
            {
                _deferred = () => Select(entry);
                e.Use();
            }
        }

        private void DrawDetails()
        {
            bool hasDetails = _selected != null || _status.Count > 0;
            if (!hasDetails) return;

            GUILayout.Space(Styles.Px(6f));
            _detailScroll = GUILayout.BeginScrollView(_detailScroll, GUILayout.Height(Styles.Px(150f)));

            foreach (string line in _status) GUILayout.Label(line, Styles.Body);
            if (_status.Count > 0 && _selected != null) GUILayout.Space(Styles.Px(6f));

            if (_selected != null)
            {
                Blueprint blueprint = _selected.Blueprint;
                GUILayout.Label(blueprint.name, Styles.Heading);
                if (_selected.Incomplete) GUILayout.Label("The file has no sails or parts in it, so it cannot be loaded.", Styles.Warning);
                else if (_selected.TooNew) GUILayout.Label("It was saved by a newer version of Ship Blueprints, which is needed to load it.", Styles.Warning);

                if (_preview != null)
                {
                    GUILayout.Label(Describe(_preview), Styles.Body);
                    foreach (string line in _preview.Notes.Lines()) GUILayout.Label(line, Styles.Warning);
                }

                if (blueprint.mods != null && blueprint.mods.Count > 0)
                {
                    var names = new List<string>();
                    foreach (ModStamp mod in blueprint.mods) names.Add($"{mod.name} {mod.version}");
                    GUILayout.Label("Saved with " + string.Join(", ", names.ToArray()), Styles.Small);
                }
            }

            GUILayout.EndScrollView();

            if (_selected == null) return;

            GUILayout.BeginHorizontal();
            BlueprintStore.Entry selected = _selected;
            GUI.enabled = CanAct && selected.Loadable;
            if (GUILayout.Button("Load", Styles.Button, GUILayout.Width(Styles.Px(92f)), GUILayout.Height(Styles.Px(28f)))) _deferred = () => DoLoad(selected);
            if (GUILayout.Button("Export", Styles.Button, GUILayout.Width(Styles.Px(92f)), GUILayout.Height(Styles.Px(28f)))) _deferred = () => DoExport(selected);
            GUILayout.FlexibleSpace();

            // Wide enough for the longer label, so that nothing moves when it changes.
            GUI.enabled = CanAct;
            bool armed = _pendingDelete == selected;
            if (GUILayout.Button(armed ? "Confirm delete" : "Delete", armed ? Styles.Danger : Styles.Button,
                GUILayout.Width(Styles.Px(156f)), GUILayout.Height(Styles.Px(28f))))
                _deferred = () => PressDelete(selected);
            if (Event.current.type == EventType.Repaint) _deleteRect = GUILayoutUtility.GetLastRect();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private void DrawFooter()
        {
            GUILayout.Space(Styles.Px(6f));
            GUILayout.BeginHorizontal();
            if (Loader.Busy) GUILayout.Label("Loading...", Styles.Body);
            else if (_saving) GUILayout.Label("Saving...", Styles.Body);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close", Styles.Button, GUILayout.Width(Styles.Px(72f)), GUILayout.Height(Styles.Px(26f)))) _deferred = Close;
            GUILayout.EndHorizontal();
        }

        private bool CanAct => !_saving && !Loader.Busy;

        private static string Summary(Blueprint blueprint)
        {
            float area = 0f;
            foreach (SailSpec sail in blueprint.sails) area += sail.area;
            return $"{blueprint.sails.Count} sail{(blueprint.sails.Count == 1 ? "" : "s")}, area {Mathf.RoundToInt(area)}";
        }

        private static string Describe(Preview preview)
        {
            var parts = new List<string>();
            if (preview.Keep > 0) parts.Add($"keeps {preview.Keep} installed sail{Plural(preview.Keep)}");
            if (preview.Order > 0) parts.Add($"orders {preview.Order} sail{Plural(preview.Order)}");
            if (preview.Remove > 0) parts.Add($"removes {preview.Remove} installed sail{Plural(preview.Remove)}");
            if (preview.PartsChanged > 0) parts.Add($"changes {preview.PartsChanged} part option{Plural(preview.PartsChanged)}");
            if (preview.Repainted.Count > 0) parts.Add("repaints the " + JoinAnd(preview.Repainted));
            if (parts.Count == 0) return "Matches the rig you own.";
            return "Loading " + string.Join(", ", parts.ToArray()) + ".";
        }

        /// <summary>"a", "a and b", "a, b and c".</summary>
        private static string JoinAnd(List<string> items)
        {
            if (items.Count == 1) return items[0];
            return string.Join(", ", items.GetRange(0, items.Count - 1).ToArray()) + " and " + items[items.Count - 1];
        }

        private static string Plural(int count) => count == 1 ? "" : "s";

        private void RequestSave()
        {
            string name = (_name ?? "").Trim();
            if (name.Length == 0 || !CanAct) return;

            // Only the "Replace it" button replaces. A double click on Save or a second Return lands here again.
            if (File.Exists(BlueprintStore.PathFor(_hullName, name)))
            {
                _pendingOverwrite = name;
                return;
            }
            DoSave(name);
        }

        private void DoSave(string name)
        {
            _pendingOverwrite = null;
            Shipyard yard = GameState.currentShipyard;
            if (yard == null || !CanAct) return;

            Blueprint blueprint;
            int skipped;
            try
            {
                blueprint = Capture.FromCurrentBoat(yard, name, out skipped);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[Panel] could not read the boat: " + e);
                _status.Clear();
                _status.Add("Could not save. The log has details.");
                return;
            }

            GUIUtility.keyboardControl = 0;
            _saving = true;
            StartCoroutine(SaveRoutine(blueprint, skipped));
        }

        private IEnumerator SaveRoutine(Blueprint blueprint, int skipped)
        {
            var picture = new Thumbnail.Result();
            if (Settings.SaveThumbnails.Value) yield return StartCoroutine(Thumbnail.Capture(picture));

            _saving = false;
            _status.Clear();

            if (BlueprintStore.Save(blueprint, picture.Png, out string path))
            {
                _status.Add($"Saved \"{blueprint.name}\".");
                if (skipped > 0)
                    _status.Add($"{skipped} sail{Plural(skipped)} on masts the parts order removes {(skipped == 1 ? "was" : "were")} left out.");
                if (_open) Refresh(path);
            }
            else
            {
                _status.Add("Could not save. The log has details.");
            }
        }

        private void DoLoad(BlueprintStore.Entry entry)
        {
            if (entry == null || !entry.Loadable || !CanAct) return;
            _status.Clear();
            _pendingDelete = null;
            if (!Loader.Begin(entry.Blueprint)) _status.Add("Could not start loading.");
        }

        private void DoExport(BlueprintStore.Entry entry)
        {
            if (entry == null || !entry.Loadable || !CanAct) return;
            _status.Clear();
            _pendingDelete = null;
            try
            {
                GUIUtility.systemCopyBuffer = ShareCode.Encode(entry.Blueprint);
                _status.Add($"Copied a code for \"{entry.Blueprint.name}\" to the clipboard.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Panel] could not export '{entry.Blueprint.name}': {e}");
                _status.Add("Could not export. The log has details.");
            }
        }

        private void DoImport()
        {
            if (!CanAct) return;
            _status.Clear();
            _pendingDelete = null;
            _pendingOverwrite = null;
            try
            {
                Blueprint blueprint = BlueprintStore.Import(GUIUtility.systemCopyBuffer, _hullKey, _hullName, out string path, out bool added);
                _status.Add(added ? $"Imported \"{blueprint.name}\"." : $"Already saved as \"{blueprint.name}\".");
                Refresh(path);
                // Saved all the same: it is in the list when that boat is on the cradle.
                if (_selected == null) _status.Add($"It is for the {blueprint.hullName}, so it is not listed for this boat.");
            }
            catch (FormatException e)
            {
                Plugin.Log.LogInfo("[Panel] nothing imported: " + e.Message + (e.InnerException != null ? " " + e.InnerException.Message : ""));
                _status.Add(e.Message);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[Panel] could not import: " + e);
                _status.Add("Could not import. The log has details.");
            }
        }

        private void PressDelete(BlueprintStore.Entry entry)
        {
            if (entry == null || !CanAct) return;
            if (_pendingDelete != entry)
            {
                _pendingDelete = entry;
                _pendingDeleteSince = Time.realtimeSinceStartup;
            }
            else if (Time.realtimeSinceStartup - _pendingDeleteSince >= DoubleClick)
            {
                DoDelete(entry);
            }
        }

        private void DoDelete(BlueprintStore.Entry entry)
        {
            _pendingDelete = null;
            _status.Clear();
            string name = entry.Blueprint.name;
            if (BlueprintStore.Delete(entry))
            {
                _status.Add($"Deleted \"{name}\".");
                Refresh(null);
            }
            else
            {
                _status.Add("Could not delete. The log has details.");
            }
        }

        private void OnLoadFinished(LoadReport report)
        {
            // The order paper behind this panel has the price and Confirm, so the panel gets out of its
            // way, unless there is something to read first.
            if (!report.Failed && report.Notes.Count == 0)
            {
                Close();
                return;
            }

            // Closed while the load ran: opened again, or what could not be loaded would never be seen.
            if (!_open) Open();
            _status.Clear();
            _status.Add(report.Failed ? $"Loading \"{report.Name}\" did not finish." : $"Loaded \"{report.Name}\".");
            _status.Add($"Kept {report.Kept}, ordered {report.Ordered} and removed {report.Removed} sail{Plural(report.Removed)}; "
                + $"changed {report.PartsChanged} part option{Plural(report.PartsChanged)}"
                + (report.Repainted.Count > 0 ? "; repainted the " + JoinAnd(report.Repainted) : "") + ".");
            foreach (string line in report.Notes.Lines()) _status.Add(line);

            // The preview compared the blueprint with the boat before loading, so it no longer applies.
            _preview = null;
        }
    }
}
