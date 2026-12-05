using UnityEngine;

namespace FuseFrenzy
{
    /// <summary>Holds the spawn points. Slot i is used by the player whose ColorIndex is i.
    /// Keep every point inside the smallest arena size.</summary>
    public class SpawnPointManager : MonoBehaviour
    {
        public static SpawnPointManager Instance { get; private set; }

        [SerializeField] Transform[] points;

        void Awake() { Instance = this; }
        void OnDestroy() { if (Instance == this) Instance = null; }

        public Vector3 GetPoint(int index)
        {
            if (points == null || points.Length == 0) return Vector3.zero;
            return points[Mathf.Abs(index) % points.Length].position;
        }

        /// <summary>SERVER: put every living player on their spawn point.</summary>
        public void ServerPlaceAlivePlayers()
        {
            foreach (var p in PlayerState.All)
            {
                if (!p.IsAlive.Value) continue;
                if (p.TryGetComponent(out PlayerController pc))
                    pc.TeleportRpc(GetPoint(p.ColorIndex.Value));
            }
        }
    }
}
