using Unity.Netcode;
using UnityEngine;

namespace FuseFrenzy
{
    /// <summary>
    /// The countdown. Only the server counts down (NetworkVariable); every client uses the synced value
    /// to speed up the bomb animation and flash it red as time runs out.
    ///
    /// DESIGN CHOICE: passing the bomb does NOT reset or extend the fuse. The timer belongs to the round,
    /// so the pressure keeps building no matter who is holding it.
    /// </summary>
    public class BombFuse : NetworkBehaviour
    {
        public readonly NetworkVariable<float> TimeRemaining = new NetworkVariable<float>(0f);
        public readonly NetworkVariable<float> TotalTime = new NetworkVariable<float>(15f);

        [SerializeField] Animator animator;
        [SerializeField] SpriteRenderer bombRenderer;
        [SerializeField] BombCarrier carrier;
        [SerializeField] float flashBelowSeconds = 4f;

        bool _running; // server only

        // ---------------------------------------------------------------- SERVER
        public void ServerStart(float seconds)
        {
            if (!IsServer) return;
            TotalTime.Value = seconds;
            TimeRemaining.Value = seconds;
            _running = true;
        }

        public void ServerStop()
        {
            if (!IsServer) return;
            _running = false;
        }

        void Update()
        {
            if (IsServer && IsSpawned && _running) ServerTick();
            ClientVisuals();
        }

        void ServerTick()
        {
            var gm = GameManager.Instance;
            if (gm == null || gm.State.Value != MatchState.Playing) return;

            TimeRemaining.Value = Mathf.Max(0f, TimeRemaining.Value - Time.deltaTime);
            if (TimeRemaining.Value > 0f) return;

            _running = false;
            var holder = carrier.Carrier;
            if (holder != null) gm.ServerEliminate(holder); // explosion + elimination + ends the round
        }

        // ---------------------------------------------------------------- visuals (every peer)
        void ClientVisuals()
        {
            if (!IsSpawned || carrier == null || !carrier.HasCarrier.Value)
            {
                if (animator != null) animator.speed = 1f;
                return;
            }

            float t = TimeRemaining.Value;
            float total = Mathf.Max(0.01f, TotalTime.Value);
            float urgency = 1f - Mathf.Clamp01(t / total); // 0 = just lit, 1 = about to blow

            if (animator != null) animator.speed = Mathf.Lerp(1f, 3.5f, urgency);

            if (bombRenderer != null)
            {
                if (t < flashBelowSeconds)
                {
                    float wave = (Mathf.Sin(Time.time * Mathf.Lerp(10f, 30f, urgency)) + 1f) * 0.5f;
                    bombRenderer.color = Color.Lerp(Color.white, new Color(1f, 0.35f, 0.35f), wave);
                }
                else bombRenderer.color = Color.white;
            }
        }
    }
}
