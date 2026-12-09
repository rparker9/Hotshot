using System.Collections.Generic;
using UnityEngine;

namespace Hotshot.Claimants
{
    /// <summary>
    /// Finds places to hold on a vehicle: the nearest point on any of its box colliders. Worked out from the
    /// boxes' transforms instead of physics queries, because physics can be a step behind the truck you see.
    /// </summary>
    public sealed class ClaimantGrips
    {
        private const float HandSpacing = 0.35f;   // m: hands closer than this count as crowded

        private readonly Transform _vehicle;
        private readonly List<BoxCollider> _boxes = new();

        /// <summary>The box around the whole vehicle, in its space.</summary>
        public Bounds Bounds { get; private set; }

        public ClaimantGrips(Transform vehicle)
        {
            _vehicle = vehicle;
            if (vehicle == null) return;   // ClaimantMotor reports it

            foreach (BoxCollider box in vehicle.GetComponentsInChildren<BoxCollider>())
                if (!box.isTrigger) _boxes.Add(box);
            if (_boxes.Count == 0)
                Debug.LogError($"[ClaimantGrips] '{vehicle.name}' has no box colliders, so there's nothing to hold.", vehicle);
            MeasureBounds();
        }

        private void MeasureBounds()
        {
            for (int b = 0; b < _boxes.Count; b++)
            {
                BoxCollider box = _boxes[b];
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = new((c & 1) == 0 ? -0.5f : 0.5f, (c & 2) == 0 ? -0.5f : 0.5f, (c & 4) == 0 ? -0.5f : 0.5f);
                    Vector3 world = box.transform.TransformPoint(box.center + Vector3.Scale(corner, box.size));
                    Vector3 point = _vehicle.InverseTransformPoint(world);
                    Bounds bounds = b == 0 && c == 0 ? new Bounds(point, Vector3.zero) : Bounds;
                    bounds.Encapsulate(point);
                    Bounds = bounds;
                }
            }
        }

        /// <summary>The best grip near a point. Everything is in the vehicle's space.</summary>
        public Vector3 Find(Vector3 near, List<Vector3> taken)
        {
            Vector3 best = near;
            float bestCost = float.MaxValue;
            foreach (BoxCollider box in _boxes)
            {
                Vector3 grip = _vehicle.InverseTransformPoint(OnSurface(box, _vehicle.TransformPoint(near), out _));
                float cost = Vector3.Distance(grip, near);
                foreach (Vector3 other in taken)
                    if (Vector3.Distance(grip, other) < HandSpacing) cost += 1f;

                if (cost >= bestCost) continue;
                bestCost = cost;
                best = grip;
            }
            return best;
        }

        /// <summary>The nearest point on the vehicle's surface. Everything is in the vehicle's space.</summary>
        public Vector3 Nearest(Vector3 point)
        {
            Nearest(point, out Vector3 surface);
            return surface;
        }

        /// <summary>
        /// Moves a point so it's between these distances from the vehicle: out of it, round it, and not floating
        /// off into the air. In the vehicle's space.
        /// </summary>
        public Vector3 KeepNear(Vector3 point, float closest, float furthest)
        {
            if (_boxes.Count == 0) return point;

            // More than once: pushed out of one box, it can end up too close to the next.
            for (int i = 0; i < 3; i++)
            {
                float distance = Nearest(point, out Vector3 surface);
                if (distance >= closest && distance <= furthest) break;

                Vector3 away = (point - surface) * Mathf.Sign(distance);   // inside, the surface is the way out
                if (away.sqrMagnitude < 1e-6f) away = Vector3.up;
                point = surface + away.normalized * (distance < closest ? closest : furthest);
            }
            return point;
        }

        /// <summary>Distance to the surface, negative inside.</summary>
        private float Nearest(Vector3 point, out Vector3 surface)
        {
            surface = point;
            float best = float.MaxValue;
            Vector3 world = _vehicle.TransformPoint(point);
            foreach (BoxCollider box in _boxes)
            {
                Vector3 candidate = _vehicle.InverseTransformPoint(OnSurface(box, world, out bool inside));
                float distance = Vector3.Distance(candidate, point) * (inside ? -1f : 1f);
                if (distance >= best) continue;
                best = distance;
                surface = candidate;
            }
            return best;
        }

        /// <summary>The nearest point on a box's surface (world).</summary>
        private static Vector3 OnSurface(BoxCollider box, Vector3 world, out bool inside)
        {
            Vector3 local = box.transform.InverseTransformPoint(world) - box.center;
            Vector3 half = box.size * 0.5f;
            Vector3 point = Vector3.Max(-half, Vector3.Min(half, local));

            inside = point == local;
            if (inside)   // out through the nearest face
            {
                int axis = 0;
                for (int i = 1; i < 3; i++)
                    if (half[i] - Mathf.Abs(local[i]) < half[axis] - Mathf.Abs(local[axis])) axis = i;
                point[axis] = local[axis] < 0f ? -half[axis] : half[axis];
            }
            return box.transform.TransformPoint(box.center + point);
        }
    }
}