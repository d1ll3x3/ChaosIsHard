using EHS;
using UnityEngine;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Resizes Flippy through the game's synced size multiplier.
    ///
    /// The spin and weight that come with a size change are not handled here. They live in
    /// SizeSideEffects, which every machine runs off the synced multiplier: this effect only
    /// ever runs on the host, so doing it here left clients resized but spinning at the
    /// untouched rate.
    /// </summary>
    public sealed class SizeEffect : EffectBase, IVerifiableEffect
    {
        private MultiplierChannel channel;
        private float baseline = 1f;

        public override bool Prepare(EffectContext ctx, out ChaosCommandResult reject)
        {
            if (GameRefs.Modifiers == null)
            {
                reject = ChaosCommandResult.RejectedState;
                return false;
            }

            channel = MultiplierChannels.Choose(MultiplierKind.Size,
                ChaosPlugin.Settings.HostSync.Value, NetRole.IsHost);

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
            if (manager == null)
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
            return manager != null &&
                   !Mathf.Approximately(MultiplierChannels.Read(manager, MultiplierKind.Size, channel), baseline);
        }
    }
}
