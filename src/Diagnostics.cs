using System;
using System.Text;
using ChaosIsHard.Effects;
using EHS;
using UnityEngine;

namespace ChaosIsHard
{
    /// <summary>
    /// One-shot dump answering the questions that cannot be settled by reading the game's
    /// assemblies, because the interop only carries signatures and not method bodies:
    ///
    ///  - does the size multiplier scale the collider, or only the visual? If only the
    ///    visual, "tiny" is cosmetic and does not let you through gaps.
    ///  - does the local gravity multiplier write the global Physics.gravity, which would
    ///    reach every rigidbody in the scene rather than just Flippy?
    ///  - what range does IsValidMultiplier accept? Out-of-range values are a silent no-op
    ///    and look exactly like a broken mod.
    ///
    /// It runs over three frames so a FixedUpdate can land in between, and puts everything
    /// back afterwards.
    /// </summary>
    internal sealed class Diagnostics
    {
        private static readonly float[] ProbeValues =
            { -1f, 0f, 0.01f, 0.1f, 0.25f, 0.5f, 1f, 2f, 3f, 5f, 10f, 100f };

        private const float TestSize = 0.35f;
        private const float TestGravity = 0.25f;

        private int phase;
        private float nextPhaseAt;

        private float savedSize;
        private float savedLocalGravity;
        private bool changedSize;

        public bool Running => phase > 0;

        public void Trigger()
        {
            if (phase != 0)
            {
                return;
            }

            phase = 1;
            nextPhaseAt = 0f;
        }

        public void Tick()
        {
            if (phase == 0 || Time.unscaledTime < nextPhaseAt)
            {
                return;
            }

            try
            {
                switch (phase)
                {
                    case 1:
                        RunFirstPhase();
                        break;

                    case 2:
                        RunSecondPhase();
                        break;

                    default:
                        Restore();
                        break;
                }
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Diagnostics failed in phase {phase}: {ex}");
                phase = 0;
            }
        }

        private void RunFirstPhase()
        {
            PlayerRef player = GameRefs.LocalPlayer;
            GameplayModifiersManager manager = GameRefs.Modifiers;

            if (player == null || manager == null)
            {
                ChaosPlugin.Logger.LogWarning("Diagnostics need to run in-game with a player present.");
                phase = 0;
                return;
            }

            ChaosPlugin.Logger.LogInfo("===== ChaosIsHard diagnostics =====");
            ChaosPlugin.Logger.LogInfo($"role={NetRole.Label} scene={GameRefs.SceneHandle}");

            ProbeMultiplierRange(manager);

            // Full asset dump first: it is what TuningCatalog is written against, and unlike
            // the size and gravity probes below it costs nothing and changes nothing.
            Tuning.SettingsDump.Log(player.Settings);

            ChaosPlugin.Logger.LogInfo("--- before ---");
            DumpScale(player);
            DumpGravity(manager);

            savedLocalGravity = manager.LocalGravityMultiplier;
            manager.SetLocalGravityMultiplier(TestGravity);

            // Size only exists as a synced value, so this half of the test needs the server.
            if (NetRole.IsHost)
            {
                savedSize = manager.SyncedSizeMultiplier;
                manager.SetSyncedSizeMultiplierServer(TestSize);
                manager.ApplySizeToCurrentPlayers();
                changedSize = true;
            }
            else
            {
                ChaosPlugin.Logger.LogInfo("Not hosting: skipping the size test, it needs the server.");
            }

            phase = 2;
            nextPhaseAt = Time.unscaledTime + 0.3f;
        }

        private void RunSecondPhase()
        {
            PlayerRef player = GameRefs.LocalPlayer;
            GameplayModifiersManager manager = GameRefs.Modifiers;

            if (player != null && manager != null)
            {
                ChaosPlugin.Logger.LogInfo($"--- after (size={TestSize} gravity={TestGravity}) ---");
                DumpScale(player);
                DumpGravity(manager);
                ChaosPlugin.Logger.LogInfo(
                    "Compare the collider bounds above. If only the visual transform changed, " +
                    "the size effect is cosmetic and does not change collision.");
            }

            phase = 3;
            nextPhaseAt = Time.unscaledTime + 0.1f;
        }

        private void Restore()
        {
            GameplayModifiersManager manager = GameRefs.Modifiers;

            if (manager != null)
            {
                manager.SetLocalGravityMultiplier(savedLocalGravity);

                if (changedSize)
                {
                    manager.SetSyncedSizeMultiplierServer(savedSize);
                    manager.ApplySizeToCurrentPlayers();
                }
            }

            changedSize = false;
            phase = 0;
            ChaosPlugin.Logger.LogInfo("===== diagnostics done, values restored =====");
        }

