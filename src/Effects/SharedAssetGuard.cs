using System;
using System.Collections.Generic;
using ChaosIsHard.Tuning;
using EHS;

namespace ChaosIsHard.Effects
{
    /// <summary>
    /// Protects PlayerSettingsSO, which is a ScriptableObject shared by the whole session.
    /// Anything written to it stays written until something puts it back.
    ///
    /// There are two snapshots, both taken the first time the asset is seen:
    ///
    ///  - Vanilla never changes. It is what the game shipped with, and what "reset to game
    ///    defaults" and unloading the mod put back.
    ///  - Baseline is what the player has tuned in the menu, and starts out equal to Vanilla.
    ///    It is what effects are computed from and what they revert to, so a spin effect
    ///    expiring leaves the tuned torque in place rather than silently undoing it.
    ///
    /// One pair for the whole mod, plus a reference count. A snapshot per effect would be
    /// wrong: if two effects write the same field, the second would capture a value the first
    /// had already changed, and reverting would leave the contamination behind.
    /// </summary>
    internal static class SharedAssetGuard
    {
        private static readonly Dictionary<string, float> Vanilla = new();
        private static readonly Dictionary<string, float> Baseline = new();

        private static int users;

        // Kept from the first capture so the asset can still be restored when the player is
        // gone, which is exactly when the restore matters most.
        private static PlayerSettingsSO asset;

        public static bool Captured => asset != null;

        /// <summary>True while at least one effect is holding the asset.</summary>
        public static bool InUse => users > 0;

        /// <summary>
        /// Takes the snapshots for any tunable that does not have them yet. Safe to call
        /// every frame, and called again after TuningCatalog.Discover grows the list.
        /// </summary>
        public static void Capture(PlayerSettingsSO settings)
        {
            if (settings == null)
            {
                return;
            }

            asset = settings;

            // Called every frame from PlayerTuning, so the common case has to be free.
            if (Vanilla.Count == TuningCatalog.All.Count)
            {
                return;
            }

            bool first = Vanilla.Count == 0;

            foreach (TuningDef def in TuningCatalog.All)
            {
                if (Vanilla.ContainsKey(def.Id))
                {
                    continue;
                }

                float value = Read(settings, def);
                Vanilla[def.Id] = value;
                Baseline[def.Id] = value;
            }

            if (first)
            {
                // Logged so the values can be read back and restored by hand if the process
                // dies mid-effect. It is the only safety net possible in that case.
                ChaosPlugin.Logger.LogInfo($"[SNAPSHOT] {Describe()}");
            }
        }

        /// <summary>Takes the snapshots if needed and adds one user.</summary>
        public static void Acquire(PlayerSettingsSO settings)
        {
            if (settings == null)
            {
                return;
            }

            Capture(settings);
            users++;
        }

        /// <summary>Drops one user and restores the baseline once the last one is gone.</summary>
        public static void Release(PlayerSettingsSO settings)
        {
            if (users > 0)
            {
                users--;
            }

            if (users == 0)
            {
                RestoreAll(settings);
            }
        }

        /// <summary>
        /// Writes every baseline value back regardless of the reference count. Used on panic,
        /// on unload and when leaving to the menu.
        /// </summary>
        public static void RestoreAll(PlayerSettingsSO settings)
        {
            users = 0;
            Apply(settings, Baseline);
        }

        /// <summary>Puts the game's own values back and forgets everything that was tuned.</summary>
        public static void RestoreVanilla(PlayerSettingsSO settings)
        {
            users = 0;
            Apply(settings, Vanilla);

            foreach (string id in new List<string>(Vanilla.Keys))
            {
                Baseline[id] = Vanilla[id];
            }
        }

        /// <summary>The value the game shipped with, before the mod ever touched it.</summary>
        public static float VanillaValue(string id) =>
            Vanilla.TryGetValue(id, out float value) ? value : 0f;

        /// <summary>What effects are computed from and revert to.</summary>
        public static float BaselineValue(string id) =>
            Baseline.TryGetValue(id, out float value) ? value : 0f;

        public static bool HasBaseline(string id) => Baseline.ContainsKey(id);

        /// <summary>Moves the baseline and writes it through to the asset.</summary>
        public static void SetBaseline(PlayerSettingsSO settings, TuningDef def, float value)
        {
            if (def == null)
            {
                return;
            }

            Capture(settings);
            Baseline[def.Id] = value;
            Write(settings, def, value);
        }

        public static float Read(PlayerSettingsSO settings, TuningDef def)
        {
            try
            {
                return def.Read(settings);
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not read {def.Id}: {ex}");
                return 0f;
            }
        }

        public static void Write(PlayerSettingsSO settings, TuningDef def, float value)
        {
            if (settings == null || def == null || def.Broken)
            {
                return;
            }

            try
            {
                def.Write(settings, value);
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not write {def.Id}: {ex}");
            }
        }

        /// <summary>Overload for the effects, which know their tunable by id.</summary>
        public static void Write(PlayerSettingsSO settings, string id, float value) =>
            Write(settings, TuningCatalog.Find(id), value);

        private static void Apply(PlayerSettingsSO settings, Dictionary<string, float> values)
        {
            settings ??= asset;

            if (settings == null || values.Count == 0)
            {
                return;
            }

            foreach (TuningDef def in TuningCatalog.All)
            {
                if (values.TryGetValue(def.Id, out float value))
                {
                    Write(settings, def, value);
                }
            }
        }

        private static string Describe()
        {
            var parts = new List<string>(Vanilla.Count);

            foreach (KeyValuePair<string, float> entry in Vanilla)
            {
                parts.Add($"{entry.Key}={entry.Value}");
            }

            return string.Join(" ", parts);
        }
    }
}
