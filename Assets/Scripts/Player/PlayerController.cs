using System.Collections;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FuseFrenzy
{
    /// <summary>
    /// Movement. Only the OWNER reads input and drives the Rigidbody2D; everybody else just sees the
    /// replicated transform (ClientNetworkTransform). Remote copies are kinematic so they never fight physics.
    /// </summary>
    [RequireComponent(typeof(Rigidbody2D))]
    public class PlayerController : NetworkBehaviour
    {
        [SerializeField] float moveSpeed = 5.5f;
        [SerializeField] float speedBoostMultiplier = 1.6f;

        Rigidbody2D _rb;
        PlayerState _state;
        NetworkTransform _netTransform;
        Vector2 _input;

        public bool CanMove =>
            _state != null && _state.IsAlive.Value &&
            GameManager.Instance != null && GameManager.Instance.PlayersCanMove;

        void Awake()
        {
            _rb = GetComponent<Rigidbody2D>();
            _state = GetComponent<PlayerState>();
            _netTransform = GetComponent<NetworkTransform>();
        }

        public override void OnNetworkSpawn()
        {
            _rb.gravityScale = 0f;
            _rb.freezeRotation = true;

            if (IsOwner)
            {
                _rb.bodyType = RigidbodyType2D.Dynamic;
                _rb.interpolation = RigidbodyInterpolation2D.Interpolate;
                StartCoroutine(PlaceAtSpawnWhenReady());
            }
            else
            {
                _rb.bodyType = RigidbodyType2D.Kinematic;
                _rb.useFullKinematicContacts = true;
            }
        }

        void Update()
        {
            if (!IsOwner) return;

            Vector2 v = Vector2.zero;
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) v.y += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) v.y -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) v.x += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) v.x -= 1f;
            }
            var pad = Gamepad.current;
            if (pad != null)
            {
                Vector2 s = pad.leftStick.ReadValue();
                if (s.sqrMagnitude > v.sqrMagnitude) v = s;
            }
            _input = Vector2.ClampMagnitude(v, 1f);
        }

        void FixedUpdate()
        {
            if (!IsOwner) return;

            float speed = moveSpeed * (_state.HasSpeedBoost.Value ? speedBoostMultiplier : 1f);
            _rb.linearVelocity = CanMove ? _input * speed : Vector2.zero;
        }

        /// <summary>SERVER -> owner: move the player instantly (round start). Works for the host too.</summary>
        [Rpc(SendTo.Owner)]
        public void TeleportRpc(Vector3 position) { TeleportLocal(position); }

        void TeleportLocal(Vector3 position)
        {
            _rb.linearVelocity = Vector2.zero;
            transform.position = position;
            _rb.position = position;
            if (_netTransform != null) _netTransform.Teleport(position, transform.rotation, transform.localScale);
        }

        /// <summary>Owner puts themself on their spawn point once the game scene and colour are ready.</summary>
        IEnumerator PlaceAtSpawnWhenReady()
        {
            while (SpawnPointManager.Instance == null || _state.ColorIndex.Value < 0)
                yield return null;
            yield return null;
            TeleportLocal(SpawnPointManager.Instance.GetPoint(_state.ColorIndex.Value));
        }
    }
}
