using System;
using EHS;

namespace ChaosIsHard.Effects
{
    internal enum MultiplierKind
    {
        Gravity,
        Size,
        TimeScale,
    }

    /// <summary>Which path a multiplier was written through, so it is undone the same way.</summary>
    internal enum MultiplierChannel
    {
        /// <summary>No viable path, the command has to be rejected.</summary>
        None,

        /// <summary>SetLocalGravityMultiplier. Client-side, never validated.</summary>
        Local,

        /// <summary>SetSynced*Server. Only has an effect while we own the server.</summary>
        Synced,

        /// <summary>RequestSetSynced*. Validated server-side against the streamer whitelist.</summary>
        Requested,

        /// <summary>PersonalSize. Ours alone, and published so the others see it.</summary>
        Personal,
    }

    /// <summary>
    /// Reads and writes GameplayModifiersManager's multipliers.
    ///
    /// Multipliers are absolute values, so reverting is writing back whatever was read at
    /// apply time. Physics.gravity and Time.timeScale are never touched directly: writing
    /// the multiplier and letting the game's own FixedUpdate and RefreshTimeScale recompute
    /// keeps us from fighting the game, or any other mod, over the final value.
    /// </summary>
    internal static class MultiplierChannels
    {
        /// <summary>
        /// Picks the path for this kind of multiplier given who we are and what the user
        /// configured. None means there is no way to apply it and the effect must reject.
        /// </summary>
        public static MultiplierChannel Choose(MultiplierKind kind, HostSyncMode mode, bool isHost)
        {
            bool hasLocalPath = kind == MultiplierKind.Gravity;

            // Everyone for themselves. Size gets its own per-player path and gravity is
            // already local anyway. Time scale has neither and is refused outright: the
            // clock is one thing the whole session has to agree on, and a client that ran
            // its own would just be rubber-banded back by FishNet.
            if (Sync.Lobby.IsPersonal)
            {
                return kind switch
                {
                    MultiplierKind.Size => MultiplierChannel.Personal,
                    MultiplierKind.Gravity => MultiplierChannel.Local,
                    _ => MultiplierChannel.None,
                };
            }

            switch (mode)
            {
                case HostSyncMode.ForceLocal:
                    return hasLocalPath ? MultiplierChannel.Local : MultiplierChannel.None;

                case HostSyncMode.ForceRequest:
                    // As host the request would loop back through our own server anyway,
                    // so the direct call is both equivalent and cheaper.
                    return isHost ? MultiplierChannel.Synced : MultiplierChannel.Requested;

                default:
                    if (isHost)
                    {
                        return MultiplierChannel.Synced;
                    }

                    return hasLocalPath ? MultiplierChannel.Local : MultiplierChannel.None;
            }
        }

        public static float Read(GameplayModifiersManager manager, MultiplierKind kind, MultiplierChannel channel)
        {
            if (channel == MultiplierChannel.Personal)
            {
                return ChaosNetwork.Sizes?.LocalMultiplier ?? 1f;
            }

            if (manager == null)
            {
                return 1f;
            }

            if (kind == MultiplierKind.Gravity && channel == MultiplierChannel.Local)
            {
                return manager.LocalGravityMultiplier;
            }

            return kind switch
            {
                MultiplierKind.Gravity => manager.SyncedGravityMultiplier,
                MultiplierKind.Size => manager.SyncedSizeMultiplier,
                MultiplierKind.TimeScale => manager.SyncedTimeScaleMultiplier,
                _ => 1f,
            };
        }

        public static void Write(GameplayModifiersManager manager, MultiplierKind kind,
            MultiplierChannel channel, float value)
        {
            if (channel == MultiplierChannel.None)
            {
                return;
            }

            // Goes nowhere near the manager: this one is ours alone.
            if (channel == MultiplierChannel.Personal)
            {
                ChaosNetwork.Sizes?.SetLocal(value);
                return;
            }

            if (manager == null)
            {
                return;
            }

            try
            {
                switch (channel)
                {
                    case MultiplierChannel.Local:
                        manager.SetLocalGravityMultiplier(value);
                        break;

                    case MultiplierChannel.Synced:
                        WriteSynced(manager, kind, value);
                        break;

                    case MultiplierChannel.Requested:
                        WriteRequest(manager, kind, value);
                        break;
                }
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not write the {kind} multiplier through {channel}: {ex}");
            }
        }

        private static void WriteSynced(GameplayModifiersManager manager, MultiplierKind kind, float value)
        {
            switch (kind)
            {
                case MultiplierKind.Gravity:
                    manager.SetSyncedGravityMultiplierServer(value);
                    break;

                case MultiplierKind.Size:
                    manager.SetSyncedSizeMultiplierServer(value);
                    // The SyncVar callback most likely does this already, but calling it is
                    // idempotent and cheap, and it makes the effect independent of that.
                    manager.ApplySizeToCurrentPlayers();
                    break;

                case MultiplierKind.TimeScale:
                    manager.SetSyncedTimeScaleMultiplierServer(value);
                    manager.RefreshTimeScale();
                    break;
            }
        }

        private static void WriteRequest(GameplayModifiersManager manager, MultiplierKind kind, float value)
        {
            switch (kind)
            {
                case MultiplierKind.Gravity:
                    manager.RequestSetSyncedGravityMultiplier(value);
                    break;

                case MultiplierKind.Size:
                    manager.RequestSetSyncedSizeMultiplier(value);
                    break;

                case MultiplierKind.TimeScale:
                    manager.RequestSetSyncedTimeScaleMultiplier(value);
                    break;
            }
        }
    }
}
