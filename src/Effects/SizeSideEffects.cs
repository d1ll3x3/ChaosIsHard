using EHS;
using UnityEngine;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Keeps spin and weight in step with the size, on every machine.
    ///
    /// This deliberately does not live inside SizeEffect. The effect only runs on the host,
    /// so anything it did to torque and mass stopped at the host's own Flippy and clients
    /// were left resized but spinning at the untouched rate. Here it is driven by
    /// SyncedSizeMultiplier instead, which is a SyncVar the game already replicates: every
    /// client sees the same number and derives the same compensation from it, so the two
    /// match without the mod sending anything.
    ///
    /// The two influence values are the exception: they have to be identical or the physics
    /// diverges, so a client uses the host's rather than its own. ChaosNetwork carries them,
    /// and the local settings are only a fallback for when nothing has arrived yet.
    /// </summary>
    internal sealed class SizeSideEffects
    {
        private const float Epsilon = 0.001f;

        private readonly ChaosSettings settings;

        private float appliedSize = 1f;
        private float appliedSpin;
        private float appliedWeight;
        private bool holdsSharedAsset;

        private bool changedMass;
        private float pristineMass;
        private int massOwnerId;

        public SizeSideEffects(ChaosSettings settings)
        {
            this.settings = settings;
        }

        public void Tick()
        {
            GameplayModifiersManager manager = GameRefs.Modifiers;

            if (manager == null)
            {
                Revert();
                return;
            }

            // In Personal mode the session multiplier says nothing about us, so the
            // compensation follows our own size instead. Every machine works out its own,
            // which is exactly right here: nobody else's physics depends on it.
            float size = Sync.Lobby.IsPersonal
                ? manager.SyncedSizeMultiplier * (ChaosNetwork.Sizes?.LocalMultiplier ?? 1f)
                : manager.SyncedSizeMultiplier;

            if (size <= 0f)
            {
                return;
            }

            float spin = SpinInfluence;
            float weight = WeightInfluence;

            // A respawn hands us a different rigidbody, which comes back at the stock mass,
            // so the weight has to be written again even though the size never moved.
            bool playerChanged = changedMass && massOwnerId != GameRefs.PlayerIdentity;

            bool settingsChanged =
                !Mathf.Approximately(spin, appliedSpin) ||
                !Mathf.Approximately(weight, appliedWeight);

            if (Mathf.Abs(size - appliedSize) <= Epsilon && !playerChanged && !settingsChanged)
            {
                return;
            }

            Revert();

            if (Mathf.Abs(size - 1f) <= Epsilon)
            {
                return;
            }

            ApplySpin(size, spin, weight);
            ApplyWeight(size, weight);

            appliedSize = size;
            appliedSpin = spin;
            appliedWeight = weight;
        }

        /// <summary>
        /// The host's value when one has arrived, ours otherwise. These two have to be
        /// identical on both machines or the same size produces different physics.
        /// </summary>
        private float SpinInfluence =>
            !NetRole.IsHost && ChaosNetwork.HasRemoteInfluences
                ? ChaosNetwork.RemoteSpinInfluence
                : settings.SizeSpinInfluence.Value;

        private float WeightInfluence =>
            !NetRole.IsHost && ChaosNetwork.HasRemoteInfluences
                ? ChaosNetwork.RemoteWeightInfluence
                : settings.SizeWeightInfluence.Value;

        // HasRemoteInfluences is switched off in Personal mode, so both of these fall back to
        // the local setting there without needing to know about the mode themselves.

        /// <summary>
        /// Cancels out the spin change that resizing causes by itself.
        ///
        /// The game scales the player's root transform, so PhysX rebuilds the inertia tensor
        /// from the scaled collider and that tensor grows with mass x size^2. The same torque
        /// then buys size^2 less angular acceleration, which is why a huge Flippy turns
        /// slowly without anything asking it to. Mass is the other factor in the same
        /// product, hence the weight influence sitting inside the exponent.
        ///
        /// The angular velocity cap is left alone on purpose: it is the top spin speed, and
        /// scaling it as well is what made an earlier version lurch between 0 and 1.
        /// </summary>
        private void ApplySpin(float size, float influence, float weightInfluence)
        {
            if (Mathf.Approximately(influence, 0f))
            {
                return;
            }

            PlayerSettingsSO playerSettings = GameRefs.LocalPlayer?.Settings;
            if (playerSettings == null)
            {
                return;
            }

            float inertiaRatio = Mathf.Pow(size, 2f + weightInfluence);
            float factor = Mathf.Pow(inertiaRatio, influence);

            SharedAssetGuard.Acquire(playerSettings);
            holdsSharedAsset = true;

            // The baseline, not the game's own value: the compensation has to be relative to
            // whatever torque the player tuned, or resizing would quietly undo their setting.
            float baseline = SharedAssetGuard.BaselineValue("torque_strength");
            SharedAssetGuard.Write(playerSettings, "torque_strength", baseline * factor);

            ChaosPlugin.Logger.LogInfo(
                $"size {size:0.00} ({NetRole.Label}): inertia x{inertiaRatio:0.00}, torque " +
                $"{baseline:0.0} -> {baseline * factor:0.0} (spin fix {influence:0.00})");
        }

        private void ApplyWeight(float size, float influence)
        {
            if (Mathf.Approximately(influence, 0f))
            {
                return;
            }

            Rigidbody rb = GameRefs.LocalPlayer?.Rb;
            if (rb == null)
            {
                return;
            }

            pristineMass = rb.mass;
            changedMass = true;
            massOwnerId = GameRefs.PlayerIdentity;

            rb.mass = Mathf.Max(0.001f, pristineMass * Mathf.Pow(size, influence));
        }

        public void Revert()
        {
            if (changedMass)
            {
                changedMass = false;

                // Only restore onto the rigidbody the mass was taken from. After a respawn
                // the old one is gone and the new one already carries the stock value.
                Rigidbody rb = GameRefs.LocalPlayer?.Rb;
                if (rb != null && massOwnerId == GameRefs.PlayerIdentity)
                {
                    rb.mass = pristineMass;
                }
            }

            if (holdsSharedAsset)
            {
                holdsSharedAsset = false;
                SharedAssetGuard.Release(GameRefs.LocalPlayer?.Settings);
            }

            appliedSize = 1f;
        }
    }
}
