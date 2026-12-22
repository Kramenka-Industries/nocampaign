using UnityEngine;
using UnityEngine.UI;

// The focus ring, drawn as a UI mesh so its stroke keeps the same on-screen width at any map zoom
// (a scaled sprite would thicken as the map zooms in). Coordinates are map-local units; the caller
// sizes the ring rect to the focus radius in those units.
namespace NoCampaign.Commander
{
    internal sealed class FocusRingGraphic : MaskableGraphic
    {
        private const int Segments = 96;

        private float _radius;
        private float _width;
        private Color _tint = Color.white;

        /// <summary>Radius and stroke width of the ring, in the rect's local units.</summary>
        public void Set(float radius, float width, Color color)
        {
            if (_radius == radius && _width == width && _tint == color) return;
            _radius = radius;
            _width = width;
            _tint = color;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            float outer = _radius;
            float inner = Mathf.Max(0f, _radius - _width);
            if (outer <= 0f || outer <= inner)
            {
                return;
            }

            Color32 color = _tint;
            vh.AddVert(new Vector3(0f, 0f), color, Vector4.zero);
            for (int i = 0; i < Segments; i++)
            {
                float angle = i * Mathf.PI * 2f / Segments;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);
                vh.AddVert(new Vector3(cos * inner, sin * inner), color, Vector4.zero);
                vh.AddVert(new Vector3(cos * outer, sin * outer), color, Vector4.zero);
            }

            for (int i = 0; i < Segments; i++)
            {
                int currentInner = 1 + i * 2;
                int currentOuter = currentInner + 1;
                int nextInner = 1 + ((i + 1) % Segments) * 2;
                int nextOuter = nextInner + 1;
                vh.AddTriangle(currentInner, currentOuter, nextOuter);
                vh.AddTriangle(currentInner, nextOuter, nextInner);
            }
        }
    }
}
