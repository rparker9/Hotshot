using UnityEngine;
using UnityEngine.Rendering;

namespace Hotshot.World
{
    /// <summary>
    /// Lightning that stays on: one unbroken, writhing line for as long as its owner draws it every frame (HeldArc, from a gun;
    /// ArcLink, between two bodies). Local, looks only. ArcBolt is the short one-off kind.
    /// Four lines (Hotshot/Plasma Streak): the main one drawn from both ends along the same path, so it's hot at both, and two
    /// thin ones that wander further and wrap around it. The path is a bend, plus a slow writhe that travels along it, plus
    /// sharp kinks that change many times a second.
    /// </summary>
    public sealed class ArcStream : MonoBehaviour
    {
        private const int MaxPoints = 72;
        private const float PointEvery = 0.3f;   // m
        private const float Rejag = 0.045f;      // s between sets of kinks
        private const float KinkShare = 0.03f, KinkMost = 0.1f;   // how far kinks stray: share of the length, and at most (m)
        private const float WritheMost = 0.8f;   // m
        private const float WritheEvery = 0.45f, WritheSpeed = 3.5f;   // waves per metre, waves per second
        private const float NearPin = 1.2f, FarPin = 0.8f;   // m over which the writhe dies away toward each end
        private const float ThinWidth = 0.4f, ThinWild = 1.9f;   // of the main line's

        private static readonly int FadeId = Shader.PropertyToID("_Fade");
        private static readonly int SeedId = Shader.PropertyToID("_Seed");
        private static readonly int NoiseAlongId = Shader.PropertyToID("_NoiseAlong");

        private readonly LineRenderer[] _lines = new LineRenderer[4];
        private readonly Vector3[] _main = new Vector3[MaxPoints], _path = new Vector3[MaxPoints], _reversed = new Vector3[MaxPoints];
        private readonly Vector2[][] _kinks = { new Vector2[MaxPoints], new Vector2[MaxPoints], new Vector2[MaxPoints] };
        private MaterialPropertyBlock _block;
        private int _count;
        private float _jagDue, _seed;

        /// <summary>A new one, drawn with this bolt's material. Null (with an error) if the bolt has none.</summary>
        public static ArcStream Make(ArcBolt looks, string label, Transform parent)
        {
            Material material = looks != null ? looks.Material : null;
            if (material == null)
            {
                Debug.LogError($"[ArcStream] {label}: no ArcBolt with a material on its lines, so its lightning is invisible. Assign Prefabs/FX_Arc.", looks);
                return null;
            }
            var stream = new GameObject(label).AddComponent<ArcStream>();
            stream.transform.SetParent(parent, false);
            stream._seed = Random.value * 100f;
            for (int i = 0; i < stream._lines.Length; i++)
            {
                var line = new GameObject($"Line {i + 1}").AddComponent<LineRenderer>();
                line.transform.SetParent(stream.transform, false);
                line.sharedMaterial = material;
                line.useWorldSpace = true;
                line.textureMode = LineTextureMode.Stretch;
                line.alignment = LineAlignment.View;
                line.shadowCastingMode = ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.enabled = false;
                stream._lines[i] = line;
            }
            return stream;
        }

        public void Hide()
        {
            foreach (LineRenderer line in _lines) line.enabled = false;
        }

        /// <summary>Draw it this frame. Call from LateUpdate, once both ends have moved.</summary>
        /// <param name="lean">Which way and how far it bends: from + lean is the point it's pulled toward on its way.</param>
        /// <param name="writhe">How far it wanders from its path, as a share of its length.</param>
        /// <param name="bright">0 to 1.</param>
        /// <param name="lands">The far end holds onto something. False = it's loose: it thrashes and frays out.</param>
        public void Draw(Vector3 from, Vector3 lean, Vector3 to, float width, float writhe, float bright, bool lands)
        {
            Vector3 along = to - from;
            float length = along.magnitude;
            if (length < 0.01f || bright <= 0f) { Hide(); return; }

            _count = Mathf.Clamp(Mathf.CeilToInt(length / PointEvery) + 1, 6, MaxPoints);
            if (Time.time >= _jagDue)
            {
                _jagDue = Time.time + Rejag;
                foreach (Vector2[] kinks in _kinks)
                    for (int i = 0; i < kinks.Length; i++) kinks[i] = Random.insideUnitCircle;
            }

            Trace(_main, 0, from, lean, to, length, writhe, lands);
            Set(0, _main, width, bright, length, backward: false);
            Set(1, _main, width, lands ? bright : bright * 0.35f, length, backward: true);
            Trace(_path, 1, from, lean, to, length, writhe * ThinWild, lands);
            Set(2, _path, width * ThinWidth, bright, length, backward: false);
            Trace(_path, 2, from, lean, to, length, writhe * ThinWild, lands);
            Set(3, _path, width * ThinWidth, bright, length, backward: true);
        }

        /// <summary>A random spot along the main line, and which way it runs there (length 1). For forks.</summary>
        public Vector3 Spot(out Vector3 way)
        {
            int i = _count > 2 ? Random.Range(1, _count - 1) : 0;
            way = _count > 2 ? (_main[i + 1] - _main[i]).normalized : Vector3.forward;
            return _main[i];
        }

        private void Trace(Vector3[] path, int which, Vector3 from, Vector3 lean, Vector3 to, float length, float writhe, bool lands)
        {
            Vector3 way = (to - from) / length;
            Vector3 side = Vector3.Cross(way, Mathf.Abs(way.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 up = Vector3.Cross(side, way);
            Vector3 pull = from + lean;
            float wander = Mathf.Min(length * writhe, WritheMost);
            float kink = Mathf.Min(length * KinkShare, KinkMost);
            float seed = _seed + which * 31.7f;
            float travel = Time.time % 1000f * WritheSpeed;

            for (int i = 0; i < _count; i++)
            {
                float t = i / (_count - 1f);
                float back = 1f - t;
                Vector3 point = from * (back * back) + pull * (2f * back * t) + to * (t * t);

                float hold = Mathf.SmoothStep(0f, 1f, t * length / NearPin);
                if (lands) hold *= Mathf.SmoothStep(0f, 1f, back * length / FarPin);
                float wave = t * length * WritheEvery - travel;   // it runs outward
                float x = (Mathf.PerlinNoise(wave, seed) - 0.5f) * 2f * wander + _kinks[which][i].x * kink;
                float y = (Mathf.PerlinNoise(wave, seed + 50f) - 0.5f) * 2f * wander + _kinks[which][i].y * kink;
                path[i] = point + (side * x + up * y) * hold;
            }
        }

        private void Set(int index, Vector3[] path, float width, float bright, float length, bool backward)
        {
            LineRenderer line = _lines[index];
            if (backward)
            {
                for (int i = 0; i < _count; i++) _reversed[i] = path[_count - 1 - i];
                path = _reversed;
            }
            line.enabled = true;
            line.positionCount = _count;
            line.SetPositions(path);
            line.widthMultiplier = width * Random.Range(0.85f, 1.1f);

            _block ??= new MaterialPropertyBlock();
            line.GetPropertyBlock(_block);
            _block.SetFloat(FadeId, bright * Random.Range(0.85f, 1f));
            _block.SetFloat(SeedId, _seed + index * 7.3f);
            _block.SetFloat(NoiseAlongId, Mathf.Max(6f, length * 2f));   // wisps the same size however long it is
            line.SetPropertyBlock(_block);
        }
    }
}
