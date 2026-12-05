using System.Collections.Generic;
using System.Text;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace FuseFrenzy
{
    /// <summary>End-of-match panel: winner, wins scoreboard, "Play again" (host only) and "Leave".</summary>
    public class ResultsScreen : MonoBehaviour
    {
        [SerializeField] GameObject panel;
        [SerializeField] TMP_Text titleText;
        [SerializeField] Image crownIcon;
        [SerializeField] TMP_Text scoreboardText;
        [SerializeField] Button playAgainButton;
        [SerializeField] TMP_Text waitingText;     // shown to non-hosts instead of the button
        [SerializeField] Button leaveButton;

        GameManager _gm;

        void Start()
        {
            if (playAgainButton != null) playAgainButton.onClick.AddListener(() => _gm?.ServerPlayAgain());
            if (leaveButton != null) leaveButton.onClick.AddListener(() => ConnectionManager.Instance?.Leave());
            if (panel != null) panel.SetActive(false);
        }

        void OnDestroy() { Unbind(); }

        void Update()
        {
            if (_gm == null)
            {
                if (GameManager.Instance != null) Bind(GameManager.Instance);
                return;
            }
            if (GameManager.Instance == null) { Unbind(); return; }

            // Refresh while visible: the winner/wins values can arrive a tick after the state change.
            if (panel != null && panel.activeSelf) Refresh();
        }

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
            if (panel != null) panel.SetActive(state == MatchState.MatchOver);
            if (state == MatchState.MatchOver) Refresh();
        }

        void Refresh()
        {
            int w = _gm.WinnerColorIndex.Value;
            if (titleText != null)
            {
                if (w >= 0)
                {
                    string hex = ColorUtility.ToHtmlStringRGB(PlayerColors.ColorOf(w));
                    titleText.text = $"<color=#{hex}>{PlayerColors.NameOf(w)}</color> wins!";
                }
                else titleText.text = "No winner";
            }
            if (crownIcon != null) crownIcon.enabled = w >= 0;

            if (scoreboardText != null)
            {
                var list = new List<PlayerState>(PlayerState.All);
                list.Sort((a, b) => b.Wins.Value.CompareTo(a.Wins.Value));
                var sb = new StringBuilder();
                foreach (var p in list)
                {
                    string hex = ColorUtility.ToHtmlStringRGB(PlayerColors.ColorOf(p.ColorIndex.Value));
                    sb.AppendLine($"<color=#{hex}>{p.DisplayName}</color>   {p.Wins.Value}");
                }
                scoreboardText.text = sb.ToString();
            }

            bool isHost = NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
            if (playAgainButton != null) playAgainButton.gameObject.SetActive(isHost);
            if (waitingText != null)
            {
                waitingText.gameObject.SetActive(!isHost);
                waitingText.text = "Waiting for the host...";
            }
        }
    }
}
