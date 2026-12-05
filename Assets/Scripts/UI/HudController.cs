using System;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace FuseFrenzy
{
    [Serializable]
    public class PlayerRowUI
    {
        public GameObject root;
        public Image chip;
        public TMP_Text nameText;
        public TMP_Text winsText;
        public GameObject bombIcon;
        public GameObject shieldIcon;
        public GameObject skullIcon;
    }

    /// <summary>
    /// All in-game UI on every client except the end screen: lobby panel (code, player list, Start),
    /// countdown, round number, fuse bar, who holds the bomb. Panels switch on GameManager.StateChanged;
    /// the fuse bar and player rows are refreshed every frame because they follow continuously changing values.
    /// </summary>
    public class HudController : MonoBehaviour
    {
        [Header("Panels")]
        [SerializeField] GameObject lobbyPanel;
        [SerializeField] GameObject inGamePanel;

        [Header("Lobby")]
        [SerializeField] TMP_Text lobbyCodeText;
        [SerializeField] TMP_Text lobbyStatusText;
        [SerializeField] Button startButton;
        [SerializeField] Button leaveButton;

        [Header("In game")]
        [SerializeField] TMP_Text roundText;
        [SerializeField] TMP_Text countdownText;
        [SerializeField] TMP_Text carrierText;
        [SerializeField] TMP_Text fuseText;
        [SerializeField] Image fuseFill;           // Image Type = Filled, Fill Method = Horizontal

        [Header("Players (slot i = colour i: Red, Blue, Green, Yellow)")]
        [SerializeField] PlayerRowUI[] rows = new PlayerRowUI[4];
        [SerializeField] Sprite[] chipSprites = new Sprite[4];

        GameManager _gm;
        float _goUntil;

        void Start()
        {
            if (startButton != null) startButton.onClick.AddListener(OnStartClicked);
            if (leaveButton != null) leaveButton.onClick.AddListener(() => ConnectionManager.Instance?.Leave());

            for (int i = 0; i < rows.Length; i++)
                if (rows[i]?.chip != null && i < chipSprites.Length && chipSprites[i] != null)
                    rows[i].chip.sprite = chipSprites[i];

            ShowPanels(MatchState.Lobby);
        }

        void OnDestroy() { Unbind(); }

        void Bind(GameManager gm)
        {
            _gm = gm;
            _gm.StateChanged += OnStateChanged;
            OnStateChanged(_gm.State.Value);
        }

        void Unbind()
        {
            if (_gm != null) _gm.StateChanged -= OnStateChanged;
            _gm = null;
        }

        void OnStateChanged(MatchState state)
        {
            ShowPanels(state);
            if (state == MatchState.Playing) _goUntil = Time.time + 0.8f;
        }

        void ShowPanels(MatchState state)
        {
            bool lobby = state == MatchState.Lobby;
            if (lobbyPanel != null) lobbyPanel.SetActive(lobby);
            if (inGamePanel != null) inGamePanel.SetActive(!lobby);
        }

        void OnStartClicked() { if (_gm != null) _gm.ServerStartMatch(); }

        // =====================================================================
        void Update()
        {
            if (_gm == null)
            {
                var gm = GameManager.Instance;
                if (gm != null) Bind(gm);
                else { SetText(lobbyStatusText, "Connecting..."); return; }
            }
            else if (GameManager.Instance == null) { Unbind(); return; }

            UpdateRows();

            switch (_gm.State.Value)
            {
                case MatchState.Lobby: UpdateLobby(); break;
                default: UpdateInGame(); break;
            }
        }

        void UpdateLobby()
        {
            SetText(lobbyCodeText, $"Lobby code: {_gm.LobbyCode.Value}");

            bool isHost = NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
            if (startButton != null)
            {
                startButton.gameObject.SetActive(isHost);
                startButton.interactable = _gm.CanStartMatch;
            }

            int n = PlayerState.All.Count;
            if (isHost)
                SetText(lobbyStatusText, _gm.CanStartMatch ? $"{n}/4 players - ready to start!" : $"{n}/4 players - waiting for more players...");
            else
                SetText(lobbyStatusText, $"{n}/4 players - waiting for the host to start...");
        }

        void UpdateInGame()
        {
            SetText(roundText, $"Round {_gm.Round.Value}");

            // countdown / GO
            if (_gm.State.Value == MatchState.Countdown && _gm.Countdown.Value > 0)
                SetText(countdownText, _gm.Countdown.Value.ToString());
            else if (Time.time < _goUntil)
                SetText(countdownText, "GO!");
            else
                SetText(countdownText, "");

            // fuse + carrier
            var fuse = _gm.Fuse;
            var holder = _gm.Bomb != null ? _gm.Bomb.Carrier : null;
            bool live = holder != null && _gm.State.Value == MatchState.Playing;

            if (fuseFill != null) fuseFill.fillAmount = live ? Mathf.Clamp01(fuse.TimeRemaining.Value / Mathf.Max(0.01f, fuse.TotalTime.Value)) : 0f;
            SetText(fuseText, live ? Mathf.CeilToInt(fuse.TimeRemaining.Value).ToString() : "");

            if (live)
            {
                string hex = ColorUtility.ToHtmlStringRGB(PlayerColors.ColorOf(holder.ColorIndex.Value));
                SetText(carrierText, $"<color=#{hex}>{holder.DisplayName}</color> has the bomb!");
            }
            else SetText(carrierText, "");
        }

        void UpdateRows()
        {
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                if (row == null || row.root == null) continue;

                PlayerState ps = null;
                foreach (var p in PlayerState.All) if (p.ColorIndex.Value == i) { ps = p; break; }

                row.root.SetActive(ps != null);
                if (ps == null) continue;

                bool alive = ps.IsAlive.Value;
                bool carrier = _gm != null && _gm.IsCarrier(ps) && alive && _gm.State.Value == MatchState.Playing;

                SetText(row.nameText, ps.IsOwner ? ps.DisplayName + " (you)" : ps.DisplayName);
                SetText(row.winsText, ps.Wins.Value > 0 ? $"{ps.Wins.Value} win{(ps.Wins.Value == 1 ? "" : "s")}" : "");

                if (row.bombIcon != null) row.bombIcon.SetActive(carrier);
                if (row.shieldIcon != null) row.shieldIcon.SetActive(ps.HasShield.Value);
                if (row.skullIcon != null) row.skullIcon.SetActive(!alive);
                if (row.chip != null) row.chip.color = alive ? Color.white : new Color(1f, 1f, 1f, 0.35f);
                if (row.nameText != null) row.nameText.alpha = alive ? 1f : 0.45f;
            }
        }

        static void SetText(TMP_Text t, string value) { if (t != null && t.text != value) t.text = value; }
    }
}
