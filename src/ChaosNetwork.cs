using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using ChaosIsHard.Effects;
using ChaosIsHard.Sync;
using EHS;
using FishNet.Object.Synchronizing;
using UnityEngine;

namespace ChaosIsHard
{
    /// <summary>
    /// Carries the host's state to the clients, so what the game does not replicate still
    /// reaches everybody.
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
    /// coalesced, and a lost stop leaves a client stuck with an effect forever. Publishing
    /// what is currently true is self-healing: the next update corrects whatever was missed.
    ///
    /// The carrier is PlayerNetworked.LookDirectionSyncVar, a Vector3 SyncVar whose only
    /// consumer in the game is the troll mode look debug overlay. Three floats is not much,
    /// so two kinds of message take turns over it, told apart by the whole number in x:
    ///
    ///   SharedTag   + bitmask   y = spin fix       z = weight influence
    ///   PersonalTag + bitmask   y = spin fix       z = weight influence
    ///   ParamTag    + hash20    y = value          z = 1 when the value is unset
    ///   SelfTag                 y = my own size    z = reserved
    ///
    /// The tags matter. A client reads this off every player it can see, including its own,
    /// and an untouched SyncVar is (0,0,0) - which without a tag is a perfectly valid
    /// message and would fight the real one. A real look direction is a unit vector, so a
    /// number this large cannot be one either.
    ///
    /// The session mode is the difference between the first two tags rather than a field or
    /// a synced setting. In Personal mode a client ignores the host's settings, so a mode
    /// that travelled as a setting would be ignored along with them and there would be no
    /// way back. As a tag it arrives with every state message and cannot be switched off by
    /// the very thing it controls.
    ///
    /// SelfTag is the one message a client sends. Everything else is host to client.
    ///
    /// Everything stays inside a float32's exact integer range of 2^24: each tag is a
    /// multiple of 2^20 and every payload is 20 bits.
    /// </summary>
    internal static class ChaosNetwork
    {
        private const int TagSize = 1 << 20;

        /// <summary>Floor for an effect-state message, in each of the two session modes.</summary>
        private const int SharedTag = 1 * TagSize;
        private const int PersonalTag = 4 * TagSize;

        /// <summary>Floor for a parameter message.</summary>
        private const int ParamTag = 2 * TagSize;

        /// <summary>Floor for a player's own state. The only message a client sends.</summary>
        private const int SelfTag = 3 * TagSize;

        /// <summary>Beyond this the mask and the tag stop being exact in a float32.</summary>
        private const int MaxSyncableEffects = 20;

        /// <summary>
        /// Half of what it used to be, because the two kinds of message take turns: the
        /// effect state still goes out every 0.2s, and a parameter goes out in between.
        /// </summary>
        private const float PublishInterval = 0.1f;

        /// <summary>
        /// The effects that need carrying, in a fixed order. Built once: the bit index has to
        /// mean the same thing on both machines, and the catalog is identical in both.
        /// </summary>
        private static readonly EffectDef[] Syncable = BuildSyncable();

        /// <summary>
        /// Parameters the host has just changed, sent before the background sweep gets to
        /// them so moving a value in the menu reaches the lobby in a tick rather than in a
        /// full cycle.
        /// </summary>
        private static readonly Queue<int> Urgent = new();
        private static readonly HashSet<int> Queued = new();

        private static float nextPublishAt;
        private static bool publishParamNext;
        private static int sweepIndex;

        private static Vector3 lastConsumed = new(float.NaN, 0f, 0f);
        private static float lastHostHeardAt;
        private static LobbyMode lastMode = LobbyMode.Shared;
        private static bool writeChecked;

        /// <summary>How long without a host message before the overrides are dropped.</summary>
        private const float HostTimeout = 5f;

        public static float RemoteSpinInfluence { get; private set; }
        public static float RemoteWeightInfluence { get; private set; }
        public static bool HasRemoteInfluences { get; private set; }

        /// <summary>Set once by ChaosBehaviour, which owns it.</summary>
        public static PersonalSize Sizes { get; set; }

        /// <summary>
        /// Starts watching for local edits. Every change to a synced setting is queued so it
        /// goes out at once, which also covers loading a preset: that changes dozens of
        /// entries and each one lands in the queue.
        /// </summary>
        public static void Start(ChaosSettings settings)
        {
            SyncedParams.Rebuild(settings);

            settings.SettingChanged += key =>
            {
                int hash = SyncedParams.HashOf(key);

                if (Queued.Add(hash))
                {
                    Urgent.Enqueue(hash);
                }
            };
        }

