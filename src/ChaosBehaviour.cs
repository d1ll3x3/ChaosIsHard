using System;
using ChaosIsHard.Effects;
using ChaosIsHard.Menu;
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

        private void Awake()
        {
            hotkeys = new HotkeySource();
            hotkeys.Start(ChaosPlugin.Settings);

            overlay = new ChaosOverlay();
            diagnostics = new Diagnostics();
            menu = new ChaosMenu(ChaosPlugin.Settings);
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

                if (InputReader.WasPressedThisFrame(settings.MenuKey.Value))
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

                // Runs on host and client alike: it is driven by the synced size, which is
                // the same number everywhere, so both sides land on the same physics.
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
                ChaosPlugin.Runner?.RevertAll("shutdown");
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Error shutting down: {ex}");
            }
        }
    }
}
