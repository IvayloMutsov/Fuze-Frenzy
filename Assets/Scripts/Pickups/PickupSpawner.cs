using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace FuseFrenzy
{
    /// <summary>SERVER-only. Spawns a random pickup every few seconds while a round is being played,
    /// at a random point inside the CURRENT arena and not inside a wall.</summary>
    public class PickupSpawner : NetworkBehaviour
    {
        [SerializeField] Pickup pickupPrefab;
        [SerializeField] ArenaShrinker arena;
        [SerializeField] float spawnInterval = 5f;
        [SerializeField] int maxPickups = 3;
        [SerializeField] float edgeMargin = 1.0f;
        [SerializeField] float clearRadius = 0.7f;

        float _timer;

        void Update()
        {
            if (!IsServer || !IsSpawned) return;

            var gm = GameManager.Instance;
            if (gm == null || gm.State.Value != MatchState.Playing) { _timer = 0f; return; }

            _timer += Time.deltaTime;
            if (_timer < spawnInterval) return;
            _timer = 0f;

            if (Pickup.All.Count >= maxPickups) return;
            TrySpawn();
        }

        void TrySpawn()
        {
            float h = Mathf.Max(0.5f, arena.HalfSize.Value - edgeMargin);

            for (int i = 0; i < 12; i++)
            {
                var point = new Vector2(Random.Range(-h, h), Random.Range(-h, h));
                if (Physics2D.OverlapCircle(point, clearRadius) != null) continue; // wall or player

                var p = Instantiate(pickupPrefab, point, Quaternion.identity);
                p.InitialType = Random.value < 0.5f ? PickupType.Speed : PickupType.Shield;
                p.NetworkObject.Spawn();
                return;
            }
        }

        public void ServerDespawnAll()
        {
            if (!IsServer) return;
            foreach (var p in new List<Pickup>(Pickup.All))
                if (p != null && p.IsSpawned) p.NetworkObject.Despawn();
        }
    }
}
