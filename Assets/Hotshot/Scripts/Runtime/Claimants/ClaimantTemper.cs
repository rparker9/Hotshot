using System;
using System.Collections.Generic;
using UnityEngine;
using Hotshot.Characters;
using Hotshot.Core;
using Hotshot.Vehicles;

namespace Hotshot.Claimants
{
    /// <summary>
    /// How annoyed it is, and with whom. Shooting it annoys it, so does standing next to it while it works, and it
    /// blames the driver when it's thrown off.
    ///
    /// It keeps two scores for each person. Annoyance is temper: it fades, and urgency drowns it out. Blame is what
    /// it has learned: this person keeps costing it the cargo. Urgency doesn't touch that, because getting rid of
    /// them is how it gets the cargo. Past 1 between them, it goes after that person first.
    ///
    /// Who it goes after, and when it stops, is ClaimantMind's decision. Server only, like the mind.
    /// </summary>
    [Serializable]
    public sealed class ClaimantTemper
    {
        private const float MostAnnoyed = 2f;
        private const float ShotBlame = 0.25f;   // blame from being shot, next to the annoyance
        private const float LookInterval = 1f;   // s between checks for people joining and leaving

        [Tooltip("How much damage from one person makes it go after them.")]
        [SerializeField, Min(1f)] private float annoyingDamage = 150f;
        [Tooltip("Standing closer to it than this annoys it, while it's on the truck.")]
        [Unit("m")][SerializeField, Min(0f)] private float tooClose = 2.5f;
        [Tooltip("How long someone can stand that close before it goes after them.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float tooLong = 8f;
        [Tooltip("How much it blames the driver each time the truck throws it off. Over 1 = once is enough to come back for them.")]
        [SerializeField, Range(0f, 2f)] private float blamePerThrow = 1.25f;
        [Tooltip("How long it remembers who to blame.")]
        [Unit("s")][SerializeField, Min(1f)] private float rememberTime = 180f;
        [Tooltip("How long it takes to forgive someone completely.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float forgiveTime = 40f;

        public sealed class Person
        {
            public CharacterRoot Who;
            public Vector3 Here;       // in the truck's space
            public bool OnTruck;
            public bool InCab;         // in a seat of this truck...
            public Vector3 Door;       // ...and where that seat's door is, in the truck's space
            public float Annoyance;
            public float Blame;

            /// <summary>How much it wants to get them. 1 = enough to go after them. Urgency only drowns out the annoyance.</summary>
            public float Wanted(float urgency) => Annoyance * Mathf.InverseLerp(1f, 0.5f, urgency) + Blame;

            /// <summary>Got rid of them, or gave up on it.</summary>
            public void Forgive() => Annoyance = Blame = 0f;

            /// <summary>Someone it could grab: around, not already down, and not in some other vehicle.</summary>
            public bool CanBeGrabbed => Who != null && Who.IsSpawned && (!Who.IsSeated || InCab)
                                     && Who.Ragdoll != null && !Who.Ragdoll.IsDown;
        }

        private readonly List<Person> _people = new();
        private float _nextLook;

        public IReadOnlyList<Person> People => _people;

        /// <summary>LateUpdate, once everyone has moved: where each person is on or around the truck.</summary>
        public void Look(Transform vehicle, Bounds bounds)
        {
            if (Time.time >= _nextLook)
            {
                _nextLook = Time.time + LookInterval;
                _people.RemoveAll(person => person.Who == null || !person.Who.IsSpawned);
                foreach (CharacterRoot who in UnityEngine.Object.FindObjectsByType<CharacterRoot>())
                    if (who.IsSpawned && !_people.Exists(person => person.Who == who)) _people.Add(new Person { Who = who });
            }

            foreach (Person person in _people)
            {
                if (person.Who == null) continue;
                person.Here = vehicle.InverseTransformPoint(person.Who.transform.position);

                VehicleSeating seating = person.Who.SeatVehicle;
                VehicleSeat seat = seating != null && seating.transform == vehicle ? seating.GetSeat(person.Who.SeatIndex) : null;
                person.InCab = seat != null;
                if (seat != null) person.Door = vehicle.InverseTransformPoint(seat.ExitPoint.position);

                Vector3 off = person.Here - bounds.center;
                person.OnTruck = Mathf.Abs(off.x) < bounds.extents.x && Mathf.Abs(off.z) < bounds.extents.z
                              && person.Here.y > bounds.min.y;
            }
        }

        /// <summary>Someone's bullet did this much damage.</summary>
        public void Shot(Transform attacker, float damage)
        {
            foreach (Person person in _people)
                if (person.Who != null && person.Who.transform == attacker)
                {
                    Annoy(person, damage / annoyingDamage);
                    BlameOn(person, ShotBlame * damage / annoyingDamage);
                }
        }

        /// <summary>The truck threw it off: whoever is driving did that.</summary>
        public void ThrownOff()
        {
            foreach (Person person in _people)
                if (person.InCab && person.Who != null && person.Who.Riding != null && person.Who.Riding.IsDriving)
                    BlameOn(person, blamePerThrow);
        }

        /// <summary>Every frame: forgive everyone a little, and mind anyone standing too close.</summary>
        public void Tick(Vector3 here, bool working, float dt)
        {
            foreach (Person person in _people)
            {
                person.Blame = Mathf.Max(0f, person.Blame - dt / rememberTime);
                bool crowding = working && !person.InCab && person.CanBeGrabbed && Vector3.Distance(person.Here, here) < tooClose;
                if (crowding) Annoy(person, dt / tooLong);
                else person.Annoyance = Mathf.Max(0f, person.Annoyance - dt / forgiveTime);
            }
        }

        private static void Annoy(Person person, float amount) =>
            person.Annoyance = Mathf.Min(MostAnnoyed, person.Annoyance + amount);

        private static void BlameOn(Person person, float amount) =>
            person.Blame = Mathf.Min(MostAnnoyed, person.Blame + amount);
    }
}