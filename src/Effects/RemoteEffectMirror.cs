using System.Collections.Generic;
using EHS;
using UnityEngine;

namespace ChaosIsHard.Effects
{
    /// <summary>An effect a client can tell is running because the host synced its value.</summary>
    public sealed class MirroredEffect
    {
        internal string Display;
        internal float StartedAt;
        internal float AssumedDuration;

        public string Label => Display;

        public float Elapsed => Time.unscaledTime - StartedAt;

        /// <summary>
        /// Approximate: the client cannot know the host's configured duration, so it uses
        /// its own for the same effect. The overlay marks these with a ~ for that reason.
        /// </summary>
        public float Remaining => Mathf.Max(0f, AssumedDuration - Elapsed);

        public float Progress =>
            AssumedDuration <= 0f ? 1f : Mathf.Clamp01(Remaining / AssumedDuration);
    }

    /// <summary>
    /// Shows the host's effects on a client's HUD.
    ///
    /// There is no networking in the mod. What makes this work is that size, gravity and
    /// time scale are already SyncVars on GameplayModifiersManager: when the host changes
    /// one, every client's copy changes too. So a client just watches those three values
    /// and reports what it sees.
    ///
    /// Effects that are purely local to the host (break, freeze, the control ones) leave no
    /// synced trace and cannot be mirrored this way.
    /// </summary>
    public sealed class RemoteEffectMirror
    {
        private const float Epsilon = 0.001f;

        private readonly ChaosSettings settings;
        private readonly List<MirroredEffect> active = new();

        /// <summary>Last synced value seen per multiplier, to spot the moment it changes.</summary>
        private readonly Dictionary<MultiplierKind, float> lastSeen = new();

        /// <summary>Which mirrored entry each multiplier currently owns, so it can be replaced.</summary>
        private readonly Dictionary<MultiplierKind, MirroredEffect> owners = new();

        public IReadOnlyList<MirroredEffect> Active => active;

        internal RemoteEffectMirror(ChaosSettings settings)
        {
            this.settings = settings;
        }

        public void Tick()
        {
            // As host we run the real effects, so mirroring would show everything twice. In
            // Personal mode there is nothing to mirror either: the host's effects are the
            // host's alone and never reach the synced multipliers this watches.
            if (NetRole.IsHost || Sync.Lobby.IsPersonal)
            {
                Clear();
                return;
            }

            GameplayModifiersManager manager = GameRefs.Modifiers;
            if (manager == null)
            {
                Clear();
                return;
            }

            Observe(MultiplierKind.Size, manager.SyncedSizeMultiplier, "tiny", "huge");
            Observe(MultiplierKind.Gravity, manager.SyncedGravityMultiplier, "gravity_low", "gravity_high");
            Observe(MultiplierKind.TimeScale, manager.SyncedTimeScaleMultiplier, "slowmo", "speedup");

            for (int i = active.Count - 1; i >= 0; i--)
            {
                if (active[i].Remaining <= 0f)
                {
                    active.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// Starts mirroring when a multiplier leaves 1, stops when it comes back. Which
        /// effect it is comes from the direction it moved.
        /// </summary>
        private void Observe(MultiplierKind kind, float value, string belowOne, string aboveOne)
        {
            if (lastSeen.TryGetValue(kind, out float previous) && Mathf.Approximately(previous, value))
            {
                return;
            }

            lastSeen[kind] = value;

            Remove(kind);

            if (Mathf.Abs(value - 1f) <= Epsilon)
            {
                return;
            }

            string id = value < 1f ? belowOne : aboveOne;
            if (!EffectCatalog.ById.TryGetValue(id, out EffectDef def))
            {
                return;
            }

            var entry = new MirroredEffect
            {
                Display = def.Display,
                StartedAt = Time.unscaledTime,
                AssumedDuration = settings.Effects[id].Duration?.Value ?? def.DefaultDuration,
            };

            active.Add(entry);
            owners[kind] = entry;
        }

        private void Remove(MultiplierKind kind)
        {
            if (owners.TryGetValue(kind, out MirroredEffect existing))
            {
                active.Remove(existing);
                owners.Remove(kind);
            }
        }

        private void Clear()
        {
            if (active.Count == 0 && lastSeen.Count == 0)
            {
                return;
            }

            active.Clear();
            owners.Clear();
            lastSeen.Clear();
        }
    }
}
