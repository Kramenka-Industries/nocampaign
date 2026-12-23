using System;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Draws the commander's focus and its subtasks as read-only rings and labels on the map and minimap: a small
// nested canvas under the game's DynamicMap.iconLayer, so it inherits the map's pan, zoom and minimap rotation
// and sits under unit icons. Not part of any drawing store: no eraser, no undo, no channel, no input.
// One large amber ring per displayed focus, one smaller amber ring and a short code (SEAD, CAS, DCA, OCA,
// STRIKE, SCOUT, SEIZE, CAP) per subtask, and one cyan ring per pre-strategic preparation (AD, DEAD, SCOUT,
// ABL, TBM). Positions come from the global x and z of the focus, never a Unity world position.
namespace NoCampaign.Commander
{
    internal sealed class FocusOverlay
    {
        private const string LayerName = "NoCampaignFocusLayer";
        private const float FocusRingWidth = 2f;
        private const float SubtaskRingWidth = 1.5f;
        private const float FocusLabelSize = 14f;
        private const float SubtaskLabelSize = 11f;
        private const float LabelGap = 10f;
        private const float PlanMarkerRadius = 1500f;

        private const byte TierFocus = 0;
        private const byte TierSubtask = 1;
        private const byte TierPrep = 2;
        private const byte TierPlan = 3;

        private static readonly Color FocusColor = new Color(1f, 0.549f, 0.102f, 0.95f);
        private static readonly Color SubtaskColor = new Color(1f, 0.78f, 0.42f, 0.9f);
        private static readonly Color PrepColor = new Color(0.35f, 0.85f, 1f, 0.9f);
        private static readonly Color PlanColor = new Color(0.55f, 1f, 0.55f, 0.9f);
        private static readonly Color PlateColor = new Color(0f, 0f, 0f, 0.6f);

        /// <summary>The game's HUD text whose font the labels borrow; looked up once and kept while it lives.</summary>
        private static TextMeshProUGUI _hudStyle;

        /// <summary>One marker to draw this refresh: the focus itself, one of its subtasks, or one of its preparations.</summary>
        private struct Spec
        {
            public byte Tier;
            public float X;
            public float Z;
            public float Radius;
            public string Title;
            public string Detail;
        }

        /// <summary>A ring and its label, reused across refreshes and matched to a spec by list position.</summary>
        private sealed class Marker
        {
            public FocusRingGraphic Ring;
            public RectTransform LabelRoot;
            public Image Plate;
            public TextMeshProUGUI Text;
            public string Title = string.Empty;
            public string Detail = string.Empty;
            public byte Tier;
            public bool Shown;
        }

        private readonly List<Marker> _markers = new List<Marker>();
        private readonly List<Spec> _specs = new List<Spec>();
        private DynamicMap _map;
        private RectTransform _layer;
        private Action _onMapChanged;
        private int _specsVersion = -1;
        private bool _specsVisible;

        /// <summary>Called every frame: follows the game's map object and rebuilds the layer if it was replaced.</summary>
        public void Update()
        {
            try
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                if (!ReferenceEquals(map, _map))
                {
                    Detach();
                    _map = map;
                    if (map != null)
                    {
                        Attach(map);
                    }
                }

                if (_layer != null && _layer.parent == null)
                {
                    // The map canvas went away under us (mission change): rebuild on the next map object.
                    Detach();
                    _map = null;
                }
            }
            catch (Exception)
            {
                Detach();
                _map = null;
            }
        }

        /// <summary>Places the rings and labels from the displayed focus states. Called on map refreshes and when the display changes.</summary>
        public void Refresh()
        {
            try
            {
                RefreshCore();
            }
            catch (Exception)
            {
                // The map went away under us (mission end, scene change): the layer is rebuilt on the next map.
                Detach();
                _map = null;
            }
        }

