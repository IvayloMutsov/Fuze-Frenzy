using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace FuseFrenzy
{
    /// <summary>
    /// Square arena centred on (0,0). The size is a synced NetworkVariable the server shrinks after every
    /// bomb explosion. Every client smoothly scales the floor toward it. The server eliminates players who
    /// stay outside the border (on the red danger tiles) longer than the grace time.
    /// </summary>
    public class ArenaShrinker : NetworkBehaviour
    {
        public readonly NetworkVariable<float> HalfSize = new NetworkVariable<float>(7f);

        [SerializeField] float startHalfSize = 8.5f;
        [SerializeField] float minHalfSize = 3.4f;
        [SerializeField] float shrinkStep = 1.5f;
        [SerializeField] float visualSpeed = 2f;        // world units per second
        [SerializeField] float dangerGraceSeconds = 1.5f;
        [SerializeField] float borderTolerance = 0.3f;

        [Tooltip("Safe floor. Draw Mode must be Tiled; its size is set from the arena size.")]
        [SerializeField] SpriteRenderer floorRenderer;

        float _visualHalf;
        readonly Dictionary<ulong, float> _outsideTimers = new Dictionary<ulong, float>();

        public float MinHalfSize => minHalfSize;

        public override void OnNetworkSpawn()
        {
            if (IsServer) HalfSize.Value = startHalfSize;
            _visualHalf = HalfSize.Value;
            ApplyVisual();
        }

        // ---------------------------------------------------------------- SERVER
        public void ServerResetArena()
        {
            if (!IsServer) return;
            HalfSize.Value = startHalfSize;
            _outsideTimers.Clear();
        }

        public void ServerShrink()
        {
            if (!IsServer) return;
            HalfSize.Value = Mathf.Max(minHalfSize, HalfSize.Value - shrinkStep);
        }

        void Update()
        {
            _visualHalf = Mathf.MoveTowards(_visualHalf, HalfSize.Value, visualSpeed * Time.deltaTime);
            ApplyVisual();

            if (IsServer && IsSpawned) ServerCheckDangerZone();
        }

        void ServerCheckDangerZone()
        {
            var gm = GameManager.Instance;
            if (gm == null || gm.State.Value != MatchState.Playing) { _outsideTimers.Clear(); return; }

            float limit = HalfSize.Value + borderTolerance;

            foreach (var p in PlayerState.All)
            {
                if (!p.IsAlive.Value) continue;

                Vector3 pos = p.transform.position;
                bool outside = Mathf.Max(Mathf.Abs(pos.x), Mathf.Abs(pos.y)) > limit;

                if (!outside) { _outsideTimers.Remove(p.OwnerClientId); continue; }

                _outsideTimers.TryGetValue(p.OwnerClientId, out float t);
                t += Time.deltaTime;
                if (t >= dangerGraceSeconds)
                {
                    _outsideTimers.Remove(p.OwnerClientId);
                    gm.ServerEliminate(p);
                }
                else _outsideTimers[p.OwnerClientId] = t;
            }
        }

        // ---------------------------------------------------------------- visuals
        void ApplyVisual()
        {
            if (floorRenderer == null) return;
            floorRenderer.size = new Vector2(_visualHalf * 2f, _visualHalf * 2f);
        }
    }
}
