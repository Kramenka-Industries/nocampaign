using System.Collections.Generic;
using UnityEngine;

// The commander's debug view: a small on-screen list (per-client setting "Debug view"), drawn with IMGUI so it
// needs no canvas or font. It shows the displayed focus, subtasks, preparations and plan, and, on the server,
// the ranked candidates with their factors. See docs/FLIGHT_TASKING.md and DECISIONS.md D-031.
namespace NoCampaign.Commander
{
    internal sealed class CommanderDebugView
    {
        private const int FontSize = 11;

        private GUIStyle _style;
        private Texture2D _background;

        /// <summary>Draws the list while the per-client "Debug view" setting is on. Called from OnGUI.</summary>
        public void Draw(bool server)
        {
            if (CommanderService.Config == null || !CommanderService.Config.DebugView.Value) return;

            IReadOnlyList<string> ranked = server ? CommanderService.RankedLines(CommanderService.LocalHq()) : null;
            List<string> lines = CommanderHudText.DebugLines(CommanderService.Displayed, ranked, server);

            EnsureStyle();
            float lineHeight = _style.lineHeight > 0f ? _style.lineHeight : FontSize + 3f;
            float height = lines.Count * lineHeight + 8f;

            var area = new Rect(8f, 8f, 420f, height);
            GUI.DrawTexture(area, _background);
            GUILayout.BeginArea(new Rect(area.x + 4f, area.y + 4f, area.width - 8f, area.height - 8f));
            for (int i = 0; i < lines.Count; i++)
            {
                GUILayout.Label(lines[i], _style);
            }

            GUILayout.EndArea();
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
        }
    }
}
