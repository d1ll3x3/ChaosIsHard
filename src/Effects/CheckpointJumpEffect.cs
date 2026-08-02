using System.Collections.Generic;
using EHS;
using UnityEngine;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Teleports Flippy to a higher or lower unlocked checkpoint.
    ///
    /// PlayerTeleportController is the game's own teleport and already carries the
    /// NetworkTransform, so the move replicates without any extra work. Locked checkpoints
    /// are skipped: unlocking them would hand out progress the streamer has not reached.
    /// </summary>
    public sealed class CheckpointJumpEffect : EffectBase
    {
        /// <summary>Height difference below which a checkpoint counts as the current one.</summary>
        private const float Epsilon = 1f;

        private readonly int direction;
        private readonly List<InteractableCheckpoint> unlocked = new();

        private InteractableCheckpoint target;

        internal CheckpointJumpEffect(int direction)
        {
            this.direction = direction;
        }

        public override bool Prepare(EffectContext ctx, out ChaosCommandResult reject)
        {
            reject = ChaosCommandResult.RejectedState;
            target = null;

            PlayerRef player = GameRefs.LocalPlayer;
            if (player == null || player.PlayerTeleportController == null)
            {
                ctx.RejectReason = "No player to teleport";
                return false;
            }

            CheckpointsManager manager = GameRefs.Checkpoints;
            if (manager == null || !manager.CheckpointsEnabled())
            {
                ctx.RejectReason = "Checkpoints are off in this mode";
                return false;
            }

            CollectUnlocked(manager);

            if (unlocked.Count == 0)
            {
                ctx.RejectReason = "No checkpoint unlocked yet";
                return false;
            }

            float height = player.Rb != null ? player.Rb.position.y : player.transform.position.y;
            int jumps = Mathf.Max(1, Mathf.RoundToInt(ctx.Magnitude));

            target = Resolve(height, jumps);

            if (target == null)
            {
                ctx.RejectReason = direction > 0
                    ? "Already at the highest checkpoint"
                    : "Already at the lowest checkpoint";
                return false;
            }

            reject = ChaosCommandResult.Applied;
            return true;
        }

        public override void Apply(EffectContext ctx)
        {
            PlayerRef player = GameRefs.LocalPlayer;
            if (player == null || target == null)
            {
                return;
            }

            player.PlayerTeleportController.TeleportTo(target.SpawnPos, Quaternion.Euler(target.SpawnRot));
            ChaosPlugin.Logger.LogInfo(
                $"Teleported {(direction > 0 ? "up" : "down")} to a checkpoint at y={target.PosY:0.#}");
        }

        public override void Revert(EffectContext ctx)
        {
        }

        private void CollectUnlocked(CheckpointsManager manager)
        {
            unlocked.Clear();

            // The backing list rather than the Checkpoints property: interop generates the
            // read-only interface without a usable Count or indexer.
            var all = manager.allCheckpoints;
            if (all == null)
            {
                return;
            }

            for (int i = 0; i < all.Count; i++)
            {
                InteractableCheckpoint checkpoint = all[i];
                if (checkpoint != null && checkpoint.IsUnlocked())
                {
                    unlocked.Add(checkpoint);
                }
            }

            unlocked.Sort((a, b) => a.PosY.CompareTo(b.PosY));
        }

        /// <summary>Picks the checkpoint N steps away in this effect's direction, or null.</summary>
        private InteractableCheckpoint Resolve(float height, int jumps)
        {
            if (direction > 0)
            {
                for (int i = 0; i < unlocked.Count; i++)
                {
                    if (unlocked[i].PosY > height + Epsilon)
                    {
                        return unlocked[Mathf.Min(i + jumps - 1, unlocked.Count - 1)];
                    }
                }

                return null;
            }

            for (int i = unlocked.Count - 1; i >= 0; i--)
            {
                if (unlocked[i].PosY < height - Epsilon)
                {
                    return unlocked[Mathf.Max(i - jumps + 1, 0)];
                }
            }

            return null;
        }
    }
}
