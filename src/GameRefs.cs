using System;
using EHS;
using EHS.Bootstraps;
using UnityEngine.SceneManagement;

namespace ChaosIsHard
{
    /// <summary>
    /// Resolves the game objects the effects need.
    ///
    /// PlayerRef.LocalPlayer is deliberately never cached across frames: an IL2CPP wrapper
    /// kept over a respawn points at freed memory and crashes the process. Only the scene
    /// managers are cached, and they are dropped when the scene changes.
    /// </summary>
    internal static class GameRefs
    {
        private static GameplayModifiersManager modifiers;
        private static CheckpointsManager checkpoints;
        private static int cachedSceneHandle;

        public static PlayerRef LocalPlayer => PlayerRef.LocalPlayer;

        public static int SceneHandle => SceneManager.GetActiveScene().handle;

        /// <summary>Instance id of the current local player, or 0 when there is none.</summary>
        public static int PlayerIdentity
        {
            get
            {
                PlayerRef player = PlayerRef.LocalPlayer;
                return player == null ? 0 : player.GetInstanceID();
            }
        }

        /// <summary>
        /// True while the game is in a state where applying an effect would be unfair or
        /// would fight the game's own transitions.
        ///
        /// Goes through GameCompat because not every build has all of these flags.
        /// </summary>
        public static bool IsBusy =>
            GameCompat.IsGameEnded ||
            GameCompat.IsPauseMenuShown ||
            GameCompat.IsGameFrozen ||
            GameCompat.IsBeingRespawned ||
            GameCompat.IsBeingSummoned ||
            GameCompat.IsCustomizationScreenShown;

        public static GameplayModifiersManager Modifiers
        {
            get
            {
                Invalidate();

                if (modifiers == null)
                {
                    modifiers = Resolve()?.GameplayModifiersManager;
                }

                return modifiers;
            }
        }

        public static CheckpointsManager Checkpoints
        {
            get
            {
                Invalidate();

                if (checkpoints == null)
                {
                    checkpoints = Resolve()?.CheckpointsManager;
                }

                return checkpoints;
            }
        }

        public static void Clear()
        {
            modifiers = null;
            checkpoints = null;
            cachedSceneHandle = 0;
        }

        private static GameReferences Resolve()
        {
            try
            {
                return PlayerRef.LocalPlayer?.GameRefs;
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not reach GameReferences: {ex}");
                return null;
            }
        }

        private static void Invalidate()
        {
            int handle = SceneHandle;
            if (handle == cachedSceneHandle)
            {
                return;
            }

            cachedSceneHandle = handle;
            modifiers = null;
            checkpoints = null;
        }
    }
}
