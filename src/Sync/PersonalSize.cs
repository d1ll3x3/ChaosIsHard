using System;
using System.Collections.Generic;
using EHS;
using UnityEngine;

namespace ChaosIsHard.Sync
{
    /// <summary>
    /// Per-player size, for Personal mode.
    ///
    /// The game's own size is one number for the whole session: SyncedSizeMultiplier is a
    /// SyncVar, and ApplySize(PlayerRef) - the only per-player entry point there is - reads
    /// that same number, so there is no way to ask the game to make one player small.
    ///
    /// So this does it directly. Each player scales their own Flippy's root transform, which
    /// is what the game scales too and what makes it a real physics change rather than a
    /// visual one (measured: at 0.35 the world collider bounds go from 0.87x1.63x1.80 to
    /// 0.28x0.19x0.70). Everyone else's copy of that player is scaled the same way from the
    /// size they publish over the mod's own channel, so what you see is what they are.
    ///
    /// Remote players are only simulated on their owner's machine, so scaling their transform
    /// here is for what we see and what we bump into locally. Their own physics is theirs.
    /// </summary>
    internal sealed class PersonalSize
    {
        private const float Epsilon = 0.002f;

        /// <summary>Nothing sensible happens at zero, and the game rejects negatives outright.</summary>
        private const float MinSize = 0.05f;
        private const float MaxSize = 20f;

        /// <summary>
        /// Sizes heard from other players, by local instance id. Cached rather than read
        /// fresh every frame because the channel carries other kinds of message in between,
        /// so a player's own size is only actually on the wire part of the time.
        /// </summary>
        private readonly Dictionary<int, float> heard = new();

        /// <summary>Players we have scaled, so they can be put back when the mode ends.</summary>
        private readonly HashSet<int> scaled = new();

        /// <summary>What this player wants to be. Written by SizeEffect.</summary>
        public float LocalMultiplier { get; private set; } = 1f;

        public bool LocalIsResized => Mathf.Abs(LocalMultiplier - 1f) > Epsilon;

        public void SetLocal(float multiplier)
        {
            LocalMultiplier = Mathf.Clamp(multiplier, MinSize, MaxSize);
        }

        public void ResetLocal() => LocalMultiplier = 1f;

        /// <summary>Records a size published by another player.</summary>
        public void Note(PlayerRef player, float size)
        {
            if (player == null || float.IsNaN(size) || size < MinSize || size > MaxSize)
            {
                return;
            }

            heard[player.GetInstanceID()] = size;
        }

        public void Tick()
        {
            if (!Lobby.IsPersonal)
            {
                Revert();
                return;
            }

            try
            {
                Apply();
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not apply the personal sizes: {ex.Message}");
            }
        }

        /// <summary>Puts everyone back to whatever the game says they should be.</summary>
        public void Revert()
        {
            if (scaled.Count == 0)
            {
                heard.Clear();
                return;
            }

            float session = SessionSize;

            foreach (PlayerRef player in Players())
            {
                if (scaled.Contains(player.GetInstanceID()))
                {
                    Write(player, session);
                }
            }

            scaled.Clear();
            heard.Clear();
            LocalMultiplier = 1f;
        }

        private void Apply()
        {
            int localId = GameRefs.PlayerIdentity;

            // The session multiplier should be 1 in this mode, but it is folded in rather
            // than assumed: if a host left it somewhere else, personal sizes stack on top of
            // it instead of silently cancelling it.
            float session = SessionSize;

            foreach (PlayerRef player in Players())
            {
                int id = player.GetInstanceID();

                // Ours is known directly. Nothing has to come back over the network for our
                // own size to be right, which is what keeps it instant.
                float personal = id == localId
                    ? LocalMultiplier
                    : heard.TryGetValue(id, out float remote) ? remote : 1f;

                Write(player, session * personal);

                if (Mathf.Abs(personal - 1f) > Epsilon)
                {
                    scaled.Add(id);
                }
            }
        }

        private static void Write(PlayerRef player, float target)
        {
            Transform root = player.transform;
            if (root == null)
            {
                return;
            }

            // Only when it has actually drifted: the game rewrites this itself on respawn and
            // whenever its own multiplier changes, and writing every frame regardless would
            // be a fight nobody needs to watch.
            if (Mathf.Abs(root.localScale.x - target) > Epsilon)
            {
                root.localScale = Vector3.one * target;
            }
        }

        /// <summary>The size the game itself is asking for, which everything is built on top of.</summary>
        private static float SessionSize
        {
            get
            {
                GameplayModifiersManager manager = GameRefs.Modifiers;
                float value = manager == null ? 1f : manager.SyncedSizeMultiplier;
                return value <= 0f ? 1f : value;
            }
        }

        private static IEnumerable<PlayerRef> Players()
        {
            var players = PlayerRef.connectedPlayersClient;
            if (players == null)
            {
                yield break;
            }

            for (int i = 0; i < players.Count; i++)
            {
                PlayerRef player = players[i];
                if (player != null)
                {
                    yield return player;
                }
            }
        }
    }
}
