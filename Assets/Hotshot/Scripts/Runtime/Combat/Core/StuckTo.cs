using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Combat
{
    /// <summary>
    /// A place on something, or in the world, that can be sent: each machine finds it on its own copy of that thing, so what's stuck
    /// there rides along without being synced itself (a sticky charge, a Longinus spear). On a body it's on the part that was
    /// hit: a hitbox, or one Rigidbody of a jointed prop, whose root stays behind.
    /// </summary>
    public struct StuckTo : INetworkSerializable, IEquatable<StuckTo>
    {
        private enum Kind : byte { World, Body, Hitbox, Limb }

        private static readonly List<Rigidbody> Limbs = new();

        private Kind _on;
        private NetworkObjectReference _body;
        private byte _part;       // which hitbox or limb
        private Vector3 _place;   // on that part, or in the world
        private Vector3 _way;     // the same

        public bool OnBody => _on != Kind.World;

        /// <summary>What it's on, or "the ground".</summary>
        public string Name => OnBody && _body.TryGet(out NetworkObject body) && body != null ? body.name : "the ground";

        /// <param name="way">Which way it faces (length 1), and turns with the part.</param>
        public static StuckTo InWorld(Vector3 at, Vector3 way) => new() { _place = at, _way = way };

        /// <summary>SERVER: on what was hit, or in the world if that isn't something that moves.</summary>
        public static StuckTo To(Collider hit, Vector3 at, Vector3 way)
        {
            StuckTo stuck = InWorld(at, way);
            if (hit == null) return stuck;

            NetworkObject body = null;
            Transform on = null;
            Component thing = WorldBodies.Of(hit) as Component;
            if (!hit.TryGetComponent(out Hitbox hitbox) && thing != null && !hit.transform.IsChildOf(thing.transform) &&
                thing.TryGetComponent(out Health health)) hitbox = health.NearestHitbox(at);   // a character's physics bone, which only the server has
            if (hitbox != null && hitbox.Owner != null && hitbox.Index <= byte.MaxValue)
            {
                body = hitbox.Owner.NetworkObject;
                on = hitbox.transform;
                stuck._on = Kind.Hitbox;
                stuck._part = (byte)hitbox.Index;
            }
            else if (thing != null && thing.TryGetComponent(out body))
            {
                on = body.transform;
                stuck._on = Kind.Body;
                Rigidbody limb = hit.attachedRigidbody;
                if (limb != null && limb.transform != on)
                {
                    body.GetComponentsInChildren(true, Limbs);
                    int index = Limbs.IndexOf(limb);
                    if (index >= 0 && index <= byte.MaxValue)
                    {
                        on = limb.transform;
                        stuck._on = Kind.Limb;
                        stuck._part = (byte)index;
                    }
                }
            }
            if (on == null || body == null || !body.IsSpawned) return InWorld(at, way);

            stuck._body = body;
            stuck._place = on.InverseTransformPoint(at);
            stuck._way = on.InverseTransformDirection(way);
            return stuck;
        }

        /// <summary>Every machine: where that is now. False: what it was on is gone (or not here yet).</summary>
        public bool TryPlace(out Vector3 at, out Vector3 way)
        {
            at = _place;
            way = _way;
            if (!OnBody) return true;
            Transform on = Part();
            if (on == null) return false;
            at = on.TransformPoint(_place);
            way = on.TransformDirection(_way);
            return true;
        }

        public bool SameBody(in StuckTo other) => OnBody && other.OnBody && _body.Equals(other._body);

        private Transform Part()
        {
            if (!_body.TryGet(out NetworkObject body) || body == null) return null;
            if (body.TryGetComponent(out Elements elements) && elements.IsGone) return null;   // exploded: hidden, not despawned yet
            switch (_on)
            {
                case Kind.Hitbox:
                    return body.TryGetComponent(out Health health) && health.TryGetHitbox(_part, out Hitbox part) &&
                           part.gameObject.activeInHierarchy ? part.transform : null;   // off: a tentacle that was cut
                case Kind.Limb:
                    body.GetComponentsInChildren(true, Limbs);
                    return _part < Limbs.Count ? Limbs[_part].transform : null;
                default:
                    return body.transform;
            }
        }

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref _on);
            if (OnBody)
            {
                s.SerializeValue(ref _body);
                s.SerializeValue(ref _part);
                s.SerializeValue(ref _place);
            }
            else NetPosition.Serialize(s, ref _place);
            s.SerializeValue(ref _way);
        }

        public bool Equals(StuckTo other) => _on == other._on && _body.Equals(other._body) && _part == other._part &&
                                             _place == other._place && _way == other._way;
        public override bool Equals(object other) => other is StuckTo stuck && Equals(stuck);
        public override int GetHashCode() => HashCode.Combine(_on, _part, _place, _way);
    }
}
