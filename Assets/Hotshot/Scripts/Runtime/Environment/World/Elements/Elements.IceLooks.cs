using System.Collections.Generic;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// How ice looks, on every machine: a frosty shell over everything it's made of (a copy of each renderer, drawn with
    /// Hotshot/Frost), long icicles all pointing the way the freezing wind blew, cold mist sinking off it, and a burst of shards as it thaws.
    /// A vehicle: the shell and the mist, on its tyres only.
    /// </summary>
    public sealed partial class Elements
    {
        private const float FrostIn = 0.35f, FrostOut = 0.35f;   // s
        private const float IcicleScatter = 0.12f;   // how far each strays from the wind (0.12 = about 7 degrees)
        private const float IcicleDroop = 0.12f;     // how far the wind's way is pulled down by their weight
        private const float DeepestRoot = 0.12f;     // m: the most of one that's buried in the body

        private static readonly int AmountId = Shader.PropertyToID("_Amount");
        private static readonly int UseUvId = Shader.PropertyToID("_UseUV");

        /// <summary>A renderer of ours, and the copy of it drawn over it (frost, or superheat's glow).</summary>
        private struct Shell
        {
            public Renderer Under, Over;
        }

        /// <summary>One icicle, held at this place on one of our colliders.</summary>
        private struct Icicle
        {
            public Collider On;
            public Vector3 Root;
            public Quaternion Turn;
            public float Length, Thickness, Late;   // m; late: 0..1, how far behind the first it grows
        }

        private readonly List<Shell> _shells = new();
        private readonly List<Icicle> _icicles = new();
        private Matrix4x4[] _drawn = new Matrix4x4[0];
        private ParticleSystem _mist;
        private MaterialPropertyBlock _frostBlock;
        private float _frost, _mistDue;   // frost: 0 none to 1, eased

        /// <summary>After everything has moved (see DefaultExecutionOrder on the class): icicles are drawn where the body is now.</summary>
        private void LateUpdate()
        {
            if (!IsSpawned || (!IsFrozen && _frost <= 0f)) return;
            if (_frost <= 0f) GrowIce();
            _frost = Mathf.MoveTowards(_frost, IsFrozen ? 1f : 0f, Time.deltaTime / (IsFrozen ? FrostIn : FrostOut));
            if (_frost <= 0f)
            {
                DropShells(_shells);
                _icicles.Clear();
                return;
            }
            ShowShells(_shells, _frost);
            if (!IsFrozen) return;   // the icicles went with the burst of shards
            ShowIcicles();
            ShowMist();
        }

        private void GrowIce()
        {
            DropShells(_shells);
            _icicles.Clear();
            IReadOnlyList<Transform> parts = _body.IcedParts;
            if (parts == null)
            {
                AddShells(transform, settings.frost, "Frost", _shells);
                AddIcicles();
                return;
            }
            foreach (Transform part in parts)
                if (part != null) AddShells(part, settings.frost, "Frost", _shells);
        }

        /// <summary>Copy every renderer of ours under this, drawn with one material (Hotshot/Frost, Hotshot/Superheat).</summary>
        private void AddShells(Transform under, Material look, string label, List<Shell> into)
        {
            if (look == null) return;   // ElementSettings' OnValidate says so
            foreach (Renderer shown in under.GetComponentsInChildren<Renderer>())
            {
                if (shown.GetComponentInParent<IWorldBody>() != _body) continue;   // someone riding in it
                if (IsShell(shown)) continue;
                Mesh mesh = shown switch
                {
                    SkinnedMeshRenderer s => s.sharedMesh,
                    MeshRenderer when shown.TryGetComponent(out MeshFilter filter) => filter.sharedMesh,
                    _ => null,
                };
                if (mesh == null) continue;

                var holder = new GameObject(label) { layer = shown.gameObject.layer };
                holder.transform.SetParent(shown.transform, false);
                Renderer over;
                if (shown is SkinnedMeshRenderer skin)
                {
                    var copy = holder.AddComponent<SkinnedMeshRenderer>();
                    copy.sharedMesh = mesh;
                    copy.bones = skin.bones;
                    copy.rootBone = skin.rootBone;
                    copy.localBounds = skin.localBounds;
                    copy.updateWhenOffscreen = skin.updateWhenOffscreen;
                    over = copy;
                }
                else
                {
                    holder.AddComponent<MeshFilter>().sharedMesh = mesh;
                    over = holder.AddComponent<MeshRenderer>();
                }
                var materials = new Material[mesh.subMeshCount];
                for (int i = 0; i < materials.Length; i++) materials[i] = look;
                over.sharedMaterials = materials;
                over.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                into.Add(new Shell { Under = shown, Over = over });
            }
        }

        private bool IsShell(Renderer shown)
        {
            foreach (Shell shell in _shells) if (shell.Over == shown) return true;
            foreach (Shell shell in _hotShells) if (shell.Over == shown) return true;
            return false;
        }

        private static void DropShells(List<Shell> shells)
        {
            foreach (Shell shell in shells)
                if (shell.Over != null) Destroy(shell.Over.gameObject);
            shells.Clear();
        }

        private void ShowShells(List<Shell> shells, float amount)
        {
            _frostBlock ??= new MaterialPropertyBlock();
            foreach (Shell shell in shells)
            {
                if (shell.Under == null || shell.Over == null) continue;
                // Hidden when what's under it is (your own body, seen from inside it).
                shell.Over.enabled = shell.Under.enabled && !shell.Under.forceRenderingOff &&
                                      shell.Under.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                shell.Over.gameObject.layer = shell.Under.gameObject.layer;
                _frostBlock.SetFloat(AmountId, amount);
                // A skinned mesh's points move with its pose, so the pattern goes by its UVs or it would swim.
                _frostBlock.SetFloat(UseUvId, shell.Under is SkinnedMeshRenderer ? 1f : 0f);
                shell.Over.SetPropertyBlock(_frostBlock);
            }
        }

        /// <summary>
        /// Rooted inside the body and coming out the way the wind went: on the side it blew towards and along the edges, none
        /// into the wind. The colliders are only roughly its shape, so each starts well under their surface: it always comes
        /// out of what's drawn, never out of the air beside it.
        /// </summary>
        private void AddIcicles()
        {
            if (settings.icicle == null || settings.ice == null || !settings.ice.enableInstancing) return;   // OnValidate says so
            Physics.SyncTransforms();   // the hitboxes where the pose has them now, not at the last physics step
            List<Collider> shape = Shape();
            float all = 0f;
            foreach (Collider part in shape)
                if (Usable(part)) all += Room(part);
            if (all <= 0f) return;

            Vector3 wind = _wind.Value.sqrMagnitude > 0.01f ? _wind.Value.normalized : Vector3.down;   // nothing blew: they hang
            wind = (wind + Vector3.down * IcicleDroop).normalized;
            float size = Size();
            float count = settings.icicles * Mathf.Clamp(size, 0.5f, 2.5f), scale = Mathf.Clamp(size, 0.6f, 1.6f);
            foreach (Collider part in shape)
            {
                if (!Usable(part)) continue;
                float share = count * Room(part) / all;   // big parts get more
                int here = Mathf.FloorToInt(share) + (Random.value < share % 1f ? 1 : 0);
                for (int i = 0; i < here; i++)
                {
                    Vector3 way = (wind + Random.insideUnitSphere * IcicleScatter).normalized;
                    if (!ComesOut(part, way, out Vector3 root, out float buried)) continue;
                    Rigidbody body = part.attachedRigidbody;
                    if (body != null)   // between steps an interpolated body is drawn away from its physics
                    {
                        Quaternion turned = body.transform.rotation * Quaternion.Inverse(body.rotation);
                        root = body.transform.position + turned * (root - body.position);
                        way = turned * way;
                    }
                    float reach = Random.value;
                    float length = Mathf.Lerp(settings.icicleLength.x, settings.icicleLength.y, reach * reach) * scale;   // a few long ones
                    _icicles.Add(new Icicle
                    {
                        On = part,
                        Root = part.transform.InverseTransformPoint(root),
                        Turn = Quaternion.Inverse(part.transform.rotation) *
                               (Quaternion.LookRotation(way) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f))),
                        Length = length + buried,
                        Thickness = (0.012f + length * 0.05f) * Random.Range(0.8f, 1.25f),
                        Late = Random.value,
                    });
                }
            }
        }

        /// <summary>How much of the body a part is, for sharing out the icicles: about its surface.</summary>
        private static float Room(Collider part)
        {
            Vector3 size = part.bounds.size;
            return size.x * size.y + size.y * size.z + size.z * size.x;
        }

        /// <summary>A random line through a part, along the wind: where an icicle on it starts, under the surface it leaves by.</summary>
        private static bool ComesOut(Collider part, Vector3 way, out Vector3 root, out float buried)
        {
            Bounds bounds = part.bounds;
            float far = bounds.extents.magnitude + 0.1f;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                Vector3 aside = Vector3.ProjectOnPlane(Random.insideUnitSphere * far, way);
                var back = new Ray(bounds.center + aside + way * far, -way);   // from downwind, back at it
                if (!part.Raycast(back, out RaycastHit leaves, far * 2f)) continue;
                var on = new Ray(bounds.center + aside - way * far, way);
                float thick = part.Raycast(on, out RaycastHit enters, far * 2f) ? Vector3.Distance(enters.point, leaves.point) : 0f;
                if (thick < 0.03f) continue;   // only grazes it: what's drawn may not reach out here
                buried = Mathf.Min(thick * 0.6f, DeepestRoot);
                root = leaves.point - way * buried;
                return true;
            }
            root = default;
            buried = 0f;
            return false;
        }

        private void ShowIcicles()
        {
            if (_icicles.Count == 0) return;
            if (_drawn.Length < _icicles.Count) _drawn = new Matrix4x4[_icicles.Count];
            int count = 0;
            foreach (Icicle icicle in _icicles)
            {
                if (!Usable(icicle.On)) continue;   // a tentacle shot off
                float grown = Mathf.Clamp01(_frost * 1.6f - icicle.Late * 0.6f);
                if (grown <= 0f) continue;
                Transform on = icicle.On.transform;
                float thickness = icicle.Thickness * Mathf.Sqrt(grown);
                _drawn[count++] = Matrix4x4.TRS(on.TransformPoint(icicle.Root), on.rotation * icicle.Turn,
                                                new Vector3(thickness, thickness, icicle.Length * grown));
            }
            if (count == 0) return;
            var drawn = new RenderParams(settings.ice)
            {
                layer = gameObject.layer,
                shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On,
                receiveShadows = true,
            };
            Graphics.RenderMeshInstanced(drawn, settings.icicle, 0, _drawn, count);
        }

        private void ShowMist()
        {
            if (settings.mist == null) return;   // OnValidate says so
            if (_mist == null) _mist = FieldParticles.Make(transform, "Cold mist", settings.mist, gravity: 0.03f);
            IReadOnlyList<Transform> parts = _body.IcedParts;
            _mistDue = Mathf.Min(_mistDue + settings.mistPerSecond * Time.deltaTime, 3f);
            for (; _mistDue >= 1f; _mistDue -= 1f)
            {
                Vector3 at;
                if (parts == null) at = Somewhere();
                else
                {
                    Transform part = parts.Count > 0 ? parts[Random.Range(0, parts.Count)] : null;
                    if (part == null) continue;
                    at = part.position;
                }
                Vector2 aside = Random.insideUnitCircle * 0.25f;
                FieldParticles.Emit(_mist, at, new Vector3(aside.x, -0.15f, aside.y), Random.Range(0.9f, 1.6f), Random.Range(0.3f, 0.6f));
            }
        }
    }
}