        private void RefreshCore()
        {
            if (_layer == null || _map == null || _map.mapImage == null) return;

            IReadOnlyList<CommanderFocusState> states = CommanderService.Displayed;
            bool show = CommanderService.Config != null && CommanderService.Config.ShowOnMap.Value &&
                        states != null && states.Count > 0;
            if (!show)
            {
                HideAll();
                return;
            }

            float factor = _map.mapDisplayFactor;
            float scale = _map.mapImage.transform.localScale.x;
            float inverse = scale > 1e-5f ? 1f / scale : 1f;

            // The specs carry strings, so they are rebuilt only when the displayed focus changes, not on every
            // map refresh (10 Hz, and every frame while the map is panned): the geometry pass below runs every time.
            int version = CommanderService.DisplayedVersion;
            if (_specsVersion != version || !_specsVisible)
            {
                _specsVersion = version;
                _specsVisible = true;
                BuildSpecs(states);
            }

            // Markers are pooled: growing creates what is missing, shrinking just hides the extras, so neither the
            // map refresh nor a change of tasks destroys and rebuilds game objects (and looks the HUD style up again).
            while (_markers.Count < _specs.Count)
            {
                _markers.Add(CreateMarker());
            }

            for (int i = _specs.Count; i < _markers.Count; i++)
            {
                Marker extra = _markers[i];
                if (!extra.Shown) continue;
                extra.Ring.enabled = false;
                extra.LabelRoot.gameObject.SetActive(false);
                extra.Shown = false;
            }

            for (int i = 0; i < _specs.Count; i++)
            {
                Spec spec = _specs[i];
                Marker marker = _markers[i];

                if (!marker.Shown)
                {
                    marker.Ring.enabled = true;
                    marker.LabelRoot.gameObject.SetActive(true);
                    marker.Shown = true;
                }

                Vector2 position = new Vector2(spec.X, spec.Z) * factor;
                float radius = spec.Radius * factor;
                var ringPosition = new Vector3(position.x, position.y, 0f);
                if (marker.Ring.rectTransform.localPosition != ringPosition)
                {
                    marker.Ring.rectTransform.localPosition = ringPosition;
                }

                marker.Ring.Set(radius, (spec.Tier == TierFocus ? FocusRingWidth : SubtaskRingWidth) * inverse,
                    ColorFor(spec.Tier));

                var labelPosition = new Vector3(position.x, position.y + radius + LabelGap * inverse, 0f);
                if (marker.LabelRoot.localPosition != labelPosition)
                {
                    marker.LabelRoot.localPosition = labelPosition;
                }

                var labelScale = new Vector3(inverse, inverse, 1f);
                if (marker.LabelRoot.localScale != labelScale)
                {
                    marker.LabelRoot.localScale = labelScale;
                }

                if (marker.Tier != spec.Tier || marker.Title != spec.Title || marker.Detail != spec.Detail ||
                    marker.Text == null)
                {
                    marker.Tier = spec.Tier;
                    marker.Title = spec.Title;
                    marker.Detail = spec.Detail;
                    ApplyText(marker);
                }
            }
        }