        private static void ProbeMultiplierRange(GameplayModifiersManager manager)
        {
            var line = new StringBuilder("IsValidMultiplier:");

            foreach (float value in ProbeValues)
            {
                bool valid;
                try
                {
                    valid = manager.IsValidMultiplier(value, "chaosishard-probe");
                }
                catch (Exception ex)
                {
                    ChaosPlugin.Logger.LogWarning($"IsValidMultiplier({value}) threw: {ex.Message}");
                    continue;
                }

                line.Append(' ').Append(value).Append('=').Append(valid ? "ok" : "NO");
            }

            ChaosPlugin.Logger.LogInfo(line.ToString());
        }

        private static void DumpScale(PlayerRef player)
        {
            Transform root = player.transform;
            ChaosPlugin.Logger.LogInfo(
                $"root '{root.name}' localScale={root.localScale} lossyScale={root.lossyScale}");

            Transform visual = player.PlayerVisualHandler?.PlayerVisualT;
            if (visual != null)
            {
                ChaosPlugin.Logger.LogInfo(
                    $"visual '{visual.name}' localScale={visual.localScale} lossyScale={visual.lossyScale}");
            }

            // One level only: three levels buried the interesting lines under a hundred
            // rows of skins, stickers and phone UI.
            DumpHierarchy(root, 0, 1);

            // World-space bounds are the honest answer: that is what actually collides.
            var colliders = player.gameObject.GetComponentsInChildren<Collider>(true);

            for (int i = 0; i < colliders.Length; i++)
            {
                Collider collider = colliders[i];
                if (collider == null)
                {
                    continue;
                }

                // Material and layer are here for the bouncy and bumper-cars effects: which
                // collider actually meets the ground, and what its physics material is,
                // cannot be read out of the interop.
                PhysicsMaterial material = collider.sharedMaterial;
                int layer = collider.gameObject.layer;

                ChaosPlugin.Logger.LogInfo(
                    $"collider '{collider.name}' enabled={collider.enabled} trigger={collider.isTrigger} " +
                    $"bounds={collider.bounds.size} layer={layer} ({LayerMask.LayerToName(layer)}) " +
                    $"material={(material == null ? "none" : material.name)} " +
                    $"bounciness={(material == null ? -1f : material.bounciness)} " +
                    $"combine={(material == null ? "-" : material.bounceCombine.ToString())}");

                ChaosPlugin.Logger.LogInfo(
                    $"  layer {layer} self-collision ignored: {Physics.GetIgnoreLayerCollision(layer, layer)}");
            }

            if (player.Rb != null)
            {
                ChaosPlugin.Logger.LogInfo(
                    $"rb mass={player.Rb.mass} centerOfMass={player.Rb.worldCenterOfMass} " +
                    $"linearDamping={player.Rb.linearDamping} angularDamping={player.Rb.angularDamping} " +
                    $"maxAngularVelocity={player.Rb.maxAngularVelocity} " +
                    $"isKinematic={player.Rb.isKinematic} constraints={player.Rb.constraints}");
            }

            if (player.Settings != null)
            {
                ChaosPlugin.Logger.LogInfo(
                    $"settings TorqueStrength={player.Settings.TorqueStrength} " +
                    $"MaxAngularVelocity={player.Settings.MaxAngularVelocity} " +
                    $"AngularVelocityDemultiplier={player.Settings.AngularVelocityDemultiplier}");
            }
        }

        private static void DumpHierarchy(Transform node, int depth, int maxDepth)
        {
            if (depth >= maxDepth)
            {
                return;
            }

            for (int i = 0; i < node.childCount; i++)
            {
                Transform child = node.GetChild(i);
                ChaosPlugin.Logger.LogInfo($"{new string(' ', (depth + 1) * 2)}{child.name} localScale={child.localScale}");
                DumpHierarchy(child, depth + 1, maxDepth);
            }
        }

        private static void DumpGravity(GameplayModifiersManager manager)
        {
            ChaosPlugin.Logger.LogInfo(
                $"Physics.gravity={Physics.gravity} base={manager.BaseGravityMultiplier} " +
                $"local={manager.LocalGravityMultiplier} synced={manager.SyncedGravityMultiplier} " +
                $"effective={manager.EffectiveGravityMultiplier} " +
                $"size={manager.SyncedSizeMultiplier} timeScale={manager.SyncedTimeScaleMultiplier} " +
                $"Time.timeScale={Time.timeScale}");
        }
    }
}
