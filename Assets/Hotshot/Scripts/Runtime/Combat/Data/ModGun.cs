using System;
using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// The mod gun: the one gun everyone carries. Four families (Shotgun, Rifle, Minigun, Launcher), each a list of
    /// forms: form 0 is the family's base, unlocked from the start; the others are its mods, in the order they
    /// unlock. Every form is an ordinary WeaponDefinition, so firing, checking, poses and effects don't know about
    /// families at all.
    ///
    /// Each family has its own ammo pool, shared by all its forms (CharacterLoadout). No magazines, no reloading:
    /// every shot takes a round from the pool.
    /// Families and forms are synced as their positions in these lists, so every machine must have the same
    /// asset: never build it at runtime, and add new forms at the end of a family.
    /// </summary>
    [CreateAssetMenu(menuName = "Hotshot/Mod Gun")]
    public sealed class ModGun : ScriptableObject
    {
        /// <summary>Always four: one per number key.</summary>
        public const int FamilyCount = 4;

        /// <summary>Most forms one family can have (the unlocked forms are synced as one byte).</summary>
        public const int MaxForms = 8;

        [Serializable]
        public sealed class Family
        {
            [Tooltip("Shown on the HUD.")]
            public string name = "Family";
            [Tooltip("Most rounds this family's pool holds.")]
            [Min(0)] public int maxCarried = 60;
            [Tooltip("Rounds in the pool at spawn.")]
            [Min(0)] public int startCarried = 60;
            [Tooltip("Form 0 is the base, unlocked from the start. The rest are its mods, in the order they unlock.")]
            public WeaponDefinition[] forms = new WeaponDefinition[0];
        }

        [SerializeField] private Family[] families = new Family[FamilyCount];

        /// <summary>A family, or null if there's no such family.</summary>
        public Family Get(int family) =>
            families != null && family >= 0 && family < families.Length ? families[family] : null;

        /// <summary>How many forms a family has (its base and its mods).</summary>
        public int FormCount(int family) => Get(family)?.forms?.Length ?? 0;

        /// <summary>A family's form, or null.</summary>
        public WeaponDefinition Form(int family, int form)
        {
            Family f = Get(family);
            return f != null && f.forms != null && form >= 0 && form < f.forms.Length ? f.forms[form] : null;
        }

        /// <summary>Four families, each with at least one form and none missing. Logs what's wrong.</summary>
        public bool IsValid(UnityEngine.Object context)
        {
            bool ok = true;
            if (families == null || families.Length != FamilyCount)
            {
                Debug.LogError($"[ModGun] {name}: needs exactly {FamilyCount} families, has {families?.Length ?? 0}.", context);
                return false;
            }
            for (int f = 0; f < families.Length; f++)
            {
                Family family = families[f];
                int count = family?.forms?.Length ?? 0;
                if (count == 0 || count > MaxForms)
                {
                    Debug.LogError($"[ModGun] {name}: family {f + 1} has {count} forms; it needs 1 to {MaxForms}.", context);
                    ok = false;
                    continue;
                }
                for (int i = 0; i < count; i++)
                {
                    if (family.forms[i] != null) continue;
                    Debug.LogError($"[ModGun] {name}: family {f + 1} ('{family.name}') form {i} is empty.", context);
                    ok = false;
                }
            }
            return ok;
        }

        private void OnValidate()
        {
            if (families == null || families.Length != FamilyCount)
            {
                Debug.LogWarning($"[ModGun] {name}: needs exactly {FamilyCount} families.", this);
                return;
            }
            for (int f = 0; f < families.Length; f++)
            {
                Family family = families[f];
                if (family == null) continue;
                if (family.startCarried > family.maxCarried)
                    Debug.LogWarning($"[ModGun] {name}: '{family.name}' starts with more ammo than it can carry.", this);
                if (family.forms == null || family.forms.Length == 0)
                    Debug.LogWarning($"[ModGun] {name}: '{family.name}' has no forms.", this);
                else if (family.forms.Length > MaxForms)
                    Debug.LogWarning($"[ModGun] {name}: '{family.name}' has more than {MaxForms} forms.", this);
                else
                    for (int i = 0; i < family.forms.Length; i++)
                        if (family.forms[i] == null)
                            Debug.LogWarning($"[ModGun] {name}: '{family.name}' form {i} is empty.", this);
            }
        }
    }
}
