using System;
using System.Collections.Generic;
using ChaosIsHard.Sync;
using EHS;
using UnityEngine;

namespace ChaosIsHard.Effects
{
    public sealed class ActiveEffect
    {
        internal IChaosEffect Effect;
        internal EffectDef Def;
        internal EffectContext Ctx;

        internal float StartedAt;
        internal float EndsAt;

        public string Display => Def.Display;
        public string Id => Def.Id;

        /// <summary>Challenge-mode effects never expire on their own.</summary>
        public bool IsPermanent => float.IsPositiveInfinity(EndsAt);

        public float Remaining => IsPermanent ? float.PositiveInfinity : Mathf.Max(0f, EndsAt - Time.unscaledTime);

        public float Progress
        {
            get
            {
                if (IsPermanent)
                {
                    return 1f;
                }

                float total = EndsAt - StartedAt;
                return total <= 0f ? 0f : Mathf.Clamp01(Remaining / total);
            }
        }
    }

    /// <summary>
    /// Owns the active effects: timing, conflicts and every path back to a clean state.
    ///
    /// All timers use unscaled time. The time scale effects change Time.timeScale, and on
    /// scaled time a 0.5x slow motion set to 8 seconds would run for 16 real ones and feed
    /// back into itself.
    /// </summary>
    public sealed class EffectRunner
    {
        private const float VerificationDelay = 0.5f;

        /// <summary>How long the player may be missing before effects are torn down.</summary>
        private const float MissingPlayerGrace = 3f;

        private sealed class PendingVerification
        {
            public ActiveEffect Active;
            public float DueAt;
        }

        private readonly Dictionary<string, IChaosEffect> effects = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> cooldowns = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<ActiveEffect> active = new();
        private readonly List<PendingVerification> pending = new();

        private readonly ChaosSettings settings;

        private float playerMissingSince = -1f;
        private int lastSceneHandle;

        public EffectRunner(ChaosSettings settings)
        {
            this.settings = settings;
            lastSceneHandle = GameRefs.SceneHandle;

            foreach (EffectDef def in EffectCatalog.All)
            {
                effects[def.Id] = def.Create();
            }
        }

        public IReadOnlyList<ActiveEffect> Active => active;

        /// <summary>Set when a command is rejected, so the overlay can say why.</summary>
        public string LastMessage { get; private set; } = string.Empty;

        public float LastMessageAt { get; private set; } = float.NegativeInfinity;

        public ChaosCommandResult Trigger(in ChaosCommand cmd)
        {
            ChaosCommandResult result = Run(cmd);
            ChaosCommandQueue.RaiseCompleted(cmd, result);
            return result;
        }

