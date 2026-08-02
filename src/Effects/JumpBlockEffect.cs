using EHS;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Blocks jumping through the game's own block list.
    ///
    /// This needs no snapshot at all: the game keeps a set of blockers and jumping stays
    /// disabled while ours is in it, so other systems can block jumping at the same time
    /// without either of us clobbering the other.
    /// </summary>
    public sealed class JumpBlockEffect : EffectBase
    {
        // Stable identity for the game's blocker set: created on first use so nothing is
        // allocated in the IL2CPP domain during plugin load, and kept afterwards so the
        // pointer does not change between add and remove.
        private Il2CppSystem.Object token;

        private Il2CppSystem.Object Token => token ??= new Il2CppSystem.Object();

        public override bool Prepare(EffectContext ctx, out ChaosCommandResult reject)
        {
            if (GameRefs.LocalPlayer?.MovementJump == null)
            {
                reject = ChaosCommandResult.RejectedState;
                return false;
            }

            reject = ChaosCommandResult.Applied;
            return true;
        }

        public override void Apply(EffectContext ctx)
        {
            GameRefs.LocalPlayer?.MovementJump?.AddJumpBlock(Token);
        }

        public override void Revert(EffectContext ctx)
        {
            GameRefs.LocalPlayer?.MovementJump?.RemoveJumpBlock(Token);
        }
    }
}
