using UnityEngine;
using Hotshot.Cargo;

namespace Hotshot.Claimants
{
    /// <summary>Where the busy hands go: picking at the straps, grabbing hold of everything, or carrying.</summary>
    public sealed class ClaimantCargoHands
    {
        // Places on the cargo, one per arm, as fractions of its size. +x is the side it climbs up.
        private static readonly Vector3[] Places =
        {
            new(0.5f, 0.4f, 0.35f), new(0.5f, 0.4f, -0.35f), new(0f, 0.5f, 0.5f),
            new(0f, 0.5f, -0.5f), new(-0.5f, 0.3f, 0f), new(0.5f, -0.2f, 0.5f),
        };

        public void Move(int index, ClaimantArm arm, CargoLoad cargo, ClaimantMood mood)
        {
            Vector3 place = Places[index % Places.Length];
            switch (mood)
            {
                case ClaimantMood.Drawn:
                    // Small, separate, fiddling movements: each hand keeps its own time.
                    float time = Time.time * (2.6f + index * 0.7f) + index * 2f;
                    Vector3 fiddle = new(
                        0.09f * Mathf.Sin(time),
                        0.2f * Mathf.Max(0f, Mathf.Sin(time * 1.3f)),
                        0.14f * Mathf.Sin(time * 0.5f));
                    arm.ReachFor(cargo.PointOn(place + fiddle), 9f);
                    break;

                case ClaimantMood.Desperate:
                    arm.ReachFor(cargo.PointOn(place), 30f);
                    break;

                case ClaimantMood.Carrying:
                    arm.ReachFor(cargo.PointOn(new Vector3(index % 2 == 0 ? -0.5f : 0.5f, 0f, 0f)), 45f);
                    break;
            }
        }
    }
}