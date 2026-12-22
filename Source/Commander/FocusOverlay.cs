using System;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Draws the commander's focus as a read-only ring and label on the map and minimap: a small nested canvas
// under the game's DynamicMap.iconLayer, so it inherits the map's pan, zoom and minimap rotation and sits
// under unit icons. Not part of any drawing store: no eraser, no undo, no channel, no input.
// Positions come from the global x and z of the focus, never a Unity world position (floating origin).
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

        private DynamicMap _map;
        private RectTransform _layer;
        private FocusRingGraphic _ring;
        private RectTransform _labelRoot;
        private Image _plate;
        private TextMeshProUGUI _text;
        private Action _onMapChanged;
        private string _textLabel = string.Empty;
        private string _textReason = string.Empty;
        private int _appliedRevision = -1;
        private bool _shown;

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

        /// <summary>Places the ring and label from the current focus state. Called on map refreshes and when the focus changes.</summary>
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

            CommanderFocusState state = CommanderService.Current;
            bool show = state != null && CommanderService.Config != null && CommanderService.Config.ShowOnMap.Value;
            if (!show)
            {
                if (_shown)
                {
                    _ring.enabled = false;
                    _labelRoot.gameObject.SetActive(false);
                    _shown = false;
                }

                return;
            }

            if (!_shown)
            {
                _ring.enabled = true;
                _labelRoot.gameObject.SetActive(true);
                _shown = true;
            }

            float factor = _map.mapDisplayFactor;
            float scale = _map.mapImage.transform.localScale.x;
            float inverse = scale > 1e-5f ? 1f / scale : 1f;

            Vector2 position = new Vector2(state.X, state.Z) * factor;
            float radius = state.Radius * factor;
            var ringPosition = new Vector3(position.x, position.y, 0f);
            if (_ring.rectTransform.localPosition != ringPosition)
            {
                _ring.rectTransform.localPosition = ringPosition;
            }

            _ring.Set(radius, RingWidth * inverse, Amber);

            var labelPosition = new Vector3(position.x, position.y + radius + LabelGap * inverse, 0f);
            if (_labelRoot.localPosition != labelPosition)
            {
                _labelRoot.localPosition = labelPosition;
            }

            var labelScale = new Vector3(inverse, inverse, 1f);
            if (_labelRoot.localScale != labelScale)
            {
                _labelRoot.localScale = labelScale;
            }

            if (state.Label != _textLabel || state.Reason != _textReason || state.Revision != _appliedRevision)
            {
                _textLabel = state.Label;
                _textReason = state.Reason;
                _appliedRevision = state.Revision;
                ApplyText();
            }
        }

        private void ApplyText()
        {
            if (_text == null) return;
            string label = _textLabel ?? string.Empty;
            string reason = _textReason ?? string.Empty;
            _text.text = string.IsNullOrEmpty(reason) ? label : label + "\n" + reason;

            try
            {
                Vector2 size = _text.GetPreferredValues(_text.text);
                float width = Mathf.Ceil(size.x) + 6f;
                float height = Mathf.Ceil(size.y) + 4f;
                _text.rectTransform.sizeDelta = new Vector2(width, height);
                if (_plate != null)
                {
                    _plate.rectTransform.sizeDelta = new Vector2(width + 14f, height + 8f);
                }
            }
            catch (Exception)
            {
                // No usable font asset: the text still draws with TextMeshPro's default at its rect size.
            }
        }

        private void Attach(DynamicMap map)
        {
            if (map.iconLayer == null) return;

            _layer = NewRect(LayerName, map.iconLayer.transform);
            _layer.SetAsFirstSibling();
            _layer.gameObject.AddComponent<Canvas>(); // keeps the game's icons moving every frame from re-batching our graphics

            _ring = NewRect("Ring", _layer).gameObject.AddComponent<FocusRingGraphic>();
            _ring.raycastTarget = false;
            _ring.enabled = false;

            _labelRoot = NewRect("Label", _layer);
            _labelRoot.gameObject.SetActive(false);

            _plate = NewRect("Plate", _labelRoot).gameObject.AddComponent<Image>();
            _plate.raycastTarget = false;
            _plate.color = PlateColor;

            RectTransform textRect = NewRect("Text", _labelRoot);
            _text = textRect.gameObject.AddComponent<TextMeshProUGUI>();
            _text.raycastTarget = false;
            _text.richText = false;
            _text.alignment = TextAlignmentOptions.Center;
            _text.fontSize = LabelSize;
            _text.color = Amber;
            _text.text = string.Empty;
            ApplyHudStyle(_text);

            _textLabel = string.Empty;
            _textReason = string.Empty;
            _appliedRevision = -1;
            _shown = false;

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
            _ring = null;
            _labelRoot = null;
            _plate = null;
            _text = null;
            _shown = false;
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
