using System;
using ChaosIsHard.Effects;
using ChaosIsHard.Menu;
using ChaosIsHard.Sync;
using ChaosIsHard.Tuning;
using UnityEngine;

namespace ChaosIsHard
{
    /// <summary>
    /// Resident component: drains the command queue, ticks the runner and draws the HUD.
    /// Needs the IntPtr constructor for IL2CPP interop.
    /// </summary>
    public class ChaosBehaviour : MonoBehaviour
    {
        public ChaosBehaviour(IntPtr ptr) : base(ptr) { }

        private HotkeySource hotkeys;
        private ChaosOverlay overlay;
        private Diagnostics diagnostics;
        private ChaosMenu menu;
        private RemoteEffectMirror mirror;
        private SizeSideEffects sizeSideEffects;
        private PlayerTuning playerTuning;
        private PersonalSize personalSize;

        private void Awake()
        {
            hotkeys = new HotkeySource();
            hotkeys.Start(ChaosPlugin.Settings);

            // Handed to ChaosNetwork rather than reached for statically: it owns the state,
            // the network only carries it.
            personalSize = new PersonalSize();
            ChaosNetwork.Sizes = personalSize;

            overlay = new ChaosOverlay();
            diagnostics = new Diagnostics();
            playerTuning = new PlayerTuning(ChaosPlugin.Settings);
            menu = new ChaosMenu(ChaosPlugin.Settings, playerTuning);
            mirror = new RemoteEffectMirror(ChaosPlugin.Settings);
            sizeSideEffects = new SizeSideEffects(ChaosPlugin.Settings);
        }

        private void Update()
        {
            try
            {
                ChaosSettings settings = ChaosPlugin.Settings;

                // Publishes the host's state, or brings a client in line with it.
                ChaosNetwork.Tick(ChaosPlugin.Runner);

                // Writes the tuned values into the shared player settings asset, and picks up
                // the spin-to-torque rows the first time a live asset shows up.
                playerTuning.Tick();

                // Not while a preset name is being typed: the menu key could well be a letter.
                if (!menu.IsCapturingText && InputReader.WasPressedThisFrame(settings.MenuKey.Value))
                {
                    menu.Toggle();
                }

                if (menu.IsOpen)
                {
                    // Effect hotkeys stay off while the menu has the keyboard, otherwise
                    // navigating it would fire whatever the arrow keys are bound to.
                    menu.Tick();
                    ChaosPlugin.Runner.Tick();
                    mirror.Tick();
                    personalSize.Tick();
                    sizeSideEffects.Tick();
                    return;
                }

                if (InputReader.WasPressedThisFrame(settings.PanicKey.Value))
                {
                    ChaosPlugin.Runner.RevertAll("panic key");
                }

                if (InputReader.WasPressedThisFrame(settings.DiagnosticsKey.Value))
                {
                    diagnostics.Trigger();
                }

                diagnostics.Tick();

                hotkeys.Poll();

                // Commands are only ever consumed here, on the main thread. A future Twitch
                // source runs on a background thread and can do nothing but enqueue.
                while (ChaosCommandQueue.TryDequeue(out ChaosCommand cmd))
                {
                    ChaosPlugin.Runner.Trigger(cmd);
                }

                ChaosPlugin.Runner.Tick();
                mirror.Tick();

                // Both run on host and client alike. Personal sizes have to be applied by
                // every machine for everyone to look right, and the side effects are driven
                // by whichever size is in force, so both sides land on the same physics.
                personalSize.Tick();
                sizeSideEffects.Tick();
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Error in Update: {ex}");
            }
        }

        private void FixedUpdate()
        {
            try
            {
                ChaosPlugin.Runner.FixedTick();
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Error in FixedUpdate: {ex}");
            }
        }

        private void OnGUI()
        {
            try
            {
                MouseInput.BeginFrame();

                if (menu.IsOpen)
                {
                    menu.Draw();
                }

                overlay.Draw(ChaosPlugin.Runner, mirror);
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Error drawing the HUD: {ex}");
            }
        }

        private void OnDestroy()
        {
            try
            {
                hotkeys?.Stop();
                sizeSideEffects?.Revert();
                personalSize?.Revert();
                ChaosPlugin.Runner?.RevertAll("shutdown");

                // Last, so it undoes the tuning after the effects have let go of the asset.
                playerTuning?.Revert();
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Error shutting down: {ex}");
            }
        }
    }
}
