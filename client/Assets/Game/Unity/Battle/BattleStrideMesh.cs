using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity
{
    // Keeps the torso stable and gives the two boots independent stance and swing phases.
    internal sealed class BattleStrideMesh : BaseMeshEffect
    {
        private const int Columns = 12;
        private const int Rows = 10;
        private float _swing;
        private float _lift;
        private float _weight;

        public void SetStride(float phase, float weight)
        {
            float swing = Mathf.Sin(phase);
            float lift = Mathf.Cos(phase);
            if ((_weight == 0f && weight == 0f) ||
                (Mathf.Approximately(_swing, swing) && Mathf.Approximately(_lift, lift) && Mathf.Approximately(_weight, weight)))
                return;
            _swing = swing;
            _lift = lift;
            _weight = weight;
            if (graphic != null) graphic.SetVerticesDirty();
        }

        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || _weight <= 0f || mesh.currentVertCount != 4) return;

            UIVertex bottomLeft = default;
            UIVertex topRight = default;
            mesh.PopulateUIVertex(ref bottomLeft, 0);
            mesh.PopulateUIVertex(ref topRight, 2);
            mesh.Clear();

            for (int row = 0; row <= Rows; row++)
            {
                float y = (float)row / Rows;
                float leg = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((0.36f - y) / 0.32f));
                for (int col = 0; col <= Columns; col++)
                {
                    float x = (float)col / Columns;
                    float side = Mathf.SmoothStep(-1f, 1f, Mathf.InverseLerp(0.40f, 0.57f, x));
                    var vertex = bottomLeft;
                    vertex.position.x = Mathf.Lerp(bottomLeft.position.x, topRight.position.x, x) + _swing * side * leg * _weight * 5.5f;
                    vertex.position.y = Mathf.Lerp(bottomLeft.position.y, topRight.position.y, y) + Mathf.Max(0f, _lift * side) * leg * _weight * 5f;
                    vertex.uv0.x = Mathf.Lerp(bottomLeft.uv0.x, topRight.uv0.x, x);
                    vertex.uv0.y = Mathf.Lerp(bottomLeft.uv0.y, topRight.uv0.y, y);
                    mesh.AddVert(vertex);
                }
            }

            for (int row = 0; row < Rows; row++)
            {
                for (int col = 0; col < Columns; col++)
                {
                    int bottom = row * (Columns + 1) + col;
                    int top = bottom + Columns + 1;
                    mesh.AddTriangle(bottom, top, top + 1);
                    mesh.AddTriangle(top + 1, bottom + 1, bottom);
                }
            }
        }
    }
}
