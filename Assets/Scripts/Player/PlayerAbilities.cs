using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace FuseFrenzy
{
    /// <summary>
    /// SERVER-side application of power-ups. Both are passive:
    ///  - Speed: timed speed boost (PlayerController multiplies its speed while HasSpeedBoost is true).
    ///  - Shield: blocks ONE bomb pass (consumed in BombPassTrigger).
    /// </summary>
    public class PlayerAbilities : NetworkBehaviour
    {
        [SerializeField] float speedBoostSeconds = 4f;

        PlayerState _state;
        Coroutine _speedRoutine;

        void Awake() { _state = GetComponent<PlayerState>(); }

        public void ServerApplySpeed()
        {
            if (!IsServer) return;
            if (_speedRoutine != null) StopCoroutine(_speedRoutine);
            _speedRoutine = StartCoroutine(SpeedRoutine());
        }

        IEnumerator SpeedRoutine()
        {
            _state.HasSpeedBoost.Value = true;
            yield return new WaitForSeconds(speedBoostSeconds);
            _state.HasSpeedBoost.Value = false;
            _speedRoutine = null;
        }

        public void ServerGrantShield()
        {
            if (!IsServer) return;
            _state.HasShield.Value = true;
        }

        public void ServerClearAll()
        {
            if (!IsServer) return;
            if (_speedRoutine != null) { StopCoroutine(_speedRoutine); _speedRoutine = null; }
            _state.HasSpeedBoost.Value = false;
            _state.HasShield.Value = false;
        }
    }
}
