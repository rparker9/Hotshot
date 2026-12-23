using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// How it looks, on every machine: wet things drip and shine, shocked ones have small arcs crawling over them (dark ones in havoc),
    /// burning ones are covered in flames (and steam as water puts them out), and
    /// lightning jumps between bodies. The server sends which bodies an arc went through; each machine draws it between its
    /// own copies of them.
    /// </summary>
    public sealed partial class Elements
    {
        /// <summary>An arc on the wire: where it came from, and the bodies it went through, in order (NetworkObjectIds).</summary>
        public struct ArcPath : INetworkSerializable
        {
            private const int MaxBodies = 16;

            public Vector3 From;
            public ulong[] Bodies;
            public bool JumpsOnly;   // a stream's: its gun shows the first part itself, and the jumps stay on (ArcLink)

            public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
            {
                NetPosition.Serialize(s, ref From);
                s.SerializeValue(ref JumpsOnly);
                byte count = s.IsWriter ? (byte)Mathf.Min(Bodies.Length, MaxBodies) : (byte)0;
                s.SerializeValue(ref count);
                if (s.IsReader) Bodies = new ulong[Mathf.Min(count, MaxBodies)];
                for (int i = 0; i < Bodies.Length && i < MaxBodies; i++) s.SerializeValue(ref Bodies[i]);
            }
        }

        private const float ArcTime = 0.2f, CrawlTime = 0.09f;   // s
        private const float ArcWidth = 0.09f, CrawlWidth = 0.035f;   // m
        private const float LinkWrithe = 0.07f;   // share of a steady jump's length
        private const float ZapLife = 3f;

        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");

        /// <summary>A renderer that can shine, and how smooth it is dry.</summary>
        private struct Shiny
        {
            public Renderer Renderer;
            public float Dry;
        }

        private readonly List<Shiny> _shiny = new();
        private MaterialPropertyBlock _block;
        private ParticleSystem _drips;
        private float _soaked, _dripDue, _crawlDue;   // soaked: 0 dry to 1, eased

        /// <summary>SERVER: show an arc from a point through these bodies, in order, on every machine. Called on the first.</summary>
        /// <param name="jumpsOnly">One moment of a stream: the bolt to the first body is shown already (by the gun), and the
        /// jumps are steady streams, kept on by calling this again, not flashes.</param>
        public void ServerShowArc(Vector3 from, IReadOnlyList<Elements> bodies, bool jumpsOnly = false)
        {
            if (!RequireServer() || (jumpsOnly && bodies.Count < 2)) return;
            var ids = new ulong[bodies.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = bodies[i].NetworkObjectId;
            ArcClientsRpc(new ArcPath { From = from, Bodies = ids, JumpsOnly = jumpsOnly });
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void ArcClientsRpc(ArcPath path)
        {
            Vector3 from = path.From;
            Elements last = null;
            foreach (ulong id in path.Bodies)
            {
                if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(id, out NetworkObject other) ||
                    !other.TryGetComponent(out Elements next) || !next.enabled) continue;   // gone since
                if (last == null && path.JumpsOnly)
                {
                    last = next;
                    continue;
                }
                if (last != null) from = last.Surface(next.Center);
                Vector3 to = next.Surface(from);
                if (path.JumpsOnly) ArcLink.Renew(settings.arc, last, next, ArcWidth, LinkWrithe);
                else ArcBolt.Play(settings.arc, from, to, ArcWidth, ArcTime);
                if (settings.zap != null)
                    FxPool.Play(settings.zap, to, Quaternion.LookRotation(from == to ? Vector3.up : from - to), life: ZapLife);
                last = next;
            }
        }

        private void Update()
        {
            if (!IsSpawned || (_blown && _hot <= 0f)) return;
            if (IsWet || _soaked > 0f) ShowWet();
            if (IsShocked) Crawl(settings.arc, settings.crawlsPerSecond, ref _crawlDue);
            if (IsInHavoc) ShowHavoc();
            if (IsBurning || _blaze > 0f) ShowBurning();
            if (Glow > 0f || _hot > 0f) ShowSuperheat();
        }

        private Flames _flames;
        private System.Func<Vector3> _somewhere;
        private float _blaze, _size;   // blaze: 0 out to 1, eased

        private void ShowBurning()
        {
            if (settings.burning == null) return;   // ElementSettings' OnValidate says so
            if (_blaze <= 0f) _size = Size();
            _blaze = Mathf.MoveTowards(_blaze, IsBurning ? 1f : 0f, Time.deltaTime / (IsBurning ? 0.25f : 0.5f));
            if (_flames == null)
            {
                _flames = Instantiate(settings.burning, transform, false);
                _somewhere = Somewhere;
            }
            _flames.Burn(_blaze, _size, _somewhere);
            _flames.Glow(Center + Vector3.up * 0.5f, _blaze);
        }

        /// <summary>Every machine. Water or ice put it out: a puff of steam. It thawed: a burst of shards.</summary>
        private void OnStateChanged(byte before, byte now)
        {
            bool doused = ((State)before & State.Burning) != 0 && ((State)now & State.Burning) == 0 && ((State)now & (State.Wet | State.Frozen)) != 0;
            if (doused && enabled && settings.steam != null) FxPool.Play(settings.steam, Center, Quaternion.identity, life: ZapLife);
            bool thawed = ((State)before & State.Frozen) != 0 && ((State)now & State.Frozen) == 0;
            if (thawed && enabled && _body.IcedParts == null) FxPool.Play(settings.thaw, Center, Quaternion.identity, life: ZapLife);
        }

        /// <summary>Small arcs all over it.</summary>
        private void Crawl(ArcBolt arc, float perSecond, ref float due)
        {
            due = Mathf.Min(due + perSecond * Time.deltaTime, 3f);
            for (; due >= 1f; due -= 1f)
            {
                Vector3 from = Somewhere();
                Vector3 to = Surface(from + Random.onUnitSphere * 0.6f);
                ArcBolt.Play(arc, from, to, CrawlWidth, CrawlTime);
            }
        }

        /// <summary>A random spot on its surface.</summary>
        private Vector3 Somewhere()
        {
            List<Collider> shape = Shape();
            if (shape.Count == 0) return Center;
            Collider part = shape[Random.Range(0, shape.Count)];
            if (!Usable(part)) return Center;
            Bounds bounds = part.bounds;
            return part.ClosestPoint(bounds.center + Random.onUnitSphere * (bounds.extents.magnitude + 0.1f));
        }

        private void ShowWet()
        {
            float before = _soaked;
            if (before <= 0f) FindShiny();
            _soaked = Mathf.MoveTowards(_soaked, IsWet ? 1f : 0f, Time.deltaTime / (IsWet ? 0.3f : 2f));
            if (_soaked != before) Shine();

            if (settings.dripMaterial == null) return;   // the builder and OnValidate say so
            if (_drips == null) _drips = FieldParticles.Make(transform, "Drips", settings.dripMaterial, gravity: 1f);
            _dripDue = Mathf.Min(_dripDue + settings.dripsPerSecond * _soaked * Time.deltaTime, 3f);
            for (; _dripDue >= 1f; _dripDue -= 1f)
                FieldParticles.Emit(_drips, Somewhere(), Vector3.down * 0.3f, Random.Range(0.35f, 0.6f), Random.Range(0.025f, 0.05f));
        }

        /// <summary>
        /// Its renderers whose materials all have one Smoothness (a property block sets them all alike). The vehicle's paint
        /// and others without one only drip.
        /// </summary>
        private void FindShiny()
        {
            _shiny.Clear();
            foreach (Renderer shown in GetComponentsInChildren<Renderer>())
            {
                if (shown is not (MeshRenderer or SkinnedMeshRenderer) || shown.GetComponentInParent<IWorldBody>() != _body) continue;
                float dry = -1f;
                bool alike = true;
                foreach (Material material in shown.sharedMaterials)
                {
                    float smooth = material != null && material.HasFloat(SmoothnessId) ? material.GetFloat(SmoothnessId) : -1f;
                    if (smooth < 0f || (dry >= 0f && !Mathf.Approximately(dry, smooth))) alike = false;
                    dry = smooth;
                }
                if (alike && dry >= 0f) _shiny.Add(new Shiny { Renderer = shown, Dry = dry });
            }
        }

        private void Shine()
        {
            _block ??= new MaterialPropertyBlock();
            foreach (Shiny shiny in _shiny)
            {
                if (shiny.Renderer == null) continue;
                shiny.Renderer.GetPropertyBlock(_block);   // keep what others set (dents, holes)
                _block.SetFloat(SmoothnessId, Mathf.Lerp(shiny.Dry, Mathf.Max(shiny.Dry, settings.wetSmoothness), _soaked));
                shiny.Renderer.SetPropertyBlock(_block);
            }
        }
    }
}
