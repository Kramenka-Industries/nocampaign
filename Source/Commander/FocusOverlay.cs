using System;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Draws the commander's focus as read-only rings and labels on the map and minimap: a small nested canvas
// under the game's DynamicMap.iconLayer, so it inherits the map's pan, zoom and minimap rotation and sits
// under unit icons. Not part of any drawing store: no eraser, no undo, no channel, no input.
// One ring per displayed state: one for a player in a faction, one per faction for a spectator (the label
// then names the faction). Positions come from the global x and z of the focus, never a Unity world position.
namespace NoCampaign.Commander
{
    internal sealed class FocusOverlay
    {
        private const string LayerName = "NoCampaignFocusLayer";
        private const float RingWidth = 2f;
        private const float LabelSize = 14f;
        private const float LabelGap = 10f;

        private static readonly Color Amber = new Color(1f, 0.549f, 0.102f, 0.95f);
        private static readonly Color PlateColor = new Color(0f, 0f, 0f, 0.6f);

        /// <summary>One ring and its label; reused across refreshes and matched to a displayed state by position in the list.</summary>
        private sealed class Entry
        {
            public FocusRingGraphic Ring;
            public RectTransform LabelRoot;
            public Image Plate;
            public TextMeshProUGUI Text;
            public string Label = string.Empty;
            public string Reason = string.Empty;
            public string Faction = string.Empty;
            public int Revision = -1;
            public bool Shown;
        }

        private readonly List<Entry> _entries = new List<Entry>();
        private DynamicMap _map;
        private RectTransform _layer;
        private Action _onMapChanged;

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

            while (_entries.Count < states.Count)
            {
                _entries.Add(CreateEntry());
            }

            while (_entries.Count > states.Count)
            {
                Entry extra = _entries[_entries.Count - 1];
                _entries.RemoveAt(_entries.Count - 1);
                if (extra.Ring != null) UnityEngine.Object.Destroy(extra.Ring.gameObject);
                if (extra.LabelRoot != null) UnityEngine.Object.Destroy(extra.LabelRoot.gameObject);
            }

            for (int i = 0; i < states.Count; i++)
            {
                CommanderFocusState state = states[i];
                Entry entry = _entries[i];

                if (!entry.Shown)
                {
                    entry.Ring.enabled = true;
                    entry.LabelRoot.gameObject.SetActive(true);
                    entry.Shown = true;
                }

                Vector2 position = new Vector2(state.X, state.Z) * factor;
                float radius = state.Radius * factor;
                var ringPosition = new Vector3(position.x, position.y, 0f);
                if (entry.Ring.rectTransform.localPosition != ringPosition)
                {
                    entry.Ring.rectTransform.localPosition = ringPosition;
                }

                entry.Ring.Set(radius, RingWidth * inverse, Amber);

                var labelPosition = new Vector3(position.x, position.y + radius + LabelGap * inverse, 0f);
                if (entry.LabelRoot.localPosition != labelPosition)
                {
                    entry.LabelRoot.localPosition = labelPosition;
                }

                var labelScale = new Vector3(inverse, inverse, 1f);
                if (entry.LabelRoot.localScale != labelScale)
                {
                    entry.LabelRoot.localScale = labelScale;
                }

                // A spectator's label names the faction; a member's own focus needs no name.
                bool withFaction = !CommanderService.IsLocalFaction(state.Faction);
                if (state.Label != entry.Label || state.Reason != entry.Reason || state.Revision != entry.Revision ||
                    state.Faction != entry.Faction || entry.Text == null)
                {
                    entry.Label = state.Label;
                    entry.Reason = state.Reason;
                    entry.Revision = state.Revision;
                    entry.Faction = state.Faction;
                    ApplyText(entry, withFaction);
                }
            }
        }

        private void HideAll()
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (!entry.Shown) continue;
                entry.Ring.enabled = false;
                entry.LabelRoot.gameObject.SetActive(false);
                entry.Shown = false;
            }
        }

        private void ApplyText(Entry entry, bool withFaction)
        {
            TextMeshProUGUI text = entry.Text;
            if (text == null) return;

            string label = entry.Label ?? string.Empty;
            if (withFaction && !string.IsNullOrEmpty(entry.Faction))
            {
                label = entry.Faction + " · " + label;
            }

            string reason = entry.Reason ?? string.Empty;
            text.text = string.IsNullOrEmpty(reason) ? label : label + "\n" + reason;

            try
            {
                Vector2 size = text.GetPreferredValues(text.text);
                float width = Mathf.Ceil(size.x) + 6f;
                float height = Mathf.Ceil(size.y) + 4f;
                text.rectTransform.sizeDelta = new Vector2(width, height);
                if (entry.Plate != null)
                {
                    entry.Plate.rectTransform.sizeDelta = new Vector2(width + 14f, height + 8f);
                }
            }
            catch (Exception)
            {
                // No usable font asset: the text still draws with TextMeshPro's default at its rect size.
            }
        }

        private Entry CreateEntry()
        {
            var entry = new Entry();

            entry.Ring = NewRect("Ring", _layer).gameObject.AddComponent<FocusRingGraphic>();
            entry.Ring.raycastTarget = false;

            entry.LabelRoot = NewRect("Label", _layer);

            entry.Plate = NewRect("Plate", entry.LabelRoot).gameObject.AddComponent<Image>();
            entry.Plate.raycastTarget = false;
            entry.Plate.color = PlateColor;

            RectTransform textRect = NewRect("Text", entry.LabelRoot);
            entry.Text = textRect.gameObject.AddComponent<TextMeshProUGUI>();
            entry.Text.raycastTarget = false;
            entry.Text.richText = false;
            entry.Text.alignment = TextAlignmentOptions.Center;
            entry.Text.fontSize = LabelSize;
            entry.Text.color = Amber;
            entry.Text.text = string.Empty;
            ApplyHudStyle(entry.Text);

            return entry;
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
            _entries.Clear();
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
            TextMeshProUGUI style = FindHudStyle();
            if (style == null || style.font == null) return;

            text.font = style.font;
            Material material = style.font.material != null ? style.font.material : style.fontSharedMaterial;
            if (material != null)
            {
                text.fontSharedMaterial = material;
            }

            text.fontStyle = style.fontStyle;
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
