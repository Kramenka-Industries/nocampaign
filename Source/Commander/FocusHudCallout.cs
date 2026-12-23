using System;
using System.Reflection;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;

// The focus in the 3D HUD: a text in the game's own 3D HUD font, pinned over the focus point the way the
// game's runway callout is. It reads like the map label ("PRIORITY · <name>" and the reason). Only shown on
// the 3D HUD (the game's only HUD from 0.35), only for the local player's own faction (or the first side for
// a spectator), and only while the per-client "HUD callout" setting is on.
namespace NoCampaign.Commander
{
    internal sealed class FocusHudCallout
    {
        private const float ScreenMargin = 24f;

        private static readonly FieldInfo RunwayLabelField =
            typeof(PhysicalAirbaseOverlay).GetField("runwayLabel", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly FieldInfo TargetInfoField =
            typeof(PhysicalHMDCenter).GetField("targetInfo", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static TextMeshPro _cachedStyle;

        private TextMeshPro _label;
        private Transform _layer;
        private string _text = string.Empty;
        private int _textRevision = -1;
        private string _textFaction;
        private string _textLabel;
        private string _textReason;
        private bool _textStrategic;
        private bool _textWithFaction;
        private bool _loggedError;

        /// <summary>Called every frame: positions and shows or hides the HUD callout.</summary>
        public void Update()
        {
            try
            {
                UpdateCore();
            }
            catch (Exception exception)
            {
                if (!_loggedError)
                {
                    _loggedError = true;
                    Debug.LogWarning("[NoCampaign] Commander HUD callout failed: " + exception.Message);
                }

                Hide();
            }
        }

        private void UpdateCore()
        {
            if (CommanderService.Config == null || !CommanderService.Config.HudCallout.Value)
            {
                Hide();
                return;
            }

            CommanderFocusState state = Target();
            if (state == null)
            {
                Hide();
                return;
            }

            Camera camera = CameraStateManager.i != null ? CameraStateManager.i.mainCamera : null;
            if (camera == null || !EnsureLabel())
            {
                Hide();
                return;
            }

            // Focus position in the camera's (floating-origin local) space, projected to the screen.
            Vector3 local = new GlobalPosition(state.X, state.Y, state.Z).ToLocalPosition();
            Vector3 screen = camera.WorldToScreenPoint(local);
            if (screen.z <= 0f ||
                screen.x < -ScreenMargin || screen.y < -ScreenMargin ||
                screen.x > camera.pixelWidth + ScreenMargin || screen.y > camera.pixelHeight + ScreenMargin)
            {
                Hide();
                return;
            }

            // The callout text is rebuilt only when the focus it shows changes, not every frame.
            bool withFaction = !CommanderService.IsLocalFaction(state.Faction);
            if (state.Revision != _textRevision || state.Faction != _textFaction || state.Label != _textLabel ||
                state.Reason != _textReason || state.StrategicReached != _textStrategic || withFaction != _textWithFaction)
            {
                _textRevision = state.Revision;
                _textFaction = state.Faction;
                _textLabel = state.Label;
                _textReason = state.Reason;
                _textStrategic = state.StrategicReached;
                _textWithFaction = withFaction;
                _text = CommanderHudText.Callout(state, withFaction);
                _label.text = _text;
            }

            if (_text.Length == 0)
            {
                Hide();
                return;
            }

            // The 3D HUD places its texts on the head-mounted layer at the collimation distance from a screen point.
            PhysicalHUDRoot root = PhysicalHUDRoot.i;
            float collimation = root != null ? root.CollimationDistance : PhysicalHUDRoot.DefaultBaseCollimationDistance;
            _label.transform.localPosition = camera.ScreenToCollimatedLocal(new Vector2(screen.x, screen.y), collimation);
            if (!_label.enabled) _label.enabled = true;
        }

        /// <summary>
        /// The state to show: the local faction's own focus, or, for a spectator, the first displayed one (the
        /// map shows every side there; the single HUD label names its faction).
        /// </summary>
        private static CommanderFocusState Target()
        {
            System.Collections.Generic.IReadOnlyList<CommanderFocusState> states = CommanderService.Displayed;
            if (states == null || states.Count == 0) return null;
            if (!CommanderService.LocalInFaction) return states[0];

            for (int i = 0; i < states.Count; i++)
            {
                CommanderFocusState state = states[i];
                if (state != null && CommanderService.IsLocalFaction(state.Faction)) return state;
            }

            return null;
        }

        private bool EnsureLabel()
        {
            // The 3D HUD is the only HUD from 0.35 on; on the 2D canvas HUD the callout stays hidden.
            HUDModeManager modes = HUDModeManager.i;
            if (modes == null || !modes.IsPhysical3D) return false;

            PhysicalHMDCenter center = PhysicalHMDCenter.i;
            if (center == null) return false;

            Transform layer = center.transform;
            if (_label != null && _layer == layer) return true;

            DestroyLabel();
            _layer = layer;

            TextMeshPro style = CachedStyle(layer);
            if (style == null) return false;

            var rect = new GameObject("NoCampaignFocusCallout", typeof(RectTransform)).GetComponent<RectTransform>();
            rect.gameObject.layer = style.gameObject.layer;
            rect.SetParent(layer, false);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(30f, 6f);

            _label = rect.gameObject.AddComponent<TextMeshPro>();
            _label.font = style.font;
            _label.fontSharedMaterial = style.fontSharedMaterial;
            _label.fontStyle = style.fontStyle;
            _label.fontSize = style.fontSize;
            _label.sortingLayerID = style.sortingLayerID;
            _label.sortingOrder = style.sortingOrder;
            _label.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _label.renderer.receiveShadows = false;
            _label.richText = false;
            _label.textWrappingMode = TextWrappingModes.NoWrap;
            _label.overflowMode = TextOverflowModes.Overflow;
            _label.alignment = TextAlignmentOptions.Center;
            _label.color = new Color(1f, 0.549f, 0.102f, 1f);
            _label.text = string.Empty;
            _label.enabled = false;
            _text = string.Empty;
            return true;
        }

        /// <summary>
        /// The borrowed 3D HUD style, looked up once (the lookup walks the head-mounted layer's children); the
        /// cached style is used again as long as it lives, so a new label never pays for the lookup.
        /// </summary>
        private static TextMeshPro CachedStyle(Transform layer)
        {
            if (_cachedStyle != null && _cachedStyle.font != null) return _cachedStyle;
            _cachedStyle = FindStyle(layer);
            return _cachedStyle;
        }

        /// <summary>The game's own 3D HUD text to borrow the font from: the runway label, else the target readout.</summary>
        private static TextMeshPro FindStyle(Transform layer)
        {
            try
            {
                var overlay = layer.GetComponentInChildren<PhysicalAirbaseOverlay>(true);
                if (overlay != null && RunwayLabelField != null)
                {
                    var runway = RunwayLabelField.GetValue(overlay) as TextMeshPro;
                    if (runway != null && runway.font != null) return runway;
                }

                var center = layer.GetComponent<PhysicalHMDCenter>();
                if (center != null && TargetInfoField != null)
                {
                    var targetInfo = TargetInfoField.GetValue(center) as TextMeshPro;
                    if (targetInfo != null && targetInfo.font != null) return targetInfo;
                }
            }
            catch (Exception)
            {
            }

            return null;
        }

        private void Hide()
        {
            if (_label != null && _label.enabled) _label.enabled = false;
        }

        /// <summary>Drops the label (mission end, plugin teardown).</summary>
        public void Reset()
        {
            DestroyLabel();
        }

        private void DestroyLabel()
        {
            if (_label != null)
            {
                UnityEngine.Object.Destroy(_label.gameObject);
            }

            _label = null;
            _layer = null;
            _text = string.Empty;
        }
    }
}