        /// <summary>Builds the flat list of markers to draw: each display's focus ring, then its subtask rings.</summary>
        private void BuildSpecs(IReadOnlyList<CommanderFocusState> states)
        {
            _specs.Clear();
            for (int i = 0; i < states.Count; i++)
            {
                CommanderFocusState state = states[i];
                if (state == null) continue;

                bool withFaction = !CommanderService.IsLocalFaction(state.Faction);
                var focus = new Spec();
                focus.Tier = TierFocus;
                focus.X = state.X;
                focus.Z = state.Z;
                focus.Radius = state.Radius;
                focus.Title = withFaction && !string.IsNullOrEmpty(state.Faction)
                    ? state.Faction + " \u00b7 " + state.Label
                    : state.Label;
                focus.Detail = state.Reason;
                _specs.Add(focus);

                if (state.Subtasks == null) continue;
                for (int j = 0; j < state.Subtasks.Count; j++)
                {
                    CommanderSubtaskState subtask = state.Subtasks[j];
                    if (subtask == null) continue;
                    var spec = new Spec();
                    spec.Tier = TierSubtask;
                    spec.X = subtask.X;
                    spec.Z = subtask.Z;
                    spec.Radius = subtask.Radius;
                    spec.Title = string.IsNullOrEmpty(subtask.Label) || subtask.Label == state.Label
                        ? subtask.Code
                        : subtask.Code + " \u00b7 " + subtask.Label;
                    spec.Detail = string.Empty;
                    _specs.Add(spec);
                }

                if (state.Preparation == null) continue;
                for (int j = 0; j < state.Preparation.Count; j++)
                {
                    CommanderPrepState prep = state.Preparation[j];
                    if (prep == null) continue;
                    var spec = new Spec();
                    spec.Tier = TierPrep;
                    spec.X = prep.X;
                    spec.Z = prep.Z;
                    spec.Radius = prep.Radius;
                    spec.Title = string.IsNullOrEmpty(prep.Label)
                        ? prep.Code
                        : prep.Code + " \u00b7 " + prep.Label;
                    spec.Detail = string.Empty;
                    _specs.Add(spec);
                }

                // The grand plan: where the attack goes from and which base is being held. Small green rings,
                // the same for the whole plan, so the map shows the axis without moving every tick.
                CommanderPlanState plan = state.Plan;
                if (plan != null)
                {
                    if (!string.IsNullOrEmpty(plan.DefendName))
                    {
                        var defend = new Spec();
                        defend.Tier = TierPlan;
                        defend.X = plan.DefendX;
                        defend.Z = plan.DefendZ;
                        defend.Radius = PlanMarkerRadius;
                        defend.Title = "HOLD \u00b7 " + plan.DefendName;
                        defend.Detail = string.Empty;
                        _specs.Add(defend);
                    }

                    if (!string.IsNullOrEmpty(plan.AttackFromName) &&
                        (plan.AttackFromX != plan.DefendX || plan.AttackFromZ != plan.DefendZ))
                    {
                        var attack = new Spec();
                        attack.Tier = TierPlan;
                        attack.X = plan.AttackFromX;
                        attack.Z = plan.AttackFromZ;
                        attack.Radius = PlanMarkerRadius;
                        attack.Title = "ATTACK \u00b7 " + plan.AttackFromName;
                        attack.Detail = string.Empty;
                        _specs.Add(attack);
                    }
                }
            }
        }

        private static Color ColorFor(byte tier)
        {
            if (tier == TierFocus) return FocusColor;
            if (tier == TierPrep) return PrepColor;
            if (tier == TierPlan) return PlanColor;
            return SubtaskColor;
        }

        private void HideAll()
        {
            _specsVisible = false;
            for (int i = 0; i < _markers.Count; i++)
            {
                Marker marker = _markers[i];
                if (!marker.Shown) continue;
                marker.Ring.enabled = false;
                marker.LabelRoot.gameObject.SetActive(false);
                marker.Shown = false;
            }
        }

        private static void ApplyText(Marker marker)
        {
            TextMeshProUGUI text = marker.Text;
            if (text == null) return;

            string title = marker.Title ?? string.Empty;
            string detail = marker.Detail ?? string.Empty;
            text.fontSize = marker.Tier == TierFocus ? FocusLabelSize : SubtaskLabelSize;
            text.color = ColorFor(marker.Tier);
            text.text = string.IsNullOrEmpty(detail) ? title : title + "\n" + detail;

            try
            {
                Vector2 size = text.GetPreferredValues(text.text);
                float width = Mathf.Ceil(size.x) + 6f;
                float height = Mathf.Ceil(size.y) + 4f;
                text.rectTransform.sizeDelta = new Vector2(width, height);
                if (marker.Plate != null)
                {
                    marker.Plate.rectTransform.sizeDelta = new Vector2(width + 14f, height + 8f);
                }
            }
            catch (Exception)
            {
                // No usable font asset: the text still draws with TextMeshPro's default at its rect size.
            }
        }

