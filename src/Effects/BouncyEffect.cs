using System.Collections.Generic;
using EHS;
using UnityEngine;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Makes Flippy bounce off the ground.
    ///
    /// Two earlier attempts went through the physics material and both failed, for two
    /// separate reasons found in the game's own code:
    ///
    ///  - PlayerSettingsSO carries NormalPhonePM, DestroyedPhonePM and AutoAlignSlidyMaterial
    ///    and the game assigns sharedMaterial from them on state changes, which throws away
    ///    the instance our bounciness was written to. That is why it worked and then stopped.
    ///  - PlayerContactModifier registers OnContactModify with PhysX and rewrites contact
    ///    properties on every contact touching the player collider. Contact modification
    ///    runs after the material is resolved, so it has the last word regardless.
    ///
    /// So the bounce is applied outside the solver instead: watch the velocity along the
    /// ground normal, and on the frame the player lands add the impulse that would have
    /// come out of a restitution of Magnitude. Nothing in the game can undo an explicit
    /// velocity change, which makes this the version that actually holds.
    /// </summary>
    public sealed class BouncyEffect : EffectBase
    {
        /// <summary>Below this the bounce is imperceptible and only causes jitter on slopes.</summary>
        private const float MinImpactSpeed = 1.5f;

        /// <summary>Keeps a bad reading from launching Flippy out of the level.</summary>
        private const float MaxBounceSpeed = 45f;

        private sealed class TargetState
        {
            public float PreviousNormalSpeed;
            public bool WasGrounded;
        }

        private readonly Dictionary<int, TargetState> states = new();

        public override bool Prepare(EffectContext ctx, out ChaosCommandResult reject)
        {
            PlayerRef player = GameRefs.LocalPlayer;

            if (player?.Rb == null || player.GroundContact == null)
            {
                reject = ChaosCommandResult.RejectedState;
                return false;
            }

            reject = ChaosCommandResult.Applied;
            return true;
        }

        public override void Apply(EffectContext ctx)
        {
            states.Clear();
        }

        public override void FixedTick(EffectContext ctx)
        {
            float restitution = Mathf.Clamp(ctx.Magnitude, 0f, 1.5f);

            // Local player only. A remote one is driven by its NetworkTransform rather than
            // by local physics, so an impulse there is overwritten on the next tick; each
            // client bounces itself, put there by the state channel.
            PlayerRef player = GameRefs.LocalPlayer;
            Rigidbody rb = player?.Rb;
            GroundContact ground = player?.GroundContact;

            if (rb == null || ground == null || rb.isKinematic)
            {
                return;
            }

            Bounce(player, rb, ground, restitution);
        }

        public override void Revert(EffectContext ctx)
        {
            states.Clear();
        }

        private void Bounce(PlayerRef target, Rigidbody rb, GroundContact ground, float restitution)
        {
            int id = target.GetInstanceID();

            if (!states.TryGetValue(id, out TargetState state))
            {
                state = new TargetState();
                states[id] = state;
            }

            bool grounded = ground.IsTouchingGround;
            Vector3 normal = ground.LastGroundNormal;

            if (normal.sqrMagnitude < 0.01f)
            {
                normal = Vector3.up;
            }

            float normalSpeed = Vector3.Dot(rb.linearVelocity, normal);

            // The landing frame: airborne last step, touching now. PreviousNormalSpeed is
            // the incoming speed, because by now the solver has already eaten it.
            if (grounded && !state.WasGrounded && state.PreviousNormalSpeed < -MinImpactSpeed)
            {
                float wanted = -state.PreviousNormalSpeed * restitution;
                float missing = wanted - normalSpeed;

                if (missing > 0f)
                {
                    rb.AddForce(normal * Mathf.Min(missing, MaxBounceSpeed), ForceMode.VelocityChange);

                    ChaosPlugin.Logger.LogInfo(
                        $"bouncy: landed at {-state.PreviousNormalSpeed:0.0} m/s, " +
                        $"bounced back at {Mathf.Min(wanted, MaxBounceSpeed):0.0} m/s");
                }
            }

            state.WasGrounded = grounded;
            state.PreviousNormalSpeed = normalSpeed;
        }
    }
}