        private static EffectDef[] BuildSyncable()
        {
            var list = new List<EffectDef>();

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
            bool host = NetRole.IsHost;

            if (host)
            {
                // Nothing on top of our own settings while we are the one deciding them.
                RemoteParams.Clear();
                HasRemoteInfluences = false;
                Lobby.Forget();
            }
            else
            {
                // Our own edits are nobody's business while we are not the host, and the
                // queue would otherwise just sit there filling up with them.
                if (Urgent.Count > 0)
                {
                    Urgent.Clear();
                    Queued.Clear();
                }

                // Read every frame rather than on a timer: the host cycles through several
                // kinds of message and a client sampling on its own schedule would miss most
                // of them.
                Consume(runner);

                if (RemoteParams.Any && Time.unscaledTime - lastHostHeardAt > HostTimeout)
                {
                    RemoteParams.Clear();
                    HasRemoteInfluences = false;
                }
            }

            HandleModeChange(runner);

            // Everyone reads everyone's size, host included: in Personal mode the host is
            // just another player as far as size goes.
            ConsumeSizes();

            if (Time.unscaledTime >= nextPublishAt)
            {
                nextPublishAt = Time.unscaledTime + PublishInterval;
                Publish(runner, host);
            }
        }

        /// <summary>
        /// Wipes the slate when the session changes mode.
        ///
        /// Switching to Personal stops the reconciler, so anything the host had put on a
        /// client would sit there with nobody left to take it off. Switching either way also
        /// makes the settings we were handed meaningless. Everything applied is dropped and
        /// rebuilt from whatever the new mode says, which costs one flicker and is the only
        /// way to be sure nothing is stranded.
        /// </summary>
        private static void HandleModeChange(EffectRunner runner)
        {
            LobbyMode mode = Lobby.Mode;
            if (mode == lastMode)
            {
                return;
            }

            lastMode = mode;

            ChaosPlugin.Logger.LogInfo($"Session is now in {mode} mode. Clearing what was applied.");

            runner.RevertAll("session mode changed");
            RemoteParams.Clear();
            Sizes?.Revert();
            HasRemoteInfluences = false;
        }

        /// <summary>
        /// Writes our state where the others can read it.
        ///
        /// A host cycles: the effect state, then either a setting (Shared) or its own size
        /// (Personal). A client only ever publishes its own size, and only in Personal mode.
        /// </summary>
        private static void Publish(EffectRunner runner, bool host)
        {
            bool personal = Lobby.IsPersonal;

            if (!host && !personal)
            {
                return;
            }

            PlayerNetworked networked = GameRefs.LocalPlayer?.PlayerNetworked;
            if (networked?.LookDirectionSyncVar == null)
            {
                return;
            }

            Vector3? state;

            if (!host)
            {
                state = SelfState();
            }
            else
            {
                publishParamNext = !publishParamNext;

                if (!publishParamNext)
                {
                    state = EffectState(runner, personal);
                }
                else if (personal)
                {
                    state = SelfState();
                }
                else
                {
                    // The tuning catalog grows once a live asset has been seen, so the
                    // parameter list has to be able to grow with it.
                    SyncedParams.Rebuild(ChaosPlugin.Settings);
                    state = NextParam();
                }
            }

            if (state == null)
            {
                return;
            }

            try
            {
                networked.LookDirectionSyncVar.Value = state.Value;
                VerifyWrite(networked, state.Value, host);
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not publish the state: {ex.Message}");
            }
        }

        /// <summary>
        /// Checks the write actually landed, once, and says so if it did not.
        ///
        /// A client writing its own SyncVar is the one thing here that depends on how the
        /// game set the write permission up, and it cannot be read out of the interop. If
        /// FishNet refuses it, personal sizes still look right to their owner and simply
        /// never reach anybody else - which is a confusing way to fail, so it gets a line in
        /// the log rather than nothing at all.
        /// </summary>
        private static void VerifyWrite(PlayerNetworked networked, Vector3 written, bool host)
        {
            if (writeChecked)
            {
                return;
            }

            writeChecked = true;

            if (networked.LookDirectionSyncVar.Value == written)
            {
                return;
            }

            ChaosPlugin.Logger.LogWarning(
                "Writing to LookDirectionSyncVar did not stick" +
                (host ? "." : ", so this client cannot publish its own state. Personal sizes " +
                        "will look right here but stay invisible to everyone else."));
        }

        private static Vector3 EffectState(EffectRunner runner, bool personal)
        {
            int mask = 0;

            // In Personal mode nobody applies this mask, but the message still goes out: its
            // tag is how everyone knows which mode the session is in.
            for (int i = 0; i < Syncable.Length; i++)
            {
                if (runner.IsActive(Syncable[i].Id))
                {
                    mask |= 1 << i;
                }
            }

            return new Vector3(
                (personal ? PersonalTag : SharedTag) + mask,
                ChaosPlugin.Settings.SizeSpinInfluence.Value,
                ChaosPlugin.Settings.SizeWeightInfluence.Value);
        }

        private static Vector3 SelfState() =>
            new(SelfTag, Sizes?.LocalMultiplier ?? 1f, 0f);

