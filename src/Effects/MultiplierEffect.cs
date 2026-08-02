using EHS;
using UnityEngine;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Drives one of GameplayModifiersManager's multipliers: size, gravity or time scale.
    ///
    /// The three behave identically apart from which path they can take. Gravity has a
    /// local setter the server never validates, so a client falls back to affecting only
    /// themselves. Size and time scale only exist as synced values, so a client that does
    /// not host is rejected instead of silently doing nothing.
    /// </summary>
    public sealed class MultiplierEffect : EffectBase, IVerifiableEffect
    {
        private readonly MultiplierKind kind;

        private MultiplierChannel channel;
        private float baseline = 1f;

        internal MultiplierEffect(MultiplierKind kind)
        {
            this.kind = kind;
        }

        public override bool Prepare(EffectContext ctx, out ChaosCommandResult reject)
        {
            if (GameRefs.Modifiers == null)
            {
                reject = ChaosCommandResult.RejectedState;
                return false;
            }

            channel = MultiplierChannels.Choose(kind, ChaosPlugin.Settings.HostSync.Value, NetRole.IsHost);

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

            baseline = MultiplierChannels.Read(manager, kind, channel);
            MultiplierChannels.Write(manager, kind, channel, ctx.Magnitude);

            ctx.NeedsVerification = channel == MultiplierChannel.Requested;
        }

        public override void Revert(EffectContext ctx)
        {
            MultiplierChannels.Write(GameRefs.Modifiers, kind, channel, baseline);
        }

        /// <summary>
        /// Server requests answer nothing, so the only honest check is whether the value
        /// actually moved.
        /// </summary>
        public bool TookEffect(EffectContext ctx)
        {
            GameplayModifiersManager manager = GameRefs.Modifiers;
            if (manager == null)
            {
                return false;
            }

            return !Mathf.Approximately(MultiplierChannels.Read(manager, kind, channel), baseline);
        }
    }
}
