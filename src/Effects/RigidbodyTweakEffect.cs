using EHS;
using UnityEngine;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Retunes the player's Rigidbody: weight and the two damping values.
    ///
    /// Unlike the PlayerSettingsSO effects these are per-instance, so they are safe by
    /// default: the rigidbody is thrown away on respawn, nothing leaks into the session,
    /// and the runner re-applies over the new instance.
    /// </summary>
    public sealed class RigidbodyTweakEffect : EffectBase
    {
        public enum Property
        {
            Mass,
            LinearDamping,
            AngularDamping,
        }

        private readonly Property property;

        private float saved;

        internal RigidbodyTweakEffect(Property property)
        {
            this.property = property;
        }

        public override bool Prepare(EffectContext ctx, out ChaosCommandResult reject)
        {
            if (GameRefs.LocalPlayer?.Rb == null)
            {
                reject = ChaosCommandResult.RejectedState;
                return false;
            }

            reject = ChaosCommandResult.Applied;
            return true;
        }

        public override void Apply(EffectContext ctx)
        {
            Rigidbody rb = GameRefs.LocalPlayer?.Rb;
            if (rb == null)
            {
                return;
            }

            saved = Read(rb);

            // Damping starts at zero on this rigidbody, so a multiplier would be stuck at
            // zero. Mass scales from what the game set, the damping values are absolute.
            float value = property == Property.Mass ? saved * ctx.Magnitude : ctx.Magnitude;
            Write(rb, value);
        }

        public override void Revert(EffectContext ctx)
        {
            Rigidbody rb = GameRefs.LocalPlayer?.Rb;
            if (rb != null)
            {
                Write(rb, saved);
            }
        }

        private float Read(Rigidbody rb) => property switch
        {
            Property.Mass => rb.mass,
            Property.LinearDamping => rb.linearDamping,
            _ => rb.angularDamping,
        };

        private void Write(Rigidbody rb, float value)
        {
            switch (property)
            {
                case Property.Mass:
                    rb.mass = Mathf.Max(0.001f, value);
                    break;

                case Property.LinearDamping:
                    rb.linearDamping = Mathf.Max(0f, value);
                    break;

                case Property.AngularDamping:
                    rb.angularDamping = Mathf.Max(0f, value);
                    break;
            }
        }
    }
}
