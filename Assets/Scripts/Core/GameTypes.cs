using UnityEngine;

namespace FuseFrenzy
{
    public enum MatchState : byte { Lobby, Countdown, Playing, RoundOver, MatchOver }
    public enum PickupType : byte { Speed, Shield }

    public static class PlayerColors
    {
        public const int MaxPlayers = 4;
        public static readonly string[] Names = { "Red", "Blue", "Green", "Yellow" };
        public static readonly Color[] Colors =
        {
            new Color(0.94f, 0.33f, 0.36f), new Color(0.27f, 0.55f, 0.95f),
            new Color(0.30f, 0.80f, 0.45f), new Color(0.98f, 0.80f, 0.25f)
        };

        public static string NameOf(int i) => i >= 0 && i < Names.Length ? Names[i] : "Player";
        public static Color ColorOf(int i) => i >= 0 && i < Colors.Length ? Colors[i] : Color.white;
    }
}
