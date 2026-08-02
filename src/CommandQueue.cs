using System;
using System.Collections.Concurrent;

namespace ChaosIsHard
{
    /// <summary>
    /// A request to run one effect. Effect ids are stable strings and not enum ordinals
    /// because a chat command is "!tiny" and channel point rewards are mapped by name.
    /// </summary>
    public readonly struct ChaosCommand
    {
        public readonly string EffectId;
        public readonly float? DurationOverride;
        public readonly float? MagnitudeOverride;

        /// <summary>Where the command came from: "hotkey", "twitch:someone", ...</summary>
        public readonly string Source;

        public readonly string RequestId;

        /// <summary>
        /// Ends the effect rather than starting it. Only the network source sets this: a
        /// hotkey toggles, but a client has to be told which of the two the host meant, or
        /// a dropped message would leave the two sides inverted.
        /// </summary>
        public readonly bool Stop;

        public ChaosCommand(string effectId, string source, float? durationOverride = null,
            float? magnitudeOverride = null, string requestId = null, bool stop = false)
        {
            EffectId = effectId;
            Source = source;
            DurationOverride = durationOverride;
            MagnitudeOverride = magnitudeOverride;
            RequestId = requestId;
            Stop = stop;
        }
    }

    public enum ChaosCommandResult
    {
        Applied,
        Refreshed,
        Extended,
        RejectedUnknownEffect,
        RejectedDisabled,
        RejectedState,
        RejectedNotHost,
        RejectedCooldown,
        RejectedHostDenied,
    }

    /// <summary>
    /// The only way into the effect runner. Sources produce commands, the runner drains
    /// them once per frame on Unity's main thread.
    ///
    /// This indirection exists so a future Twitch IRC source, which runs on a background
    /// thread, can only ever enqueue and never touch the Unity API. Wiring input straight
    /// into the runner would have to be undone later.
    /// </summary>
    public static class ChaosCommandQueue
    {
        private static readonly ConcurrentQueue<ChaosCommand> Pending = new();

        /// <summary>Thread-safe. Callable from any thread.</summary>
        public static void Enqueue(in ChaosCommand cmd) => Pending.Enqueue(cmd);

        internal static bool TryDequeue(out ChaosCommand cmd) => Pending.TryDequeue(out cmd);

        /// <summary>Raised on the main thread once a command has been resolved.</summary>
        public static event Action<ChaosCommand, ChaosCommandResult> Completed;

        internal static void RaiseCompleted(in ChaosCommand cmd, ChaosCommandResult result)
        {
            try
            {
                Completed?.Invoke(cmd, result);
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"A Completed handler threw: {ex}");
            }
        }
    }

    /// <summary>
    /// Anything that can produce commands. In v1 the only implementation is HotkeySource;
    /// adding Twitch later means adding one more of these and nothing else.
    /// </summary>
    public interface IChaosCommandSource
    {
        string Name { get; }

        void Start(ChaosSettings settings);

        void Stop();
    }
}
