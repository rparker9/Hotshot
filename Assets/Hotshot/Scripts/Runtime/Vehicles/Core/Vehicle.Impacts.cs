using System;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Vehicles
{
    /// <summary>
    /// SERVER: what the body touches, turned into hits (Impacted) and scrapes (Scraped).
    ///
    /// Against scenery, each contact point is measured on its own: how fast that corner of the body was moving just
    /// before the physics step, spin included, into the surface (a hit) and along it (a scrape). So a roll hits with
    /// the speed of the corner that lands, and a truck that rolls from one corner to the next keeps hitting, though
    /// Unity only reports the first touch as a new collision.
    ///
    /// Against things that move, only the first touch counts, by how fast the two met: a crate riding in the bed turns
    /// with the truck, and isn't hitting it.
    /// </summary>
    public sealed partial class Vehicle
    {
        /// <summary>SERVER: every physics step, for each thing of the scenery the body is sliding along.</summary>
        public event Action<VehicleScrapeContact> Scraped;

        /// <summary>Contacts closing at least this share of the hardest one's speed are part of the same hit.</summary>
        private const float SameHitShare = 0.5f;

        /// <summary>
        /// While already touching, a hit must also stop the body this much (share of its mass × the closing speed).
        /// Sliding over the seams of a mesh gives contacts that face the wrong way but don't stop anything.
        /// </summary>
        private const float RealHitShare = 0.1f;

        /// <summary>Contacts further apart than this (m) aren't touching yet.</summary>
        private const float TouchingDistance = 0.01f;

        private readonly ContactPoint[] _contacts = new ContactPoint[16];
        private readonly float[] _closing = new float[16];
        private Vector3 _velocityBefore, _spinBefore;   // just before this physics step: collisions report afterwards

        /// <summary>End of FixedUpdate: how it moves going into the physics step.</summary>
        private void RememberMotion()
        {
            _velocityBefore = _rb.linearVelocity;
            _spinBefore = _rb.angularVelocity;
        }

        private void OnCollisionEnter(Collision collision) => ReadCollision(collision, firstTouch: true);
        private void OnCollisionStay(Collision collision) => ReadCollision(collision, firstTouch: false);

        private void ReadCollision(Collision collision, bool firstTouch)
        {
            if (!IsSpawned || !IsServer) return;

            bool scenery = collision.rigidbody == null;
            if (!scenery && !firstTouch) return;

            int count = collision.GetContacts(_contacts);
            if (count == 0) return;

            // Into the body, and how fast each point closes on the surface.
            Vector3 center = _rb.worldCenterOfMass;
            Vector3 met = collision.relativeVelocity;
            int hardest = 0;
            for (int i = 0; i < count; i++)
            {
                Vector3 inward = Inward(_contacts[i], center);
                _closing[i] = scenery
                    ? -Vector3.Dot(VelocityBefore(_contacts[i].point, center), inward)
                    : Mathf.Abs(Vector3.Dot(met, inward));
                if (_closing[i] > _closing[hardest]) hardest = i;
            }

            float closing = Mathf.Max(0f, _closing[hardest]);
            Vector3 normal = Inward(_contacts[hardest], center);
            Vector3 velocity = scenery ? VelocityBefore(_contacts[hardest].point, center) : met;

            // A hit. The first touch counts by its whole speed (a fast graze is heard); later ones by how hard they land.
            bool hit = firstTouch
                ? velocity.magnitude >= impactSpeedThreshold
                : closing >= impactSpeedThreshold && collision.impulse.magnitude >= RealHitShare * _rb.mass * closing;
            if (hit && Damage != null && Damage.ServerAbsorbed(closing)) hit = false;   // the nose is already taking this crash
            if (hit)
            {
                // Nothing closing (a pure graze): everything that touched.
                float sameHit = closing > 0f ? closing * SameHitShare : float.MinValue;
                Spread(count, sameHit, float.MaxValue, out Vector3 point, out Vector3 halfSize);
                ServerRaiseImpact(new VehicleImpact
                {
                    Point = point,
                    HalfSize = halfSize,
                    Normal = normal,
                    Speed = velocity.magnitude,
                    Impulse = collision.impulse.magnitude,
                    ClosingSpeed = closing,
                    Other = collision.collider,
                    OtherBody = collision.rigidbody
                });
            }

            if (scenery && Scraped != null && Spread(count, float.MinValue, TouchingDistance, out Vector3 at, out Vector3 size))
                Scraped(new VehicleScrapeContact
                {
                    Point = at,
                    HalfSize = size,
                    Normal = normal,
                    Slide = Vector3.ProjectOnPlane(VelocityBefore(at, center), normal),
                    Other = collision.collider,
                });
        }

        /// <summary>SERVER: a hit, from a contact or from the crumple zone (VehicleDamage.Crumple.cs).</summary>
        internal void ServerRaiseImpact(in VehicleImpact impact)
        {
            RecordImpactForDebug(impact);
            Impacted?.Invoke(impact);
            ImpactSeenClientsRpc(impact.Point, impact.Speed);
        }

        /// <summary>How fast a point of the body was moving just before the physics step (world, m/s).</summary>
        private Vector3 VelocityBefore(Vector3 point, Vector3 center) =>
            _velocityBefore + Vector3.Cross(_spinBefore, point - center);

        /// <summary>The contact's normal, pointing into the body.</summary>
        private static Vector3 Inward(in ContactPoint contact, Vector3 center) =>
            Vector3.Dot(contact.normal, center - contact.point) < 0f ? -contact.normal : contact.normal;

        /// <summary>
        /// The box (on the root's axes) around the contacts that qualify: its middle (world) and half its size (m).
        /// False if none do.
        /// </summary>
        private bool Spread(int count, float minClosing, float maxSeparation, out Vector3 middle, out Vector3 halfSize)
        {
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            bool any = false;
            for (int i = 0; i < count; i++)
            {
                if (_closing[i] < minClosing || _contacts[i].separation > maxSeparation) continue;
                Vector3 local = transform.InverseTransformPoint(_contacts[i].point);
                min = Vector3.Min(min, local);
                max = Vector3.Max(max, local);
                any = true;
            }
            middle = any ? transform.TransformPoint((min + max) * 0.5f) : Vector3.zero;
            halfSize = any ? (max - min) * 0.5f : Vector3.zero;
            return any;
        }

        /// <summary>Everyone hears and sees the hit. Unreliable: a lost one is just a missed sound.</summary>
        [Rpc(SendTo.Everyone, Delivery = RpcDelivery.Unreliable)]
        private void ImpactSeenClientsRpc(NetPosition point, float speed) => ImpactSeen?.Invoke(point, speed);
    }
}
