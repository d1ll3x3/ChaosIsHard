using UnityEngine;

namespace ChaosIsHard
{
    /// <summary>How effects and settings are shared out in a session.</summary>
    public enum LobbyMode
    {
        /// <summary>
        /// The host's chaos is everyone's chaos. Effects the host fires reach every client,
        /// and the host's settings decide how they behave.
        /// </summary>
        Shared,

        /// <summary>
        /// Everyone for themselves. Each player fires their own effects with their own
        /// settings, and nothing they do lands on anybody else. Size stops going through the
        /// game's session-wide multiplier and becomes per-player.
        /// </summary>
        Personal,
    }
}

namespace ChaosIsHard.Sync
{
    /// <summary>
    /// Which mode the session is in.
    ///
    /// The host decides, and it rides on the *tag* of the effect-state message rather than
    /// being one more synced setting. That is deliberate: in Personal mode a client ignores
    /// the host's settings, so a mode that travelled as a setting would be ignored along with
    /// them and there would be no way back. As a tag it arrives with every state message, five
    /// times a second, and cannot be switched off by the very thing it controls.
    /// </summary>
    internal static class Lobby
    {
        /// <summary>How long without hearing from a host before we fall back to our own setting.</summary>
        private const float HostTimeout = 5f;

        private static LobbyMode remote;
        private static float heardAt = float.NegativeInfinity;

        /// <summary>The mode in force: ours while hosting, the host's while it is talking.</summary>
        public static LobbyMode Mode
        {
            get
            {
                if (NetRole.IsHost)
                {
                    return ChaosPlugin.Settings?.LobbyMode.Value ?? LobbyMode.Shared;
                }

                return Time.unscaledTime - heardAt <= HostTimeout
                    ? remote
                    : ChaosPlugin.Settings?.LobbyMode.Value ?? LobbyMode.Shared;
            }
        }

        public static bool IsPersonal => Mode == LobbyMode.Personal;

        /// <summary>True while a host is actually telling us what mode to be in.</summary>
        public static bool FollowingHost =>
            !NetRole.IsHost && Time.unscaledTime - heardAt <= HostTimeout;

        public static void HeardFromHost(LobbyMode mode)
        {
            if (mode != remote && FollowingHost)
            {
                ChaosPlugin.Logger.LogInfo($"Host switched the session to {mode} mode.");
            }

            remote = mode;
            heardAt = Time.unscaledTime;
        }

        public static void Forget() => heardAt = float.NegativeInfinity;
    }
}