        /// <summary>
        /// The next parameter to send: anything just edited first, then a steady sweep over
        /// the whole list.
        ///
        /// The sweep is what makes this converge. A client that joined late, missed a
        /// message or had the mod reloaded ends up with the host's values within one cycle
        /// without anyone having to notice that it went wrong.
        /// </summary>
        private static Vector3? NextParam()
        {
            ConfigEntryBase entry = null;

            while (Urgent.Count > 0 && entry == null)
            {
                int hash = Urgent.Dequeue();
                Queued.Remove(hash);
                entry = SyncedParams.Find(hash);
            }

            if (entry == null)
            {
                if (SyncedParams.Count == 0)
                {
                    return null;
                }

                sweepIndex = (sweepIndex + 1) % SyncedParams.Count;
                entry = SyncedParams.At(sweepIndex);
            }

            float value = SyncedParams.Encode(entry, out bool unset);

            return new Vector3(
                ParamTag + SyncedParams.HashOf(SyncedParams.KeyOf(entry)),
                value,
                unset ? 1f : 0f);
        }

        /// <summary>
        /// Reads the host's state and brings this machine in line with it.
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

            lastHostHeardAt = Time.unscaledTime;

            if (Tag(state) == ParamTag)
            {
                // Only when it actually changed: the same message is on the wire for a whole
                // publish interval and a client reads it every frame.
                if (state != lastConsumed)
                {
                    lastConsumed = state;
                    ConsumeParam(state);
                }

                return;
            }

            bool personal = Tag(state) == PersonalTag;
            Lobby.HeardFromHost(personal ? LobbyMode.Personal : LobbyMode.Shared);

            if (personal)
            {
                // Everyone for themselves: the host's effects are the host's business, and
                // so are the influences that go with them.
                HasRemoteInfluences = false;
                return;
            }

            RemoteSpinInfluence = state.y;
            RemoteWeightInfluence = state.z;
            HasRemoteInfluences = true;

            int mask = Mathf.RoundToInt(state.x) - SharedTag;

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

        private static void ConsumeParam(Vector3 state)
        {
            SyncedParams.Rebuild(ChaosPlugin.Settings);

            int hash = Mathf.RoundToInt(state.x) - ParamTag;
            ConfigEntryBase entry = SyncedParams.Find(hash);

            if (entry == null)
            {
                // A setting this build does not have. Nothing to do, and nothing wrong: the
                // host may simply be running a newer version.
                return;
            }

            RemoteParams.Set(SyncedParams.KeyOf(entry), state.y, state.z >= 0.5f);
        }

        /// <summary>
        /// Picks up everyone's published size, our own included, and hands it to PersonalSize.
        ///
        /// Runs on host and client alike and every frame, because the channel carries other
        /// things in between: a player's size is only actually on the wire part of the time,
        /// so what is read here is remembered rather than sampled.
        /// </summary>
        private static void ConsumeSizes()
        {
            if (Sizes == null || !Lobby.IsPersonal)
            {
                return;
            }

            try
            {
                var players = PlayerRef.connectedPlayersClient;
                if (players == null)
                {
                    return;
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

                    if (Tag(candidate) == SelfTag && IsMessage(candidate))
                    {
                        Sizes.Note(player, candidate.y);
                    }
                }
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not read the published sizes: {ex.Message}");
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

                    // Sizes are published by everybody, so they are not evidence of a host
                    // and are picked up separately.
                    if (Tag(candidate) != SelfTag && IsMessage(candidate))
                    {
                        state = candidate;
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not read the host's state: {ex.Message}");
            }

            return false;
        }

        /// <summary>Which kind of message this is, or 0 when it is not one of ours.</summary>
        private static int Tag(Vector3 candidate)
        {
            if (candidate.x < TagSize || candidate.x >= (PersonalTag + TagSize))
            {
                return 0;
            }

            return Mathf.FloorToInt(candidate.x / TagSize) * TagSize;
        }

        /// <summary>
        /// Whether this Vector3 is one of ours. An untouched SyncVar is zero and a real look
        /// direction is a unit vector, so neither can reach the tags.
        /// </summary>
        private static bool IsMessage(Vector3 candidate)
        {
            int tag = Tag(candidate);
            if (tag == 0)
            {
                return false;
            }

            float payload = candidate.x - tag;

            if (!Mathf.Approximately(payload, Mathf.Round(payload)) || payload < 0f)
            {
                return false;
            }

            switch (tag)
            {
                case ParamTag:
                    return payload <= SyncedParams.HashMask &&
                           !float.IsNaN(candidate.y) && !float.IsInfinity(candidate.y);

                case SelfTag:
                    return candidate.y > 0f && candidate.y <= 100f;

                default:
                    return payload < (1 << MaxSyncableEffects) &&
                           candidate.y >= 0f && candidate.y <= 10f &&
                           candidate.z >= 0f && candidate.z <= 10f;
            }
        }

        /// <summary>Dropped on a scene change: the host's state is republished within a tick.</summary>
        public static void Reset()
        {
            HasRemoteInfluences = false;
            lastConsumed = new Vector3(float.NaN, 0f, 0f);
            Lobby.Forget();
        }
    }
}
