using EHS;
using UnityEngine;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Toggles a piece of state that lives on the player instance. All of these are
    /// client-side and never validated, so they work whether or not you host.
    ///
    /// The snapshot is trivial here because the value belongs to an object that is thrown
    /// away on respawn: the runner re-applies over the new instance, which captures its
    /// values afresh.
    /// </summary>
    public sealed class FlagEffect : EffectBase
    {
        public enum Flag
        {
            ReverseControls,
            Freeze,
            NoAirControl,
        }

        private readonly Flag flag;

        private bool savedBool;
        private float savedFloat;
        private RigidbodyConstraints savedConstraints;

        internal FlagEffect(Flag flag)
        {
            this.flag = flag;
        }

        public override bool Prepare(EffectContext ctx, out ChaosCommandResult reject)
        {
            PlayerRef player = GameRefs.LocalPlayer;
            bool ready = flag == Flag.Freeze
                ? player?.Rb != null
                : player?.Movement != null;

            if (!ready)
            {
                reject = ChaosCommandResult.RejectedState;
                return false;
            }

            reject = ChaosCommandResult.Applied;
            return true;
        }

        public override void Apply(EffectContext ctx)
        {
            PlayerRef player = GameRefs.LocalPlayer;
            if (player == null)
            {
                return;
            }

            switch (flag)
            {
                case Flag.ReverseControls:
                    // Movement only. The game's ReverseJump was tried here as well and it
                    // made the jump feel worse rather than consistent, so it stays off.
                    savedBool = player.Movement.ReverseControls;
                    player.Movement.ReverseControls = true;
                    break;

                case Flag.Freeze:
                    // The game's own networked freeze (PlayerStreamTrollMode) was tried here
                    // and never arrived: it is gated behind troll mode and the streamer
                    // whitelist, so only the host ever froze. Each client freezes itself
                    // instead, put there by the state channel.
                    //
                    // BlockInput alone only stops new input, it does not stop a Flippy that is
                    // already flying through the air. Freezing the rigidbody does.
                    savedBool = player.Movement != null && player.Movement.BlockInput;
                    savedConstraints = player.Rb.constraints;

                    if (player.Movement != null)
                    {
                        player.Movement.BlockInput = true;
                    }

                    player.Rb.linearVelocity = Vector3.zero;
                    player.Rb.angularVelocity = Vector3.zero;
                    player.Rb.constraints = RigidbodyConstraints.FreezeAll;
                    break;

                case Flag.NoAirControl:
                    savedFloat = player.Movement.AirControlStrengthMult;
                    player.Movement.AirControlStrengthMult = ctx.Magnitude;
                    break;

            }
        }

        public override void Tick(EffectContext ctx)
        {
            if (flag != Flag.Freeze)
            {
                return;
            }

            // Re-asserted because the game writes velocity from its own movement tick.
            PlayerRef player = GameRefs.LocalPlayer;
            if (player?.Rb != null)
            {
                player.Rb.linearVelocity = Vector3.zero;
                player.Rb.angularVelocity = Vector3.zero;
            }
        }

        public override void Revert(EffectContext ctx)
        {
            PlayerRef player = GameRefs.LocalPlayer;
            if (player == null)
            {
                return;
            }

            switch (flag)
            {
                case Flag.ReverseControls:
                    if (player.Movement != null) player.Movement.ReverseControls = savedBool;
                    break;

                case Flag.Freeze:
                    if (player.Rb != null) player.Rb.constraints = savedConstraints;
                    if (player.Movement != null) player.Movement.BlockInput = savedBool;
                    break;

                case Flag.NoAirControl:
                    if (player.Movement != null) player.Movement.AirControlStrengthMult = savedFloat;
                    break;

            }
        }
    }
}