        private ChaosCommandResult Run(in ChaosCommand cmd)
        {
            if (!EffectCatalog.ById.TryGetValue(cmd.EffectId, out EffectDef def))
            {
                return Reject(ChaosCommandResult.RejectedUnknownEffect, $"Unknown effect '{cmd.EffectId}'");
            }

            EffectOptions options = settings.Effects[def.Id];

            if (!Synced.Value(options.Enabled))
            {
                return Reject(ChaosCommandResult.RejectedDisabled, $"{def.Display} is disabled");
            }

            if (def.Scope == EffectScope.SharedAsset && !Synced.Value(settings.AllowSharedAssetEffects))
            {
                return Reject(ChaosCommandResult.RejectedDisabled,
                    $"{def.Display} needs General.AllowSharedAssetEffects");
            }

            bool challenge = Synced.Value(settings.ChallengeMode);

            ActiveEffect existing = Find(def.Id);

            // An explicit stop from the host. It is never a toggle: a message that went
            // missing would otherwise leave the two sides inverted from then on.
            if (cmd.Stop)
            {
                if (existing == null)
                {
                    return ChaosCommandResult.Applied;
                }

                active.Remove(existing);
                RevertOne(existing, "stopped by the host");
                LastMessage = $"{def.Display} off";
                LastMessageAt = Time.unscaledTime;
                return ChaosCommandResult.Applied;
            }

            if (existing != null)
            {
                // In challenge mode the key is a switch: the effect is already on, so this
                // press turns it off.
                if (challenge)
                {
                    active.Remove(existing);
                    RevertOne(existing, "toggled off");
                    LastMessage = $"{def.Display} off";
                    LastMessageAt = Time.unscaledTime;
                    return ChaosCommandResult.Applied;
                }

                return Retrigger(existing, cmd);
            }

            if (cooldowns.TryGetValue(def.Id, out float readyAt) && Time.unscaledTime < readyAt)
            {
                return Reject(ChaosCommandResult.RejectedCooldown, $"{def.Display} on cooldown");
            }

            if (GameRefs.LocalPlayer == null)
            {
                return Reject(ChaosCommandResult.RejectedState, "No player in the scene");
            }

            if (GameRefs.IsBusy)
            {
                return Reject(ChaosCommandResult.RejectedState, $"{def.Display} skipped, game is paused");
            }

            IChaosEffect effect = effects[def.Id];

            var ctx = new EffectContext
            {
                Duration = cmd.DurationOverride ?? Synced.Value(options.Duration),
                Magnitude = cmd.MagnitudeOverride ?? Synced.Value(options.Magnitude, def.DefaultMagnitude),
                Source = cmd.Source,
                PlayerIdentity = GameRefs.PlayerIdentity,
            };

            if (!effect.Prepare(ctx, out ChaosCommandResult reject))
            {
                return Reject(reject, ctx.RejectReason ?? RejectMessage(def, reject));
            }

            // Conflicting effects are reverted in full before the new one applies, never
            // the other way round, so their snapshots cannot nest.
            RevertGroup(def.Group, def.Id);

            try
            {
                effect.Apply(ctx);
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Error applying {def.Id}: {ex}");
                LastMessage = $"{def.Display} failed, see the log";
                LastMessageAt = Time.unscaledTime;
                return ChaosCommandResult.RejectedState;
            }

            cooldowns[def.Id] = Time.unscaledTime + Synced.Value(settings.GlobalCooldown);

            // Instant effects have nothing to keep track of. A zero duration means the same
            // thing, except in challenge mode where nothing is meant to expire.
            // A mirrored effect is always tracked, whatever its local duration says: it has to
            // stay in the active list so the reconciler can see it and stop asking for it.
            if (def.Instant || (ctx.Duration <= 0f && !challenge && cmd.Source != "host"))
            {
                LastMessage = def.Display;
                LastMessageAt = Time.unscaledTime;
                return ChaosCommandResult.Applied;
            }

            var entry = new ActiveEffect
            {
                Effect = effect,
                Def = def,
                Ctx = ctx,
                StartedAt = Time.unscaledTime,

                // An effect mirrored from the host runs until the host stops it. Letting the
                // client's own timer expire it would end it early whenever the two had
                // different durations configured.
                EndsAt = challenge || cmd.Source == "host"
                    ? float.PositiveInfinity
                    : Time.unscaledTime + ctx.Duration,
            };

            active.Add(entry);

            if (ctx.NeedsVerification && effect is IVerifiableEffect)
            {
                pending.Add(new PendingVerification
                {
                    Active = entry,
                    DueAt = Time.unscaledTime + VerificationDelay,
                });
            }

            ChaosPlugin.Logger.LogInfo(
                $"{def.Id} applied {(challenge ? "until turned off" : $"for {ctx.Duration:0.#}s")} " +
                $"(source={ctx.Source}, role={NetRole.Label})");

            return ChaosCommandResult.Applied;
        }

        private ChaosCommandResult Retrigger(ActiveEffect entry, in ChaosCommand cmd)
        {
            float duration = cmd.DurationOverride ?? entry.Ctx.Duration;

            switch (Synced.Value(settings.Retrigger))
            {
                case RetriggerMode.Ignore:
                    return ChaosCommandResult.RejectedCooldown;

                case RetriggerMode.Extend:
                    entry.EndsAt += duration;
                    return ChaosCommandResult.Extended;

                default:
                    // Refresh: only the timer moves. Applying again would overwrite the
                    // snapshot with values the effect itself already changed.
                    entry.StartedAt = Time.unscaledTime;
                    entry.EndsAt = Time.unscaledTime + duration;
                    return ChaosCommandResult.Refreshed;
            }
        }

        public void Tick()
        {
            float now = Time.unscaledTime;

            HandleSceneChange();
            HandlePlayerChange();
            HandleVerifications(now);
            HandleChallengeModeOff(now);

            for (int i = active.Count - 1; i >= 0; i--)
            {
                ActiveEffect entry = active[i];

                if (now >= entry.EndsAt)
                {
                    active.RemoveAt(i);
                    RevertOne(entry, "expired");
                    continue;
                }

                try
                {
                    entry.Effect.Tick(entry.Ctx);
                }
                catch (Exception ex)
                {
                    ChaosPlugin.Logger.LogError($"Error ticking {entry.Def.Id}: {ex}");
                }
            }
        }

        /// <summary>
        /// Physics half of the tick. Expiry stays in Tick so nothing is ever reverted from
        /// inside the physics step.
        /// </summary>
        public void FixedTick()
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                ActiveEffect entry = active[i];

                try
                {
                    entry.Effect.FixedTick(entry.Ctx);
                }
                catch (Exception ex)
                {
                    ChaosPlugin.Logger.LogError($"Error in the physics tick of {entry.Def.Id}: {ex}");
                }
            }
        }

