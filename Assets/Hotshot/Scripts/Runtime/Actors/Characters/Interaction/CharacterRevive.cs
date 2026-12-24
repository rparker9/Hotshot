using UnityEngine;
using Hotshot.Interaction;

namespace Hotshot.Characters
{
    /// <summary>
    /// "Revive": a teammate holds Interact on a downed player to get them up (CharacterLife counts the time and
    /// decides). Shown only while this character is downed, never to themselves. The prompt sits on the body (the
    /// hips), wherever it lies. Letting go, looking away or walking off stops it.
    /// Put it on the Character prefab beside CharacterLife.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterLife))]
    public sealed class CharacterRevive : Interactable
    {
        private CharacterRoot _root;
        private CharacterLife _life;

        private void Awake()
        {
            _root = GetComponent<CharacterRoot>();
            _life = GetComponent<CharacterLife>();
        }

        protected override string DefaultVerb => "Revive";
        public override bool IsHeldUse => true;

        /// <summary>The hips, standing or down (the body as this machine shows it).</summary>
        public override Vector3 PromptPoint =>
            _root != null && _root.Ragdoll != null && _root.Ragdoll.Pelvis != null ? _root.Ragdoll.Pelvis.position : transform.position;

        public override bool CanInteractLocal(IInteractor interactor) =>
            IsSpawned && _life.IsDowned && interactor.NetworkObject != NetworkObject;

        public override bool ServerCanInteract(IInteractor interactor, ulong clientId)
        {
            if (!_life.IsDowned || interactor.NetworkObject == NetworkObject) return false;
            var reviver = interactor.NetworkObject.GetComponent<CharacterRoot>();
            return reviver != null && (reviver.Life == null || reviver.Life.IsAlive);
        }

        protected override void OnServerInteract(IInteractor interactor, ulong clientId, Vector3 point) =>
            _life.ServerStartRevive(interactor.NetworkObject.GetComponent<CharacterRoot>(), InteractRange);

        protected override void OnServerRelease(IInteractor interactor, ulong clientId)
        {
            var reviver = interactor.NetworkObject.GetComponent<CharacterRoot>();
            if (reviver != null) _life.ServerStopRevive(reviver);
        }
    }
}