        private Marker CreateMarker()
        {
            var marker = new Marker();

            marker.Ring = NewRect("Ring", _layer).gameObject.AddComponent<FocusRingGraphic>();
            marker.Ring.raycastTarget = false;

            marker.LabelRoot = NewRect("Label", _layer);

            marker.Plate = NewRect("Plate", marker.LabelRoot).gameObject.AddComponent<Image>();
            marker.Plate.raycastTarget = false;
            marker.Plate.color = PlateColor;

            RectTransform textRect = NewRect("Text", marker.LabelRoot);
            marker.Text = textRect.gameObject.AddComponent<TextMeshProUGUI>();
            marker.Text.raycastTarget = false;
            marker.Text.richText = false;
            marker.Text.alignment = TextAlignmentOptions.Center;
            marker.Text.fontSize = FocusLabelSize;
            marker.Text.color = FocusColor;
            marker.Text.text = string.Empty;
            ApplyHudStyle(marker.Text);

            return marker;
        }

        private void Attach(DynamicMap map)
        {
            if (map.iconLayer == null) return;

            _layer = NewRect(LayerName, map.iconLayer.transform);
            _layer.SetAsFirstSibling();
            _layer.gameObject.AddComponent<Canvas>(); // keeps the game's icons moving every frame from re-batching our graphics

            _onMapChanged = Refresh;
            map.onMapChanged += _onMapChanged;
            Refresh();
        }

        private void Detach()
        {
            if (_map != null && _onMapChanged != null)
            {
                try
                {
                    _map.onMapChanged -= _onMapChanged;
                }
                catch (Exception)
                {
                }
            }

            _onMapChanged = null;
            if (_layer != null)
            {
                UnityEngine.Object.Destroy(_layer.gameObject);
            }

            _layer = null;
            _markers.Clear();
            _specs.Clear();
            _specsVersion = -1;
            _specsVisible = false;
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = Vector2.zero;
            rect.localPosition = Vector3.zero;
            return rect;
        }

        /// <summary>Uses the game's HUD font and material so the label reads like the rest of the HUD; the font's own material, not a glow one.</summary>
        private static void ApplyHudStyle(TextMeshProUGUI text)
        {
            TextMeshProUGUI style = HudStyle();
            if (style == null || style.font == null) return;

            text.font = style.font;
            Material material = style.font.material != null ? style.font.material : style.fontSharedMaterial;
            if (material != null)
            {
                text.fontSharedMaterial = material;
            }

            text.fontStyle = style.fontStyle;
        }

        /// <summary>The borrowed HUD style, looked up only when it is missing (its lookup walks every loaded object).</summary>
        private static TextMeshProUGUI HudStyle()
        {
            if (_hudStyle != null && _hudStyle.font != null) return _hudStyle;
            _hudStyle = FindHudStyle();
            return _hudStyle;
        }

        private static TextMeshProUGUI FindHudStyle()
        {
            try
            {
                // The game's own landing guide label first (the same text the runway callout borrows), by name so a
                // game update that renames or removes it only costs the font style, not the whole class.
                Type overlayType = typeof(DynamicMap).Assembly.GetType("AirbaseOverlay");
                if (overlayType != null)
                {
                    FieldInfo field = overlayType.GetField("airbaseLabel",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    if (field != null)
                    {
                        UnityEngine.Object[] overlays = Resources.FindObjectsOfTypeAll(overlayType);
                        for (int i = 0; i < overlays.Length; i++)
                        {
                            if (overlays[i] == null) continue;
                            var label = field.GetValue(overlays[i]) as TextMeshProUGUI;
                            if (label != null && label.font != null) return label;
                        }
                    }
                }

                TextMeshProUGUI[] texts = Resources.FindObjectsOfTypeAll<TextMeshProUGUI>();
                for (int i = 0; i < texts.Length; i++)
                {
                    if (texts[i] != null && texts[i].font != null) return texts[i];
                }
            }
            catch (Exception)
            {
            }

            return null;
        }
    }
}
