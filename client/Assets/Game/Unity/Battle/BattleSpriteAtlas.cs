using UnityEngine;

namespace Game.Unity
{
    internal sealed class BattleSpriteAtlas
    {
        private const int CellSize = 320;
        private readonly Sprite[] _idle;
        private readonly Sprite[] _run;
        private readonly Sprite[] _attack;
        private readonly Sprite[] _hit;

        public Sprite FirstPose => _idle[0];

        private BattleSpriteAtlas(Texture2D texture, string id)
        {
            _idle = ReadRow(texture, id, "idle", 0, 4);
            _run = ReadRow(texture, id, "run", 1, 6);
            _attack = ReadRow(texture, id, "attack", 2, 8);
            _hit = ReadRow(texture, id, "hit", 3, 3);
        }

        public static BattleSpriteAtlas Create(Sprite atlas, string id)
        {
            if (atlas == null || atlas.texture.width != 8 * CellSize || atlas.texture.height != 5 * CellSize)
                return null;
            return new BattleSpriteAtlas(atlas.texture, id);
        }

        private static Sprite[] ReadRow(Texture2D texture, string id, string pose, int row, int length)
        {
            var frames = new Sprite[length];
            for (int frame = 0; frame < frames.Length; frame++)
            {
                var rect = new Rect(frame * CellSize, texture.height - (row + 1) * CellSize, CellSize, CellSize);
                frames[frame] = Sprite.Create(texture, rect, new Vector2(0.5f, 0f), 100f, 0, SpriteMeshType.FullRect);
                frames[frame].name = id + "." + pose + "." + frame;
            }
            return frames;
        }

        public Sprite GetPose(bool moving, float stridePhase, float idlePhase, float attackProgress, float hitProgress)
        {
            if (hitProgress >= 0f) return SampleSequence(_hit, hitProgress);
            if (attackProgress >= 0f) return SampleSequence(_attack, attackProgress);
            if (moving) return SampleLoop(_run, stridePhase / (2f * Mathf.PI));
            return SampleLoop(_idle, idlePhase / (2f * Mathf.PI));
        }

        private static Sprite SampleSequence(Sprite[] frames, float progress)
        {
            int index = Mathf.Clamp((int)(progress * frames.Length), 0, frames.Length - 1);
            return frames[index];
        }

        private static Sprite SampleLoop(Sprite[] frames, float cycles)
        {
            return SampleSequence(frames, Mathf.Repeat(cycles, 1f));
        }

        public void Release()
        {
            foreach (var row in new[] { _idle, _run, _attack, _hit })
            {
                foreach (Sprite frame in row)
                {
                    if (Application.isPlaying) Object.Destroy(frame);
                    else Object.DestroyImmediate(frame);
                }
            }
        }
    }
}
