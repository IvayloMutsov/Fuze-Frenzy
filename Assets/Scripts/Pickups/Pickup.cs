using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace FuseFrenzy
{
    /// <summary>
    /// One collectible. The SERVER detects who touches it, applies the effect and despawns it.
    /// Speed: anyone alive can take it.  Shield: NOT the bomb carrier, and not someone who already has one.
    /// </summary>
    public class Pickup : NetworkBehaviour
    {
        public static readonly List<Pickup> All = new List<Pickup>();

        public readonly NetworkVariable<PickupType> Type = new NetworkVariable<PickupType>(PickupType.Speed);

        /// <summary>Set by the spawner right after Instantiate and before Spawn().</summary>
        [System.NonSerialized] public PickupType InitialType;

        [SerializeField] SpriteRenderer spriteRenderer;
        [SerializeField] Sprite speedSprite;
        [SerializeField] Sprite shieldSprite;
        [SerializeField] float collectRadius = 0.6f;
        [SerializeField] float pulseAmount = 0.08f;

        Vector3 _baseScale;

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            if (spriteRenderer != null) _baseScale = spriteRenderer.transform.localScale;

            Type.OnValueChanged += OnTypeChanged;
            if (IsServer) Type.Value = InitialType;
            ApplySprite();
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            Type.OnValueChanged -= OnTypeChanged;
        }

        void OnTypeChanged(PickupType prev, PickupType curr) => ApplySprite();

        void ApplySprite()
        {
            if (spriteRenderer == null) return;
            spriteRenderer.sprite = Type.Value == PickupType.Shield ? shieldSprite : speedSprite;
        }

        void Update()
        {
            if (spriteRenderer == null) return;
            float pulse = 1f + Mathf.Sin(Time.time * 5f) * pulseAmount;
            spriteRenderer.transform.localScale = _baseScale * pulse;
        }

        void FixedUpdate()
        {
            if (!IsServer || !IsSpawned) return;

            var gm = GameManager.Instance;
            if (gm == null || gm.State.Value != MatchState.Playing) return;

            foreach (var hit in Physics2D.OverlapCircleAll(transform.position, collectRadius))
            {
                var player = hit.GetComponentInParent<PlayerState>();
                if (player == null || !player.IsAlive.Value) continue;

                if (TryCollect(gm, player))
                {
                    CollectedRpc();
                    NetworkObject.Despawn();
                    return;
                }
            }
        }

        bool TryCollect(GameManager gm, PlayerState player)
        {
            if (!player.TryGetComponent(out PlayerAbilities abilities)) return false;

            switch (Type.Value)
            {
                case PickupType.Speed:
                    abilities.ServerApplySpeed();
                    return true;

                case PickupType.Shield:
                    if (gm.IsCarrier(player)) return false;       // bomb carrier can't take a shield
                    if (player.HasShield.Value) return false;     // already shielded
                    abilities.ServerGrantShield();
                    return true;
            }
            return false;
        }

        [Rpc(SendTo.ClientsAndHost)]
        void CollectedRpc() { AudioManager.Instance?.PlayPickup(); }
    }
}
