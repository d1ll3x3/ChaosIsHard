using EHS;
using UnityEngine;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// The help beam's buzz, without the beam.
    ///
    /// It has two halves. PlayVibrationEffect is a one-shot belonging to something else; the
    /// beam uses StartVibration/StopVibration, the continuous one with its own looping sound
    /// (see continuousVibrationSound and continuousVibrationMaxStrength on
    /// PlayerVisualsHandler). That half is only visual.
    ///
    /// The other half is physical: PlayerHelpBeamV2 hops the player with a repeated impulse,
    /// tuned by HelpBeamBounceInterval, HelpBeamBounceForceMultiplier and
    /// HelpBeamBounceSidewaysBias on PlayerSettingsSO. Those same values are read here so the
    /// buzz matches the game's rather than being an invented one. TryApplyBounceEffect is
    /// deliberately not called: it is gated on having a live beam and would do nothing.
    ///
    /// Everything here applies to the local player only. Driving a remote one from the host
    /// gave clients the shake without the hop — visual, exactly like an unbroken break —
    /// because an impulse on a remote proxy is overwritten by that player's NetworkTransform
    /// on the very next tick. Each client runs this on itself instead, put there by the state
    /// channel, and the RPC goes out so the other machines see and hear it.
    /// </summary>
    public sealed class VibrateEffect : EffectBase
    {
        /// <summary>Used when the build does not give a sane interval.</summary>
        private const float FallbackInterval = 0.1f;

        /// <summary>How often the buzz is re-sent, to survive a respawn or a break.</summary>
        private const float RefreshInterval = 1f;

        private float nextHopAt;
        private float nextRefreshAt;

        public override bool Prepare(EffectContext ctx, out ChaosCommandResult reject)
        {
            if (GameRefs.LocalPlayer?.PlayerVisualHandler == null)
            {
                reject = ChaosCommandResult.RejectedState;
                return false;
            }

            reject = ChaosCommandResult.Applied;
            return true;
        }

        public override void Apply(EffectContext ctx)
        {
            nextHopAt = 0f;
            nextRefreshAt = 0f;
            StartBuzz(ctx.Magnitude);
        }

        /// <summary>
        /// Re-sent periodically because the game stops the vibration on respawn and on the
        /// phone breaking, and the effect is meant to outlast both.
        /// </summary>
        public override void Tick(EffectContext ctx)
        {
            if (Time.unscaledTime >= nextRefreshAt)
            {
                StartBuzz(ctx.Magnitude);
            }
        }

        public override void FixedTick(EffectContext ctx)
        {
            Hop(ctx.Magnitude);
        }

        public override void Revert(EffectContext ctx)
        {
            PlayerRef player = GameRefs.LocalPlayer;
            if (player == null)
            {
                return;
            }

            player.PlayerVisualHandler?.StopVibration();

            PlayerNetworked networked = player.PlayerNetworked;

            if (networked == null)
            {
                return;
            }

            if (NetRole.IsHost)
            {
                networked.RealignVibrationStopObserverRpc(-1);
            }
            else
            {
                networked.RequestRealignVibrationStopServerRpc();
            }
        }

        /// <summary>Goes through the game's RPC so the buzz is seen and heard on every machine.</summary>
        private void StartBuzz(float magnitude)
        {
            nextRefreshAt = Time.unscaledTime + RefreshInterval;

            PlayerRef player = GameRefs.LocalPlayer;
            if (player == null)
            {
                return;
            }

            // Always started locally as well as sent. The RPC alone left the shake missing on
            // the machine that triggered it — you could see the player hopping without the
            // vibration animation — so the local visual is never left to the round trip.
            player.PlayerVisualHandler?.StartVibration(Mathf.Max(0.01f, magnitude));

            PlayerNetworked networked = player.PlayerNetworked;

            if (networked == null)
            {
                return;
            }

            if (NetRole.IsHost)
            {
                networked.RealignVibrationStartObserverRpc(-1);
            }
            else
            {
                networked.RequestRealignVibrationStartServerRpc();
            }
        }

        private void Hop(float strength)
        {
            PlayerRef player = GameRefs.LocalPlayer;
            Rigidbody rb = player?.Rb;
            PlayerSettingsSO settings = player?.Settings;

            if (rb == null || settings == null || rb.isKinematic)
            {
                return;
            }

            if (Time.fixedTime < nextHopAt)
            {
                return;
            }

            float interval = settings.HelpBeamBounceInterval;
            nextHopAt = Time.fixedTime + (interval > 0f ? interval : FallbackInterval);

            // Only while grounded, matching HelpBeamBounceOnlyWhileGrounded: hopping a player
            // who is mid-fall reads as a random shove rather than a vibration.
            GroundContact ground = player.GroundContact;
            if (settings.HelpBeamBounceOnlyWhileGrounded && ground != null && !ground.IsTouchingGround)
            {
                return;
            }

            float force = settings.HelpBeamBounceForceMultiplier * strength;
            float sideways = settings.HelpBeamBounceSidewaysBias;

            // A fresh sideways direction each hop is what turns a stack of hops into a buzz
            // instead of a jump.
            Vector2 wobble = Random.insideUnitCircle * sideways;
            Vector3 direction = (Vector3.up + new Vector3(wobble.x, 0f, wobble.y)).normalized;

            rb.AddForce(direction * force, ForceMode.Impulse);
        }
    }
}
