using UnityEngine;

namespace Hotshot.Combat
{
    /// <summary>
    /// The held gun's kick (CharacterWeaponPose, every body): each shot adds to a target that fades back to zero,
    /// and the current value eases toward the target (same easing as the camera recoil).
    /// Up = degrees the gun tips up (CharacterWeaponPose scales it and adds a push back).
    /// </summary>
    public sealed class WeaponKick
    {
        private float _target;
        private float _current;

        public float Up => _current;

        public void Add(WeaponDefinition def) => _target += def.kickUp;

        public void Update(WeaponDefinition def, float dt)
        {
            if (_target == 0f && _current == 0f) return;

            _target *= Mathf.Exp(-def.kickReturnSpeed * dt);
            _current = Mathf.Lerp(_current, _target, 1f - Mathf.Exp(-def.kickSnappiness * dt));

            if (Mathf.Abs(_target) < 1e-4f && Mathf.Abs(_current) < 1e-4f)
                _target = _current = 0f;
        }
    }
}