        /// <summary>
        /// Gives permanent effects an end time again when challenge mode is switched off,
        /// so turning it off cannot strand an effect that would otherwise never expire.
        /// </summary>
        private void HandleChallengeModeOff(float now)
        {
            if (Synced.Value(settings.ChallengeMode))
            {
                return;
            }

            foreach (ActiveEffect entry in active)
            {
                if (entry.IsPermanent)
                {
                    entry.StartedAt = now;
                    entry.EndsAt = now + Mathf.Max(0.5f, entry.Ctx.Duration);
                }
            }
        }

        /// <summary>Reverts everything. Safe to call with dead references.</summary>
        public void RevertAll(string reason)
        {
            int count = active.Count;

            // Reverse order, so effects come off in the opposite order they went on.
            for (int i = active.Count - 1; i >= 0; i--)
            {
                RevertOne(active[i], reason);
            }

            active.Clear();
            pending.Clear();

            // Unconditional, ignoring the reference count: if an effect died without
            // releasing, this is the last chance to put the shared asset back.
            SharedAssetGuard.RestoreAll(GameRefs.LocalPlayer?.Settings);

            if (count > 0)
            {
                ChaosPlugin.Logger.LogInfo($"RevertAll(reason={reason}): {count} effects reverted");
            }
        }

        private void RevertOne(ActiveEffect entry, string reason)
        {
            // Every revert is isolated: one effect throwing must not stop the others from
            // being undone.
            try
            {
                entry.Effect.Revert(entry.Ctx);
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Error reverting {entry.Def.Id} ({reason}): {ex}");
            }
        }

        /// <summary>Whether an effect is running right now. Read by the state publisher.</summary>
        public bool IsActive(string id) => Find(id) != null;

        private void RevertGroup(EffectGroup group, string except)
        {
            if (group == EffectGroup.None)
            {
                return;
            }

            for (int i = active.Count - 1; i >= 0; i--)
            {
                ActiveEffect entry = active[i];
                if (entry.Def.Group != group || entry.Def.Id == except)
                {
                    continue;
                }

                active.RemoveAt(i);
                RevertOne(entry, "replaced");
            }
        }

        private void HandleSceneChange()
        {
            int handle = GameRefs.SceneHandle;
            if (handle == lastSceneHandle)
            {
                return;
            }

            lastSceneHandle = handle;
            NetRole.Invalidate();

            // Anything that lives outside the player instance has to come off before the
            // new scene inherits it.
            for (int i = active.Count - 1; i >= 0; i--)
            {
                ActiveEffect entry = active[i];
                if (entry.Def.Scope == EffectScope.LocalInstance)
                {
                    continue;
                }

                active.RemoveAt(i);
                RevertOne(entry, "scene changed");
            }
        }

