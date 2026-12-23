using System.Collections.Generic;
using UnityEngine;

// The commander's debug view: a small on-screen list (per-client setting "Debug view"), drawn with IMGUI so it
// needs no canvas or font. It shows the displayed focus, subtasks, preparations and plan, and, on the server,
// the ranked candidates with their factors. The lines are rebuilt only when the displayed state or the ranking
// changes, and drawn only on the Repaint event: OnGUI runs for every IMGUI event (several per frame), so doing
// the work there each time would cost both CPU and garbage every frame.
namespace NoCampaign.Commander
{
    internal sealed class CommanderDebugView
    {
        private const int FontSize = 11;
        private const float LineHeight = FontSize + 3f;
        private const float Padding = 6f;
        private const float Width = 420f;

        private readonly List<string> _lines = new List<string>();
        private GUIStyle _style;
        private Texture2D _background;
        private int _keyDisplayed = -1;
        private int _keyRanked = -1;
        private bool _keyServer;
        private bool _hasKey;

        /// <summary>Draws the list while the per-client "Debug view" setting is on. Called from OnGUI.</summary>
        public void Draw(bool server)
        {
            if (CommanderService.Config == null || !CommanderService.Config.DebugView.Value) return;

            // IMGUI calls OnGUI for every event (Layout, mouse moves, keys): only the Repaint paints anything.
            if (Event.current != null && Event.current.type != EventType.Repaint) return;

            int displayed = CommanderService.DisplayedVersion;
            int ranked = server ? CommanderService.RankedVersion : 0;
            if (!_hasKey || displayed != _keyDisplayed || ranked != _keyRanked || server != _keyServer)
            {
                _keyDisplayed = displayed;
                _keyRanked = ranked;
                _keyServer = server;
                _hasKey = true;
                _lines.Clear();
                CommanderHudText.FillDebugLines(_lines, CommanderService.Displayed,
                    server ? CommanderService.RankedLines(CommanderService.LocalHq()) : null, server);
            }

            EnsureStyle();
            float height = _lines.Count * LineHeight + Padding * 2f;
            var area = new Rect(8f, 8f, Width, height);
            if (_background != null) GUI.DrawTexture(area, _background);

            float y = area.y + Padding;
            for (int i = 0; i < _lines.Count; i++)
            {
                GUI.Label(new Rect(area.x + Padding, y, area.width - Padding * 2f, LineHeight), _lines[i], _style);
                y += LineHeight;
            }
        }

        private void EnsureStyle()
        {
            if (_style != null) return;
            _style = new GUIStyle(GUI.skin.label);
            _style.fontSize = FontSize;
            _style.richText = false;
            _style.wordWrap = false;
            _style.normal.textColor = new Color(1f, 0.85f, 0.55f, 1f);
            _background = new Texture2D(1, 1);
            _background.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.65f));
            _background.Apply();
        }

        /// <summary>Frees the IMGUI resources.</summary>
        public void Reset()
        {
            if (_background != null)
            {
                Object.Destroy(_background);
                _background = null;
            }

            _style = null;
            _hasKey = false;
            _lines.Clear();
        }
    }
}
