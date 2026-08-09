using EHS;
using UnityEngine;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Resizes Flippy: through the game's session-wide multiplier in Shared mode, and through
    /// PersonalSize in Personal mode, where it only ever changes the one player.
    ///
    /// The spin and weight that come with a size change are not handled here. They live in
    /// SizeSideEffects, which every machine runs off whichever multiplier is in force: in
    /// Shared mode this effect only ever runs on the host, so doing it here left clients
    /// resized but spinning at the untouched rate.
    /// </summary>
    public sealed class SizeEffect : EffectBase, IVerifiableEffect
    {
        private MultiplierChannel channel;
        private float baseline = 1f;

        public override bool Prepare(EffectContext ctx, out ChaosCommandResult reject)
        {
            channel = MultiplierChannels.Choose(MultiplierKind.Size,
                ChaosPlugin.Settings.HostSync.Value, NetRole.IsHost);

            // The personal path does not go through the manager at all, so it does not need
            // one to be there.
            if (channel != MultiplierChannel.Personal && GameRefs.Modifiers == null)
            {
                reject = ChaosCommandResult.RejectedState;
                return false;
            }

            if (channel == MultiplierChannel.None)
            {
                reject = ChaosCommandResult.RejectedNotHost;
                return false;
            }

            reject = ChaosCommandResult.Applied;
            return true;
        }

        public override void Apply(EffectContext ctx)
        {
            GameplayModifiersManager manager = GameRefs.Modifiers;
            if (manager == null && channel != MultiplierChannel.Personal)
            {
                return;
            }

            baseline = MultiplierChannels.Read(manager, MultiplierKind.Size, channel);
            MultiplierChannels.Write(manager, MultiplierKind.Size, channel, ctx.Magnitude);
            ctx.NeedsVerification = channel == MultiplierChannel.Requested;
        }

        public override void Revert(EffectContext ctx)
        {
            MultiplierChannels.Write(GameRefs.Modifiers, MultiplierKind.Size, channel, baseline);
        }

        public bool TookEffect(EffectContext ctx)
        {
            GameplayModifiersManager manager = GameRefs.Modifiers;

            if (manager == null && channel != MultiplierChannel.Personal)
            {
                return false;
            }

            return !Mathf.Approximately(
                MultiplierChannels.Read(manager, MultiplierKind.Size, channel), baseline);
        }
    }
}
