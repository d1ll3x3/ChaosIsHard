using System;
using EHS;

namespace ChaosIsHard
{
    /// <summary>
    /// Whether we own the server side of the session, which decides how far an effect can
    /// reach. In an offline session FishNet still starts a local server, so offline
    /// behaves as host and gets the full set of effects.
    /// </summary>
    internal static class NetRole
    {
        private const float RefreshInterval = 0.5f;

        private static bool isHost;
        private static float nextRefresh;

        public static bool IsHost
        {
            get
            {
                Refresh();
                return isHost;
            }
        }

        public static string Label
        {
            get
            {
                if (Sync.Lobby.IsPersonal)
                {
                    return IsHost ? "HOST · personal" : "CLIENT · personal";
                }

                return IsHost ? "HOST"
                    : Sync.RemoteParams.Any ? "CLIENT · host's settings"
                    : "CLIENT · local only";
            }
        }

        public static void Invalidate() => nextRefresh = 0f;

        private static void Refresh()
        {
            if (UnityEngine.Time.unscaledTime < nextRefresh)
            {
                return;
            }

            nextRefresh = UnityEngine.Time.unscaledTime + RefreshInterval;

            try
            {
                PlayerRef player = PlayerRef.LocalPlayer;
                if (player != null)
                {
                    isHost = player.IsServerInitialized;
                    return;
                }

                // The manager lives on GameReferences and exists before the player spawns,
                // so it still answers during loading.
                GameplayModifiersManager manager = GameRefs.Modifiers;
                if (manager != null)
                {
                    isHost = manager.IsServerInitialized;
                    return;
                }

                // Nothing resolved: fail safe towards local-only.
                isHost = false;
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not resolve the network role: {ex}");
                isHost = false;
            }
        }
    }
}
