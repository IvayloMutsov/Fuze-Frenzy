using Unity.Netcode;
using UnityEngine;

namespace FuseFrenzy
{
    /// <summary>
    /// SERVER-ONLY touch detection. Each physics step the server looks for living players touching the
    /// carrier. (A physics query is used instead of OnTrigger events because remote players are kinematic
    /// copies on the server, and trigger events between kinematic bodies are unreliable.)
    ///
    /// Rules: only the carrier passes it; the target must be alive; a short cooldown stops instant ping-pong;
    /// a shielded target blocks the pass, loses the shield and is briefly immune.
    /// </summary>
    public class BombPassTrigger : NetworkBehaviour
    {
        [SerializeField] BombCarrier bomb;
        [Tooltip("Radius around the carrier's centre. With 0.42 colliders, 0.55 means 'visibly touching'.")]
        [SerializeField] float passRadius = 0.55f;
        [SerializeField] float passCooldown = 0.8f;
        [SerializeField] float shieldBlockCooldown = 0.5f;
        [SerializeField] float shieldImmunitySeconds = 1.0f;

        float _nextPassTime;

        void FixedUpdate()
        {
            if (!IsServer || !IsSpawned) return;

            var gm = GameManager.Instance;
            if (gm == null || gm.State.Value != MatchState.Playing) return;
            if (Time.time < _nextPassTime) return;

            var carrier = bomb.Carrier;
            if (carrier == null || !carrier.IsAlive.Value) return;

            PlayerState target = null;
            float best = float.MaxValue;

            foreach (var hit in Physics2D.OverlapCircleAll(carrier.transform.position, passRadius))
            {
                var other = hit.GetComponentInParent<PlayerState>();
                if (other == null || other == carrier || !other.IsAlive.Value) continue;
                if (Time.time < other.ImmuneUntil) continue;

                float d = ((Vector2)other.transform.position - (Vector2)carrier.transform.position).sqrMagnitude;
                if (d < best) { best = d; target = other; }
            }
            if (target == null) return;

            if (target.HasShield.Value)
            {
                target.HasShield.Value = false;
                target.ImmuneUntil = Time.time + shieldImmunitySeconds;
                _nextPassTime = Time.time + shieldBlockCooldown;
                bomb.ShieldBlockedRpc();
                return;
            }

            bomb.ServerAssign(target);
            _nextPassTime = Time.time + passCooldown;
        }
    }
}
