using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FuseFrenzy
{
    /// <summary>
    /// Sits on the same GameObject as NetworkManager + UnityTransport (in the title scene, persists).
    /// Host / join by lobby code / leave / reject full or already-started lobbies.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [RequireComponent(typeof(NetworkManager))]
    public class ConnectionManager : MonoBehaviour
    {
        public static ConnectionManager Instance { get; private set; }

        [SerializeField] string titleSceneName = "TitleScreenScene";
        [SerializeField] string gameSceneName = "GameScene";
        [SerializeField] ushort port = 7777;
        [SerializeField] int maxPlayers = PlayerColors.MaxPlayers;

        public string LobbyCode { get; private set; } = "";
        public string Status { get; private set; } = "";
        public event Action<string> StatusChanged;

        NetworkManager _nm;
        UnityTransport _transport;
        bool _leaving;

        void Awake()
        {
            // The title scene is reloaded when you leave a game: keep only the first copy.
            if (Instance != null && Instance != this) { gameObject.SetActive(false); Destroy(gameObject); return; }
            Instance = this;
            Application.runInBackground = true; // needed to run host + client windows side by side

            _nm = GetComponent<NetworkManager>();
            _transport = GetComponent<UnityTransport>();
            _nm.NetworkConfig.ConnectionApproval = true;
        }

        void Start()
        {
            if (Instance != this) return;
            _nm.ConnectionApprovalCallback = ApproveConnection;
            _nm.OnClientDisconnectCallback += OnClientDisconnected;
        }

        void OnDestroy()
        {
            if (Instance != this) return;
            if (_nm != null) _nm.OnClientDisconnectCallback -= OnClientDisconnected;
            Instance = null;
        }

        // ------------------------------------------------------------------ host / join / leave
        public bool StartHost()
        {
            if (_nm.IsListening) return false;

            string ip = GetLocalIPv4();
            LobbyCode = LobbyCodeUtil.Encode(ip);

            _transport.SetConnectionData("127.0.0.1", port, "0.0.0.0");
            if (!_nm.StartHost())
            {
                SetStatus("Could not start the host (is the port already in use?).");
                return false;
            }

            SetStatus($"Hosting - lobby code {LobbyCode}");
            _nm.SceneManager.LoadScene(gameSceneName, LoadSceneMode.Single);
            return true;
        }

        public bool StartClient(string codeOrIp)
        {
            if (_nm.IsListening) return false;

            if (!LobbyCodeUtil.TryDecode(codeOrIp, out string ip))
            {
                SetStatus("That lobby code is not valid.");
                return false;
            }

            _transport.SetConnectionData(ip, port);
            _transport.MaxConnectAttempts = 4;
            _transport.ConnectTimeoutMS = 1000;

            if (!_nm.StartClient())
            {
                SetStatus("Could not start the client.");
                return false;
            }
            SetStatus("Connecting...");
            return true;
        }

        /// <summary>Disconnect (host: ends the session for everyone) and go back to the title screen.</summary>
        public void Leave(string message = "")
        {
            if (_leaving) return;
            StartCoroutine(LeaveRoutine(message));
        }

        IEnumerator LeaveRoutine(string message)
        {
            _leaving = true;
            if (_nm.IsListening) _nm.Shutdown();
            while (_nm.ShutdownInProgress) yield return null;

            LobbyCode = "";
            SetStatus(message);
            if (SceneManager.GetActiveScene().name != titleSceneName)
                SceneManager.LoadScene(titleSceneName);
            _leaving = false;
        }

        // ------------------------------------------------------------------ callbacks
        void ApproveConnection(NetworkManager.ConnectionApprovalRequest request,
                               NetworkManager.ConnectionApprovalResponse response)
        {
            response.CreatePlayerObject = true;

            if (request.ClientNetworkId == NetworkManager.ServerClientId) { response.Approved = true; return; } // the host

            if (_nm.ConnectedClientsIds.Count >= maxPlayers)
            {
                response.Approved = false;
                response.Reason = "The lobby is full.";
                return;
            }

            var gm = GameManager.Instance;
            if (gm != null && gm.State.Value != MatchState.Lobby && gm.State.Value != MatchState.MatchOver)
            {
                response.Approved = false;
                response.Reason = "The match has already started.";
                return;
            }

            response.Approved = true;
        }

        void OnClientDisconnected(ulong clientId)
        {
            // Servers handle other players leaving in GameManager. Here we only care about OUR connection dropping.
            if (_nm.IsServer || clientId != _nm.LocalClientId || _leaving) return;

            string reason = string.IsNullOrEmpty(_nm.DisconnectReason)
                ? "Disconnected from the host."
                : _nm.DisconnectReason;
            Leave(reason);
        }

        // ------------------------------------------------------------------ helpers
        void SetStatus(string text)
        {
            Status = text;
            StatusChanged?.Invoke(text);
        }

        /// <summary>The IPv4 address of the network adapter that is used for outgoing traffic.</summary>
        static string GetLocalIPv4()
        {
            try
            {
                // "Connecting" a UDP socket sends nothing; it just makes the OS pick the right adapter.
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect("8.8.8.8", 65530);
                    return ((IPEndPoint)s.LocalEndPoint).Address.ToString();
                }
            }
            catch (Exception) { /* no network route */ }

            try
            {
                foreach (var a in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                    if (a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                        return a.ToString();
            }
            catch (Exception) { }

            return "127.0.0.1"; // offline: same-computer testing still works
        }
    }

    /// <summary>
    /// Turns an IPv4 address into a short, easy-to-type code and back.
    /// Alphabet has no 0/1/O/I so codes are hard to mistype. 32 bits = 7 characters.
    /// Typing a raw IP address (e.g. 203.0.113.5) is accepted as well.
    /// </summary>
    public static class LobbyCodeUtil
    {
        const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

        public static string Encode(string ipv4)
        {
            byte[] b = IPAddress.Parse(ipv4).GetAddressBytes();
            uint v = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
            var chars = new char[7];
            for (int i = 6; i >= 0; i--) { chars[i] = Alphabet[(int)(v & 31)]; v >>= 5; }
            return new string(chars);
        }

        public static bool TryDecode(string input, out string ipv4)
        {
            ipv4 = null;
            if (string.IsNullOrWhiteSpace(input)) return false;
            input = input.Trim();

            if (input.Contains(".")) // raw IP
            {
                if (IPAddress.TryParse(input, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork)
                { ipv4 = parsed.ToString(); return true; }
                return false;
            }

            string code = input.ToUpperInvariant().Replace("-", "").Replace(" ", "");
            if (code.Length != 7) return false;

            ulong v = 0;
            foreach (char c in code)
            {
                int idx = Alphabet.IndexOf(c);
                if (idx < 0) return false;
                v = (v << 5) | (uint)idx;
            }
            if (v > uint.MaxValue) return false;

            uint n = (uint)v;
            ipv4 = $"{(n >> 24) & 255}.{(n >> 16) & 255}.{(n >> 8) & 255}.{n & 255}";
            return true;
        }
    }
}
