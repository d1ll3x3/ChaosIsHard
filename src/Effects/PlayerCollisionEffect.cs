using System.Collections.Generic;
using EHS;
using UnityEngine;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Lets players bump into each other, and lets them jump off each other.
    ///
    /// Players normally sit on a layer that is set to ignore itself, so everyone walks
    /// through everyone. This clears that ignore for the duration and puts it back after.
    ///
    /// It is a local physics setting, so each client has to run it for themselves to feel
    /// the collision. Remote players are driven by their NetworkTransform rather than by
    /// local physics, so expect them to shove you rather than the two of you trading
    /// momentum the way two local rigidbodies would.
    /// </summary>
    public sealed class PlayerCollisionEffect : EffectBase
    {
        private readonly List<int> layers = new();
        private readonly List<bool> saved = new();

        private bool wasTouchingPlayer;

        public override bool Prepare(EffectContext ctx, out ChaosCommandResult reject)
        {
            if (GameRefs.LocalPlayer == null)
            {
                reject = ChaosCommandResult.RejectedState;
                return false;
            }

            reject = ChaosCommandResult.Applied;
            return true;
        }

        public override void Apply(EffectContext ctx)
        {
            Restore();

            CollectLayers();

            foreach (int layer in layers)
            {
                saved.Add(Physics.GetIgnoreLayerCollision(layer, layer));
                Physics.IgnoreLayerCollision(layer, layer, false);
            }

            wasTouchingPlayer = false;

            ChaosPlugin.Logger.LogInfo(
                $"player_collisions: enabled on layer(s) {string.Join(", ", LayerNames())}");
        }

        /// <summary>
        /// Gives the jump back when you land on someone.
        ///
        /// Adding the player layer to GroundContact.groundLayers was the obvious way and it
        /// is wrong: the game looks up a registered Ground component for anything in that
        /// mask and floods the log with "Missing ground registration for collider
        /// 'NetworkPlayer(Clone)'" when it cannot find one. Players are not ground and the
        /// game means it.
        ///
        /// So the contact is detected here instead and the jump reset directly, on the
        /// moment of touching rather than continuously, so resting against someone does not
        /// hand out an endless supply of jumps.
        /// </summary>
        public override void FixedTick(EffectContext ctx)
        {
            PlayerRef player = GameRefs.LocalPlayer;
            Collider self = player?.PlayerCollider;

            if (self == null)
            {
                return;
            }

            bool touching = IsTouchingAnotherPlayer(player, self);

            if (touching && !wasTouchingPlayer)
            {
                player.MovementJump?.ResetJumpStateImmediate();
            }

            wasTouchingPlayer = touching;
        }

        public override void Revert(EffectContext ctx)
        {
            Restore();
        }

        private static bool IsTouchingAnotherPlayer(PlayerRef self, Collider selfCollider)
        {
            var players = PlayerRef.connectedPlayersClient;
            if (players == null)
            {
                return false;
            }

            Bounds bounds = selfCollider.bounds;

            for (int i = 0; i < players.Count; i++)
            {
                PlayerRef other = players[i];

                if (other == null || other.GetInstanceID() == self.GetInstanceID())
                {
                    continue;
                }

                Collider otherCollider = other.PlayerCollider;

                // Bounds rather than a real contact test: the collision itself is handled by
                // PhysX, this only has to notice that the two are in the same place.
                if (otherCollider != null && bounds.Intersects(otherCollider.bounds))
                {
                    return true;
                }
            }

            return false;
        }

        private void Restore()
        {
            for (int i = 0; i < layers.Count && i < saved.Count; i++)
            {
                Physics.IgnoreLayerCollision(layers[i], layers[i], saved[i]);
            }

            layers.Clear();
            saved.Clear();
            wasTouchingPlayer = false;
        }

        /// <summary>
        /// Every distinct layer the players' colliders sit on. Read from the live objects
        /// rather than hardcoded, since layer numbering is free to change between builds.
        /// </summary>
        private void CollectLayers()
        {
            var players = PlayerRef.connectedPlayersClient;

            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    AddLayer(players[i]);
                }
            }

            AddLayer(GameRefs.LocalPlayer);
        }

        private void AddLayer(PlayerRef player)
        {
            if (player == null)
            {
                return;
            }

            Collider collider = player.PlayerCollider;
            int layer = collider != null ? collider.gameObject.layer : player.gameObject.layer;

            if (!layers.Contains(layer))
            {
                layers.Add(layer);
            }
        }

        private IEnumerable<string> LayerNames()
        {
            foreach (int layer in layers)
            {
                yield return $"{layer} ({LayerMask.LayerToName(layer)})";
            }
        }
    }
}