        private void HandlePlayerChange()
        {
            int identity = GameRefs.PlayerIdentity;

            if (identity == 0)
            {
                if (playerMissingSince < 0f)
                {
                    playerMissingSince = Time.unscaledTime;
                }
                else if (Time.unscaledTime - playerMissingSince > MissingPlayerGrace)
                {
                    DropWithoutPlayer();
                }

                return;
            }

            playerMissingSince = -1f;

            for (int i = 0; i < active.Count; i++)
            {
                ActiveEffect entry = active[i];

                if (entry.Ctx.PlayerIdentity == identity || entry.Def.Scope != EffectScope.LocalInstance)
                {
                    continue;
                }

                // The player respawned into a fresh instance. The old snapshot points at an
                // object that no longer exists, so re-applying is what restores the effect
                // and captures the new instance's values. The timer keeps running.
                entry.Ctx.PlayerIdentity = identity;

                try
                {
                    entry.Effect.Apply(entry.Ctx);
                }
                catch (Exception ex)
                {
                    ChaosPlugin.Logger.LogError($"Error re-applying {entry.Def.Id} after respawn: {ex}");
                }
            }
        }

        /// <summary>
        /// The player has been gone long enough that we are in a menu. Instance-scoped
        /// effects have nothing left to revert; everything else has to be undone.
        /// </summary>
        private void DropWithoutPlayer()
        {
            playerMissingSince = -1f;

            if (active.Count == 0)
            {
                return;
            }

            for (int i = active.Count - 1; i >= 0; i--)
            {
                ActiveEffect entry = active[i];
                active.RemoveAt(i);

                if (entry.Def.Scope != EffectScope.LocalInstance)
                {
                    RevertOne(entry, "player gone");
                }
            }

            SharedAssetGuard.RestoreAll(GameRefs.LocalPlayer?.Settings);
            pending.Clear();
        }

        private void HandleVerifications(float now)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                PendingVerification check = pending[i];

                if (now < check.DueAt)
                {
                    continue;
                }

                pending.RemoveAt(i);

                if (!active.Contains(check.Active))
                {
                    continue;
                }

                bool tookEffect;
                try
                {
                    tookEffect = ((IVerifiableEffect)check.Active.Effect).TookEffect(check.Active.Ctx);
                }
                catch (Exception ex)
                {
                    ChaosPlugin.Logger.LogError($"Error verifying {check.Active.Def.Id}: {ex}");
                    continue;
                }

                if (tookEffect)
                {
                    continue;
                }

                // The server refused it. Drop the entry rather than leave a timer counting
                // down over an effect that never happened.
                active.Remove(check.Active);
                RevertOne(check.Active, "host denied");

                LastMessage = $"{check.Active.Def.Display} refused by the host";
                LastMessageAt = now;
                ChaosPlugin.Logger.LogWarning(
                    $"{check.Active.Def.Id} was refused by the server. Requests are validated against " +
                    "the streamer whitelist; host the session to apply it yourself.");
            }
        }

        private ActiveEffect Find(string id)
        {
            for (int i = 0; i < active.Count; i++)
            {
                if (active[i].Def.Id == id)
                {
                    return active[i];
                }
            }

            return null;
        }

        private ChaosCommandResult Reject(ChaosCommandResult result, string message)
        {
            LastMessage = message;
            LastMessageAt = Time.unscaledTime;
            return result;
        }

        private static string RejectMessage(EffectDef def, ChaosCommandResult reject)
        {
            return reject switch
            {
                ChaosCommandResult.RejectedNotHost => $"{def.Display} needs you to host",
                ChaosCommandResult.RejectedState => $"{def.Display} is not available right now",
                _ => $"{def.Display} rejected",
            };
        }
    }
}
