using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace FuseFrenzy
{
    /// <summary>Per-player synced data. The server writes, everybody reads.</summary>
    public class PlayerState : NetworkBehaviour
    {
        public static readonly List<PlayerState> All = new List<PlayerState>();
        public static PlayerState Local { get; private set; }

        public static event Action<PlayerState> Spawned;
        public static event Action<PlayerState> Despawned;
        public static event Action<PlayerState> AliveChanged;

        public readonly NetworkVariable<bool> IsAlive = new NetworkVariable<bool>(true);
        public readonly NetworkVariable<int> ColorIndex = new NetworkVariable<int>(-1);
        public readonly NetworkVariable<int> Wins = new NetworkVariable<int>(0);
        public readonly NetworkVariable<bool> HasShield = new NetworkVariable<bool>(false);
        public readonly NetworkVariable<bool> HasSpeedBoost = new NetworkVariable<bool>(false);

        [Header("Visuals (assigned on the Player prefab)")]
        [SerializeField] GameObject visualRoot;
        [SerializeField] SpriteRenderer bodyRenderer;
        [SerializeField] Animator animator;
        [SerializeField] GameObject shieldBubble;
        [SerializeField] Collider2D bodyCollider;
        [Tooltip("Index = colour index: Red, Blue, Green, Yellow")]
        [SerializeField] RuntimeAnimatorController[] colorControllers = new RuntimeAnimatorController[4];
        [SerializeField] Sprite[] idleSprites = new Sprite[4];

        /// <summary>SERVER ONLY: can't be tagged before this Time.time (set when a shield breaks).</summary>
        [NonSerialized] public float ImmuneUntil;

        public string DisplayName => PlayerColors.NameOf(ColorIndex.Value);

        public static PlayerState FindByClientId(ulong clientId)
        {
            foreach (var p in All) if (p.OwnerClientId == clientId) return p;
            return null;
        }

        // =====================================================================
        public override void OnNetworkSpawn()
        {
            All.Add(this);
            if (IsOwner) Local = this;

            IsAlive.OnValueChanged += OnAliveChanged;
            ColorIndex.OnValueChanged += OnColorChanged;
            HasShield.OnValueChanged += OnShieldChanged;
            HasSpeedBoost.OnValueChanged += OnSpeedChanged;

            if (IsServer) ColorIndex.Value = FindFreeColorIndex();

            ApplyColor(ColorIndex.Value);
            ApplyAlive(IsAlive.Value);
            ApplyShield(HasShield.Value);
            ApplySpeed(HasSpeedBoost.Value);

            Spawned?.Invoke(this);
        }

        public override void OnNetworkDespawn()
        {
            IsAlive.OnValueChanged -= OnAliveChanged;
            ColorIndex.OnValueChanged -= OnColorChanged;
            HasShield.OnValueChanged -= OnShieldChanged;
            HasSpeedBoost.OnValueChanged -= OnSpeedChanged;

            All.Remove(this);
            if (Local == this) Local = null;
            Despawned?.Invoke(this);
        }

        int FindFreeColorIndex()
        {
            for (int i = 0; i < PlayerColors.MaxPlayers; i++)
            {
                bool used = false;
                foreach (var p in All)
                    if (p != this && p.ColorIndex.Value == i) { used = true; break; }
                if (!used) return i;
            }
            return 0;
        }

        // =====================================================================
        // SERVER-only mutators
        // =====================================================================
        public void ServerSetAlive(bool alive)
        {
            if (!IsServer) return;
            IsAlive.Value = alive;
            if (!alive) { HasShield.Value = false; HasSpeedBoost.Value = false; }
        }

        public void ServerResetForMatch()
        {
            if (!IsServer) return;
            IsAlive.Value = true;
            ImmuneUntil = 0f;
            if (TryGetComponent(out PlayerAbilities abilities)) abilities.ServerClearAll();
            else { HasShield.Value = false; HasSpeedBoost.Value = false; }
        }

        // =====================================================================
        // client-side visuals (every peer)
        // =====================================================================
        void OnAliveChanged(bool prev, bool curr) { ApplyAlive(curr); AliveChanged?.Invoke(this); }
        void OnColorChanged(int prev, int curr) => ApplyColor(curr);
        void OnShieldChanged(bool prev, bool curr) => ApplyShield(curr);
        void OnSpeedChanged(bool prev, bool curr) => ApplySpeed(curr);

        void ApplyAlive(bool alive)
        {
            if (visualRoot != null) visualRoot.SetActive(alive);
            if (bodyCollider != null) bodyCollider.enabled = alive;
        }

        void ApplyColor(int index)
        {
            if (index < 0) return;
            if (animator != null && index < colorControllers.Length && colorControllers[index] != null)
                animator.runtimeAnimatorController = colorControllers[index];
            if (bodyRenderer != null && index < idleSprites.Length && idleSprites[index] != null)
                bodyRenderer.sprite = idleSprites[index];
        }

        void ApplyShield(bool on) { if (shieldBubble != null) shieldBubble.SetActive(on); }

        void ApplySpeed(bool on)
        {
            // Light yellow tint while the speed boost is active.
            if (bodyRenderer != null) bodyRenderer.color = on ? new Color(1f, 1f, 0.65f) : Color.white;
        }
    }
}
