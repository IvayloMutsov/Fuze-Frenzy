using System;
using Unity.Netcode;
using UnityEngine;

namespace FuseFrenzy
{
    /// <summary>
    /// Lives on the single in-scene "Bomb" NetworkObject. Tracks who holds the bomb (synced) and keeps the
    /// bomb sprite hovering over that player on every client. The bomb has no NetworkTransform on purpose:
    /// each client just follows the carrier locally.
    /// </summary>
    public class BombCarrier : NetworkBehaviour
    {
        public readonly NetworkVariable<bool> HasCarrier = new NetworkVariable<bool>(false);
        public readonly NetworkVariable<ulong> CarrierClientId = new NetworkVariable<ulong>(0);

        [SerializeField] SpriteRenderer bombRenderer;
        [SerializeField] Vector3 carryOffset = new Vector3(0f, 0.9f, 0f);

        public event Action CarrierChanged;

        public PlayerState Carrier => HasCarrier.Value ? PlayerState.FindByClientId(CarrierClientId.Value) : null;

        public override void OnNetworkSpawn()
        {
            HasCarrier.OnValueChanged += OnBoolChanged;
            CarrierClientId.OnValueChanged += OnIdChanged;
            if (bombRenderer != null) bombRenderer.enabled = false;
        }

        public override void OnNetworkDespawn()
        {
            HasCarrier.OnValueChanged -= OnBoolChanged;
            CarrierClientId.OnValueChanged -= OnIdChanged;
        }

        void OnBoolChanged(bool prev, bool curr) => CarrierChanged?.Invoke();
        void OnIdChanged(ulong prev, ulong curr) => CarrierChanged?.Invoke();

        void LateUpdate()
        {
            if (bombRenderer == null) return;
            var c = Carrier;
            bool show = c != null && c.IsAlive.Value;
            bombRenderer.enabled = show;
            if (show) transform.position = c.transform.position + carryOffset;
        }

        // ---------------------------------------------------------------- SERVER
        /// <summary>Give the bomb to a player. Holding the bomb removes their shield.</summary>
        public void ServerAssign(PlayerState player)
        {
            if (!IsServer || player == null) return;
            player.HasShield.Value = false;
            CarrierClientId.Value = player.OwnerClientId;
            HasCarrier.Value = true;
            PassedRpc();
        }

        public void ServerClear()
        {
            if (!IsServer) return;
            HasCarrier.Value = false;
        }

        // ---------------------------------------------------------------- effects (all clients)
        [Rpc(SendTo.ClientsAndHost)]
        void PassedRpc() { AudioManager.Instance?.PlayPass(); }

        [Rpc(SendTo.ClientsAndHost)]
        public void ShieldBlockedRpc() { AudioManager.Instance?.PlayShieldBreak(); }
    }
}
