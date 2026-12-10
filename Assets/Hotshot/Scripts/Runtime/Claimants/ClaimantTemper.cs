using System;
using System.Collections.Generic;
using UnityEngine;
using Hotshot.Characters;
using Hotshot.Core;

namespace Hotshot.Claimants
{
    /// <summary>
    /// How annoyed it is, and with whom. Shooting it annoys it, and so does standing next to it while it works.
    /// It forgets slowly. Past 1, it wants that person instead of the cargo. Who it goes after, and when it stops,
    /// is ClaimantMind's decision: this only keeps score. Server only, like the mind.
    /// </summary>
    [Serializable]
    public sealed class ClaimantTemper
    {
        private const float MostAnnoyed = 2f;
        private const float LookInterval = 1f;   // s between checks for people joining and leaving

        [Tooltip("How much damage from one person makes it go after them.")]
        [SerializeField, Min(1f)] private float annoyingDamage = 150f;
        [Tooltip("Standing closer to it than this annoys it, while it's on the truck.")]
        [Unit("m")][SerializeField, Min(0f)] private float tooClose = 2.5f;
        [Tooltip("How long someone can stand that close before it goes after them.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float tooLong = 8f;
        [Tooltip("How long it takes to forgive someone completely.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float forgiveTime = 40f;

        public sealed class Person
        {
            public CharacterRoot Who;
            public Vector3 Here;       // in the truck's space
            public bool OnTruck;
            public float Annoyance;    // 1 = enough to go after them

            /// <summary>Someone it could grab: around, on their feet, and not inside the cab.</summary>
            public bool CanBeGrabbed => Who != null && Who.IsSpawned && !Who.IsSeated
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
                    Annoy(person, damage / annoyingDamage);
        }

        /// <summary>Every frame: forgive everyone a little, and mind anyone standing too close.</summary>
        public void Tick(Vector3 here, bool working, float dt)
        {
            foreach (Person person in _people)
            {
                bool crowding = working && person.CanBeGrabbed && Vector3.Distance(person.Here, here) < tooClose;
                if (crowding) Annoy(person, dt / tooLong);
                else person.Annoyance = Mathf.Max(0f, person.Annoyance - dt / forgiveTime);
            }
        }

        private static void Annoy(Person person, float amount) =>
            person.Annoyance = Mathf.Min(MostAnnoyed, person.Annoyance + amount);
    }
}