using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace FuseFrenzy
{
    /// <summary>
    /// Match state machine: Lobby -> Countdown -> Playing -> RoundOver -> (Countdown | MatchOver).
    /// One "round" = one bomb. Everything that decides who wins runs on the server only.
    /// </summary>
    public class GameManager : NetworkBehaviour
    {
        public static GameManager Instance { get; private set; }

        // ---- synced state (server writes, everyone reads) ----
        public readonly NetworkVariable<MatchState> State = new NetworkVariable<MatchState>(MatchState.Lobby);
        public readonly NetworkVariable<int> Countdown = new NetworkVariable<int>(0);
        public readonly NetworkVariable<int> Round = new NetworkVariable<int>(0);
        public readonly NetworkVariable<int> WinnerColorIndex = new NetworkVariable<int>(-1);
        public readonly NetworkVariable<FixedString32Bytes> LobbyCode = new NetworkVariable<FixedString32Bytes>();

        // ---- events (Observer pattern) ----
        public event Action<MatchState> StateChanged;
        public event Action<int> RoundStarted;
        public event Action<PlayerState> PlayerEliminated;
        public event Action<int> MatchEnded; // winner colour index, -1 = nobody

        [Header("Scene references")]
        [SerializeField] BombCarrier bomb;
        [SerializeField] BombFuse fuse;
        [SerializeField] ArenaShrinker arena;
        [SerializeField] PickupSpawner pickups;
        [SerializeField] SpawnPointManager spawns;
        [SerializeField] ExplosionEffect explosionPrefab;

        [Header("Rules")]
        [Tooltip("Set to 1 to test alone in the editor.")]
        [SerializeField] int minPlayersToStart = 2;
        [SerializeField] int countdownSeconds = 3;
        [SerializeField] float fuseSeconds = 60f;
        [SerializeField] float roundOverDelay = 2.5f;

        public BombCarrier Bomb => bomb;
        public BombFuse Fuse => fuse;
        public ArenaShrinker Arena => arena;

        public bool PlayersCanMove => State.Value == MatchState.Lobby || State.Value == MatchState.Playing;
        public bool CanStartMatch =>
            (State.Value == MatchState.Lobby || State.Value == MatchState.MatchOver) &&
            PlayerState.All.Count >= Mathf.Max(1, minPlayersToStart);

        Coroutine _routine;
        bool _roundEnded;

        // =====================================================================
        public override void OnNetworkSpawn()
        {
            Instance = this;
            State.OnValueChanged += OnStateChanged;
            Round.OnValueChanged += OnRoundChanged;
            PlayerState.AliveChanged += RelayAliveChanged;

            if (IsServer)
            {
                LobbyCode.Value = ConnectionManager.Instance != null ? ConnectionManager.Instance.LobbyCode : "";
                PlayerState.Despawned += ServerOnPlayerDespawned;
            }
        }

        public override void OnNetworkDespawn()
        {
            State.OnValueChanged -= OnStateChanged;
            Round.OnValueChanged -= OnRoundChanged;
            PlayerState.AliveChanged -= RelayAliveChanged;
            PlayerState.Despawned -= ServerOnPlayerDespawned;
            if (_routine != null) StopCoroutine(_routine);
            if (Instance == this) Instance = null;
        }

        void OnStateChanged(MatchState prev, MatchState curr)
        {
            StateChanged?.Invoke(curr);
            if (curr == MatchState.MatchOver) MatchEnded?.Invoke(WinnerColorIndex.Value);
        }

        void OnRoundChanged(int prev, int curr) { if (curr > 0) RoundStarted?.Invoke(curr); }

        void RelayAliveChanged(PlayerState p) { if (!p.IsAlive.Value) PlayerEliminated?.Invoke(p); }

        // =====================================================================
        // SERVER: public commands (called by the host's UI)
        // =====================================================================
        public void ServerStartMatch()
        {
            if (!IsServer || !CanStartMatch) return;
            if (_routine != null) StopCoroutine(_routine);
            _routine = StartCoroutine(MatchRoutine());
        }

        /// <summary>"Play again" button: new match if enough players are left, otherwise back to the lobby.</summary>
        public void ServerPlayAgain()
        {
            if (!IsServer || State.Value != MatchState.MatchOver) return;
            if (PlayerState.All.Count >= Mathf.Max(1, minPlayersToStart)) ServerStartMatch();
            else State.Value = MatchState.Lobby;
        }

        // =====================================================================
        // SERVER: match flow
        // =====================================================================
        IEnumerator MatchRoutine()
        {
            WinnerColorIndex.Value = -1;
            Round.Value = 0;
            pickups.ServerDespawnAll();
            arena.ServerResetArena();
            foreach (var p in PlayerState.All) p.ServerResetForMatch();

            while (true)
            {
                Round.Value++;
                bomb.ServerClear();
                fuse.ServerStop();
                State.Value = MatchState.Countdown;
                spawns.ServerPlaceAlivePlayers();

                for (int s = countdownSeconds; s > 0; s--)
                {
                    Countdown.Value = s;
                    PlayBeepRpc();
                    yield return new WaitForSeconds(1f);
                }
                Countdown.Value = 0;

                var alive = AlivePlayers();
                if (alive.Count <= 1) break;

                State.Value = MatchState.Playing;
                _roundEnded = false;
                bomb.ServerAssign(alive[UnityEngine.Random.Range(0, alive.Count)]);
                fuse.ServerStart(fuseSeconds);

                yield return new WaitUntil(() => _roundEnded || CountAlive() <= 1);
                if (CountAlive() <= 1) break;

                State.Value = MatchState.RoundOver;
                arena.ServerShrink();
                yield return new WaitForSeconds(roundOverDelay);
            }

            // ---- match over ----
            fuse.ServerStop();
            bomb.ServerClear();
            State.Value = MatchState.RoundOver; // let the last explosion play out
            yield return new WaitForSeconds(1.5f);

            var survivors = AlivePlayers();
            if (survivors.Count > 0)
            {
                survivors[0].Wins.Value++;
                WinnerColorIndex.Value = survivors[0].ColorIndex.Value;
            }
            pickups.ServerDespawnAll();
            State.Value = MatchState.MatchOver;
            PlayWinRpc();
            _routine = null;
        }

        /// <summary>SERVER: kills a player. If they held the bomb the round ends.</summary>
        public void ServerEliminate(PlayerState p)
        {
            if (!IsServer || p == null || !p.IsAlive.Value) return;

            Vector3 pos = p.transform.position;
            bool wasCarrier = IsCarrier(p);

            p.ServerSetAlive(false);
            ExplodeRpc(pos);

            if (wasCarrier)
            {
                bomb.ServerClear();
                fuse.ServerStop();
                _roundEnded = true;
            }
        }

        public bool IsCarrier(PlayerState p) =>
            bomb != null && bomb.HasCarrier.Value && bomb.CarrierClientId.Value == p.OwnerClientId;

        /// <summary>A player object disappeared (they quit / lost connection). The object is already
        /// despawned by Netcode, we just keep the bomb and the win check consistent.</summary>
        void ServerOnPlayerDespawned(PlayerState p)
        {
            if (!IsServer || !IsSpawned) return;
            if (State.Value != MatchState.Playing) return;

            if (bomb.HasCarrier.Value && bomb.CarrierClientId.Value == p.OwnerClientId)
            {
                var alive = AlivePlayers();
                alive.Remove(p);
                if (alive.Count > 0) bomb.ServerAssign(alive[UnityEngine.Random.Range(0, alive.Count)]);
                else bomb.ServerClear();
            }
            // The WaitUntil in MatchRoutine notices CountAlive() <= 1 on its own.
        }

        // =====================================================================
        // helpers
        // =====================================================================
        public List<PlayerState> AlivePlayers()
        {
            var list = new List<PlayerState>();
            foreach (var p in PlayerState.All) if (p.IsAlive.Value) list.Add(p);
            return list;
        }

        int CountAlive()
        {
            int n = 0;
            foreach (var p in PlayerState.All) if (p.IsAlive.Value) n++;
            return n;
        }

        // =====================================================================
        // effects (run on every client)
        // =====================================================================
        [Rpc(SendTo.ClientsAndHost)]
        void ExplodeRpc(Vector3 position) { ExplosionEffect.Spawn(explosionPrefab, position); }

        [Rpc(SendTo.ClientsAndHost)]
        void PlayBeepRpc() { AudioManager.Instance?.PlayBeep(); }

        [Rpc(SendTo.ClientsAndHost)]
        void PlayWinRpc() { AudioManager.Instance?.PlayWin(); }
    }
}
