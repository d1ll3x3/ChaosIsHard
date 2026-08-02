using EHS;
using UnityEngine;
using Random = UnityEngine.Random;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Shatters the phone and holds it broken for the duration.
    ///
    /// This only ever touches the local player, even while hosting, and that is not a
    /// limitation but the only thing that works. Breaking someone else's phone from the host
    /// was tried and the game rejects it outright:
    ///
    ///     [FSM] DestructionStateMachine is not initialized! Aborting SetState.
    ///
    /// The state machine is only initialized on the machine that owns the player. The host
    /// could fire the RPC and the pieces would fly, but the phone was never really broken —
    /// you could keep jumping as though nothing had happened, which is exactly what it
    /// looked like in game.
    ///
    /// So every client breaks its own phone, driven there by the state channel, and the RPC
    /// goes out purely so the *other* machines render the shatter.
    ///
    /// There is no ragdoll in this game: Flippy is a phone that explodes into debris, and the
    /// destroy request is ordinary gameplay rather than a troll action, so it is not checked
    /// against the streamer whitelist and works without hosting.
    /// </summary>
    public sealed class BreakEffect : EffectBase
    {
        /// <summary>Throttle for the re-break fallback, so it can never turn into a spam loop.</summary>
        private const float RebreakInterval = 0.5f;

        // Identity token for the game's own lock API. It has to be an IL2CPP object because
        // the game keeps these in a HashSet<Il2CppSystem.Object>. Created on first use so
        // nothing is allocated in the IL2CPP domain during plugin load, then kept so the
        // pointer stays stable between lock and unlock.
        private Il2CppSystem.Object token;

        private Il2CppSystem.Object Token => token ??= new Il2CppSystem.Object();

        private DestructionStateMachine locked;

        private float nextRebreakAt;

        public override bool Prepare(EffectContext ctx, out ChaosCommandResult reject)
        {
            PlayerRef player = GameRefs.LocalPlayer;

            if (player == null || player.PlayerNetworked == null)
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

            Destroy(player, ctx.Magnitude);

            if (ctx.Duration > 0f && player.DestructionStateMachine != null)
            {
                // Without this the game repairs the phone on its own schedule, which is
                // usually shorter than the effect.
                player.DestructionStateMachine.LockRecovery(Token);
                locked = player.DestructionStateMachine;
            }

            ChaosPlugin.Logger.LogInfo(
                $"break: role={NetRole.Label}, destroyed={player.PhoneContext?.IsDestroyed}");
        }

        public override void Tick(EffectContext ctx)
        {
            // Fallback for the case where LockRecovery does not hold: if the phone came back
            // together while the effect is still running, break it again.
            if (Time.unscaledTime < nextRebreakAt)
            {
                return;
            }

            nextRebreakAt = Time.unscaledTime + RebreakInterval;

            PlayerRef player = GameRefs.LocalPlayer;

            if (player?.PhoneContext != null && !player.PhoneContext.IsDestroyed)
            {
                Destroy(player, ctx.Magnitude);
            }
        }

        public override void Revert(EffectContext ctx)
        {
            if (locked != null)
            {
                locked.UnlockRecovery(Token);
                locked = null;
            }

            PlayerRef player = GameRefs.LocalPlayer;
            PlayerNetworked networked = player?.PlayerNetworked;

            if (networked == null)
            {
                return;
            }

            if (NetRole.IsHost)
            {
                networked.PhoneReassembleObserverRpc(-1);
            }
            else
            {
                networked.RequestPhoneReassembleServerRpc();
            }
        }

        /// <summary>
        /// The RPC scatters the pieces on every machine. TrySetDestroyed is what actually
        /// breaks the phone: it drives the state machine into StateDestroyed, which sets
        /// PhoneContext.IsDestroyed and brings in the rules that hang off it
        /// (CanJumpWhileDestroyed, PermanentAirControlWhileDestroyed, InputCooldownAfterExplode).
        ///
        /// The local call goes last on purpose. Putting it before the ServerRpc made the
        /// server see a phone that was already destroyed and skip the broadcast, so nobody
        /// else saw it come apart.
        /// </summary>
        private static void Destroy(PlayerRef player, float magnitude)
        {
            PlayerNetworked networked = player.PlayerNetworked;
            Vector3 force = BuildForce(player, magnitude);

            if (networked != null)
            {
                if (NetRole.IsHost)
                {
                    networked.PhoneDestroyObserverRpc(force, -1);
                }
                else
                {
                    networked.RequestPhoneDestroyServerRpc(force);
                }
            }

            player.DestructionStateMachine?.TrySetDestroyed();
        }

        /// <summary>
        /// The game ignores an explosion weaker than its own threshold, so the configured
        /// force is raised to clear it rather than failing silently.
        /// </summary>
        private static Vector3 BuildForce(PlayerRef player, float magnitude)
        {
            float minimum = player.Settings != null ? player.Settings.MinForceToExplode * 1.25f : 0f;
            float strength = Mathf.Max(magnitude, minimum);

            Vector3 direction = Random.insideUnitSphere;
            direction.y = Mathf.Abs(direction.y);

            return direction.normalized * strength;
        }
    }
}
