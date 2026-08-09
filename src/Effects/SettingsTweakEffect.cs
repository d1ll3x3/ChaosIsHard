using EHS;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Multiplies one tunable on PlayerSettingsSO for the duration.
    ///
    /// That asset is shared by the whole session, so every one of these goes through
    /// SharedAssetGuard: Acquire takes the snapshots once, Release puts everything back when
    /// the last of them ends. The new value is always computed from the baseline, never from
    /// whatever is there now, so two of these overlapping cannot compound - and the baseline
    /// is whatever the player tuned in the menu, so an effect expiring does not undo it.
    /// </summary>
    public sealed class SettingsTweakEffect : EffectBase
    {
        /// <summary>TuningCatalog ids of the tunables this effect scales.</summary>
        private readonly string[] fields;

        private bool acquired;

        internal SettingsTweakEffect(params string[] fields)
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

            foreach (string field in fields)
            {
                SharedAssetGuard.Write(settings, field, SharedAssetGuard.BaselineValue(field) * ctx.Magnitude);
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
