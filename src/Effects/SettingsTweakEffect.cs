using EHS;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Multiplies one tunable on PlayerSettingsSO for the duration.
    ///
    /// That asset is shared by the whole session, so every one of these goes through
    /// SharedAssetGuard: Acquire takes the pristine snapshot once, Release puts everything
    /// back when the last of them ends. The new value is always computed from the pristine
    /// value, never from whatever is there now, so two of these overlapping cannot compound.
    /// </summary>
    public sealed class SettingsTweakEffect : EffectBase
    {
        /// <summary>
        /// All of the fields this effect scales. Bounce needs four of them: multiplying
        /// only BounceForceMultiplier does nothing visible because MaxBounceForce clamps
        /// the result straight back down.
        /// </summary>
        private readonly SharedField[] fields;

        private bool acquired;

        internal SettingsTweakEffect(params SharedField[] fields)
        {
            this.fields = fields;
        }

        public override bool Prepare(EffectContext ctx, out ChaosCommandResult reject)
        {
            if (GameRefs.LocalPlayer?.Settings == null)
            {
                reject = ChaosCommandResult.RejectedState;
                return false;
            }

            reject = ChaosCommandResult.Applied;
            return true;
        }

        public override void Apply(EffectContext ctx)
        {
            PlayerSettingsSO settings = GameRefs.LocalPlayer?.Settings;
            if (settings == null)
            {
                return;
            }

            SharedAssetGuard.Acquire(settings);
            acquired = true;

            foreach (SharedField field in fields)
            {
                SharedAssetGuard.Write(settings, field, SharedAssetGuard.PristineValue(field) * ctx.Magnitude);
            }
        }

        public override void Revert(EffectContext ctx)
        {
            if (!acquired)
            {
                return;
            }

            acquired = false;
            SharedAssetGuard.Release(GameRefs.LocalPlayer?.Settings);
        }
    }
}
