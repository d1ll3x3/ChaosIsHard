namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Effects in the same group are mutually exclusive: triggering one reverts the other
    /// first, so their snapshots can never nest.
    /// </summary>
    public enum EffectGroup
    {
        None,
        Size,
        Gravity,
        TimeScale,
        Controls,
        Jump,
        Physics,
        Weight,
        Drag,
    }

    /// <summary>What the effect writes to, which decides its lifecycle rules.</summary>
    public enum EffectScope
    {
        /// <summary>State on the player instance. Survives respawn by re-applying.</summary>
        LocalInstance,

        /// <summary>PlayerSettingsSO, a shared ScriptableObject. See SharedAssetGuard.</summary>
        SharedAsset,

        /// <summary>Multipliers on GameplayModifiersManager.</summary>
        NetworkedManager,
    }

    public enum RetriggerMode
    {
        /// <summary>Reset the timer, do not apply again.</summary>
        Refresh,

        /// <summary>Add the duration on top of what is left.</summary>
        Extend,

        /// <summary>Drop the new command.</summary>
        Ignore,
    }

    /// <summary>
    /// Per-activation data. Effects keep their own snapshot in instance fields, which is
    /// safe because an effect can only be active once at a time (a re-trigger refreshes
    /// the timer instead of applying twice).
    /// </summary>
    public sealed class EffectContext
    {
        public float Duration;
        public float Magnitude;
        public string Source;

        /// <summary>
        /// Set by the effect in Apply when it went through a server request. Those are
        /// validated server-side and answer nothing, so the runner has to check afterwards
        /// whether anything actually happened.
        /// </summary>
        public bool NeedsVerification;

        public int PlayerIdentity;

        /// <summary>
        /// Optional explanation set by Prepare when it rejects. Shown instead of the
        /// generic message, which matters for effects that fail for readable reasons.
        /// </summary>
        public string RejectReason;
    }

    /// <summary>
    /// The behaviour of one effect. Everything descriptive about it (id, group, scope,
    /// duration, keys) lives in EffectCatalog, which is the single source of truth.
    /// </summary>
    public interface IChaosEffect
    {
        /// <summary>Guards and reference resolution. False means the command is rejected.</summary>
        bool Prepare(EffectContext ctx, out ChaosCommandResult reject);

        /// <summary>Called exactly once per activation, and again after a respawn for LocalInstance effects.</summary>
        void Apply(EffectContext ctx);

        /// <summary>Optional re-assertion while active. Default is a no-op.</summary>
        void Tick(EffectContext ctx);

        /// <summary>
        /// Called from FixedUpdate while active. Effects that read or write velocity need
        /// this rather than Tick: sampling velocity from Update misses collisions that the
        /// solver resolved between two frames.
        /// </summary>
        void FixedTick(EffectContext ctx);

        /// <summary>Must be idempotent and safe to call with dead references.</summary>
        void Revert(EffectContext ctx);
    }

    /// <summary>
    /// Implemented by effects that can go through a server request, which the server may
    /// silently refuse. The runner calls this shortly after Apply to find out.
    /// </summary>
    public interface IVerifiableEffect
    {
        bool TookEffect(EffectContext ctx);
    }

    public abstract class EffectBase : IChaosEffect
    {
        public virtual bool Prepare(EffectContext ctx, out ChaosCommandResult reject)
        {
            reject = ChaosCommandResult.Applied;
            return true;
        }

        public abstract void Apply(EffectContext ctx);

        public virtual void Tick(EffectContext ctx)
        {
        }

        public virtual void FixedTick(EffectContext ctx)
        {
        }

        public abstract void Revert(EffectContext ctx);
    }
}
