using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace FuseFrenzy
{
    /// <summary>
    /// Title screen: Host, Join (lobby code field) and Quit.
    /// If a button field is left empty it looks for the existing scene objects named
    /// "HostButton", "JoinButton" and "QuitButton", so your current title scene works as-is.
    /// </summary>
    public class ConnectionMenu : MonoBehaviour
    {
        [SerializeField] Button hostButton;
        [SerializeField] Button joinButton;
        [SerializeField] Button quitButton;
        [SerializeField] TMP_InputField codeInput;
        [SerializeField] TMP_Text statusText;

        void Awake()
        {
            if (hostButton == null) hostButton = FindButton("HostButton");
            if (joinButton == null) joinButton = FindButton("JoinButton");
            if (quitButton == null) quitButton = FindButton("QuitButton");
        }

        void Start()
        {
            if (hostButton != null) hostButton.onClick.AddListener(OnHost);
            if (joinButton != null) joinButton.onClick.AddListener(OnJoin);
            if (quitButton != null) quitButton.onClick.AddListener(OnQuit);

            if (codeInput != null)
            {
                codeInput.characterLimit = 15;
                codeInput.onValueChanged.AddListener(OnCodeEdited);
            }

            var cm = ConnectionManager.Instance;
            if (cm != null)
            {
                cm.StatusChanged += SetStatus;
                SetStatus(cm.Status); // e.g. "The host closed the lobby" after being kicked back here
            }
        }

        void OnDestroy()
        {
            var cm = ConnectionManager.Instance;
            if (cm != null) cm.StatusChanged -= SetStatus;
        }

        void Update()
        {
            // Buttons are locked while a connection attempt or session is active.
            bool idle = NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening;
            if (hostButton != null) hostButton.interactable = idle;
            if (joinButton != null) joinButton.interactable = idle;
            if (codeInput != null) codeInput.interactable = idle;
        }

        void OnHost() { ConnectionManager.Instance?.StartHost(); }

        void OnJoin()
        {
            if (ConnectionManager.Instance == null) return;
            ConnectionManager.Instance.StartClient(codeInput != null ? codeInput.text : "");
        }

        void OnQuit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        void OnCodeEdited(string value)
        {
            string upper = value.ToUpperInvariant();
            if (upper != value) codeInput.SetTextWithoutNotify(upper);
        }

        void SetStatus(string text) { if (statusText != null) statusText.text = text; }

        static Button FindButton(string objectName)
        {
            var go = GameObject.Find(objectName);
            return go != null ? go.GetComponent<Button>() : null;
        }
    }
}
