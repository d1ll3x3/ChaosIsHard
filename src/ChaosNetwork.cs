using System;
using ChaosIsHard.Effects;
using EHS;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace ChaosIsHard
{
    /// <summary>
    /// Carries the host's state to the clients, so the effects the game does not replicate
    /// still reach everybody.
    ///
    /// Two earlier designs failed and both failures shaped this one.
    ///
    /// A custom FishNet broadcast could not be sent at all: FishNet generates a serializer
    /// per broadcast type at compile time, so a type declared in the mod has none. Riding on
    /// the game's SteamAuthBroadcast got further but died on the receiving end, because
    /// Il2CppInterop cannot build a native thunk for a delegate taking a non-blittable struct
    /// ("non-blittable struct which is not supported" in the log). Anything callback-shaped
    /// hits that wall, so this polls instead of registering a handler.
    ///
    /// It also publishes *state* rather than events. An apply/stop pair can be lost or
    /// coalesced, and a lost stop leaves a client stuck with an effect forever. A mask of
    /// what is currently on is self-healing: the next update corrects whatever was missed.
    ///
    /// The carrier is PlayerNetworked.LookDirectionSyncVar, a Vector3 SyncVar whose only
    /// consumer in the game is the troll mode look debug overlay. Three floats is exactly
    /// what this needs:
    ///
    ///   x  Tag + a bitmask of the effects the host has active
    ///   y  the host's spin fix
    ///   z  the host's weight influence
    ///
    /// The tag matters. A client reads this off every player it can see, including its own,
    /// and an untouched SyncVar is (0,0,0) — which without a tag is a perfectly valid "host
    /// has nothing on, both influences are zero" and would fight the real value. Adding a
    /// constant floor makes an untouched one impossible to misread.
    ///
    /// Both have to stay inside a float32's exact integer range, which is 2^24. That is why
    /// only the effects the game does not replicate get a bit: fifteen of them, so the tag
    /// sits well clear at 2^20 and the sum is always exact.
    ///
    /// Magnitudes and durations are not sent. Clients start and stop from the mask and use
    /// their own configured magnitude, which is the same trade the size side effects already
    /// make. The two influence values *are* sent because they are the ones that have to match
    /// exactly for the physics to feel the same.
    /// </summary>
    internal static class ChaosNetwork
    {
        /// <summary>Floor added to x so an untouched SyncVar can never look like a message.</summary>
        private const int Tag = 1 << 20;

        /// <summary>Beyond this the mask and the tag stop being exact in a float32.</summary>
        private const int MaxSyncableEffects = 20;

        private const float PublishInterval = 0.2f;

        /// <summary>
        /// The effects that need carrying, in a fixed order. Built once: the bit index has to
        /// mean the same thing on both machines, and the catalog is identical in both.
        /// </summary>
        private static readonly EffectDef[] Syncable = BuildSyncable();

        private static float nextPublishAt;

        public static float RemoteSpinInfluence { get; private set; }
        public static float RemoteWeightInfluence { get; private set; }
        public static bool HasRemoteInfluences { get; private set; }

        private static EffectDef[] BuildSyncable()
        {
            var list = new System.Collections.Generic.List<EffectDef>();

            foreach (EffectDef def in EffectCatalog.All)
            {
                // The ones the game replicates itself are left out: the clients already see
                // those, and applying them again would double them up.
                if (def.AlreadyNetworked)
                {
                    continue;
                }

                if (list.Count == MaxSyncableEffects)
                {
                    ChaosPlugin.Logger.LogWarning(
                        $"More than {MaxSyncableEffects} effects need syncing, so '{def.Id}' and " +
                        "anything after it will stay on the host. The mask would stop being exact.");
                    break;
                }

                list.Add(def);
            }

            var ids = new string[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                ids[i] = list[i].Id;
            }

            ChaosPlugin.Logger.LogInfo(
                $"Synced to clients over the state channel ({ids.Length}): {string.Join(", ", ids)}. " +
                "The rest ride the game's own SyncVars.");

            return list.ToArray();
        }

        public static void Tick(EffectRunner runner)
        {
            if (Time.unscaledTime < nextPublishAt)
            {
                return;
            }

            nextPublishAt = Time.unscaledTime + PublishInterval;

            if (NetRole.IsHost)
            {
                Publish(runner);
                return;
            }

            Consume(runner);
        }

        /// <summary>Writes the host's state where every client can read it.</summary>
        private static void Publish(EffectRunner runner)
        {
            PlayerNetworked networked = GameRefs.LocalPlayer?.PlayerNetworked;
            if (networked?.LookDirectionSyncVar == null)
            {
                return;
            }

            int mask = 0;

            for (int i = 0; i < Syncable.Length; i++)
            {
                if (runner.IsActive(Syncable[i].Id))
                {
                    mask |= 1 << i;
                }
            }

            var state = new Vector3(
                Tag + mask,
                ChaosPlugin.Settings.SizeSpinInfluence.Value,
                ChaosPlugin.Settings.SizeWeightInfluence.Value);

            try
            {
                networked.LookDirectionSyncVar.Value = state;
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not publish the effect state: {ex.Message}");
            }
        }

        /// <summary>
        /// Reads the host's state and brings the local effects in line with it.
        ///
        /// Every visible player is checked rather than just one, because a client has no
        /// reliable handle on which PlayerRef belongs to the host. Only the host ever writes
        /// a tagged value, so whoever it comes from, it came from the host.
        /// </summary>
        private static void Consume(EffectRunner runner)
        {
            if (!TryReadState(out Vector3 state))
            {
                return;
            }

            RemoteSpinInfluence = state.y;
            RemoteWeightInfluence = state.z;
            HasRemoteInfluences = true;

            int mask = Mathf.RoundToInt(state.x) - Tag;

            // Compared against what is actually running, not against the last mask seen. That
            // is what makes it self-healing: a missed update, a panic key pressed on the
            // client, an effect that failed to apply, all get corrected on the next pass
            // instead of leaving the two sides drifted apart for good.
            for (int i = 0; i < Syncable.Length; i++)
            {
                bool wanted = (mask & (1 << i)) != 0;

                if (wanted == runner.IsActive(Syncable[i].Id))
                {
                    continue;
                }

                ChaosCommandQueue.Enqueue(new ChaosCommand(Syncable[i].Id, "host", stop: !wanted));
            }
        }

        private static bool TryReadState(out Vector3 state)
        {
            state = Vector3.zero;

            try
            {
                // The backing field, not the IReadOnlyList property: the interop's version of
                // that interface exposes neither Count nor an indexer.
                var players = PlayerRef.connectedPlayersClient;
                if (players == null)
                {
                    return false;
                }

                for (int i = 0; i < players.Count; i++)
                {
                    PlayerRef player = players[i];
                    SyncVar<Vector3> syncVar = player?.PlayerNetworked?.LookDirectionSyncVar;

                    if (syncVar == null)
                    {
                        continue;
                    }

                    Vector3 candidate = syncVar.Value;

                    // Only the host writes a tagged whole number with sane influences beside
                    // it. An untouched SyncVar is zero and a real look direction is a unit
                    // vector, so neither can be mistaken for a message.
                    float mask = candidate.x - Tag;

                    if (mask < 0f || mask >= (1 << MaxSyncableEffects) ||
                        !Mathf.Approximately(mask, Mathf.Round(mask)) ||
                        candidate.y < 0f || candidate.y > 10f ||
                        candidate.z < 0f || candidate.z > 10f)
                    {
                        continue;
                    }

                    state = candidate;
                    return true;
                }
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not read the host's effect state: {ex.Message}");
            }

            return false;
        }

        /// <summary>Dropped on a scene change: the host's state is republished within a tick.</summary>
        public static void Reset() => HasRemoteInfluences = false;
    }
}
