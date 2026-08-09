using System;
using ChaosIsHard.Effects;
using ChaosIsHard.Sync;
using EHS;
using UnityEngine;

namespace ChaosIsHard.Tuning
{
    /// <summary>
    /// Keeps the player tunables the menu edits written into PlayerSettingsSO.
    ///
    /// The asset lives for the whole session, so this is not a per-frame writer: it applies
    /// once and then only again when the player instance changes or the catalog grows. It
    /// stays out of the way while an effect holds the asset, since the effect is already
    /// computing its value from the same baseline and would only be fighting it.
    /// </summary>
    internal sealed class PlayerTuning
    {
        private readonly ChaosSettings settings;

        private int appliedPlayerId = -1;
        private int appliedCatalogVersion = -1;
        private int appliedRemoteVersion = -1;
        private bool applied;

        public PlayerTuning(ChaosSettings settings)
        {
            this.settings = settings;
        }

        public void Tick()
        {
            PlayerSettingsSO asset = GameRefs.LocalPlayer?.Settings;
            if (asset == null)
            {
                return;
            }

            // Discovery needs a live asset, and it grows the catalog, so the snapshot has to
            // be taken again afterwards to cover the rows that just appeared.
            SharedAssetGuard.Capture(asset);
            TuningCatalog.Discover(asset);
            SharedAssetGuard.Capture(asset);

            int playerId = GameRefs.PlayerIdentity;

            if (applied &&
                playerId == appliedPlayerId &&
                TuningCatalog.Version == appliedCatalogVersion &&
                RemoteParams.Version == appliedRemoteVersion)
            {
                return;
            }

            if (SharedAssetGuard.InUse)
            {
                // Rewriting the baseline now would stomp on a running effect. Nothing is
                // lost by waiting: this runs again next frame.
                return;
            }

            ApplyAll();

            appliedPlayerId = playerId;
            appliedCatalogVersion = TuningCatalog.Version;
            appliedRemoteVersion = RemoteParams.Version;
            applied = true;
        }

        /// <summary>Writes every configured tunable. Used on load and after a preset changes.</summary>
        public void ApplyAll()
        {
            PlayerSettingsSO asset = GameRefs.LocalPlayer?.Settings;
            if (asset == null)
            {
                return;
            }

            foreach (TuningDef def in TuningCatalog.All)
            {
                Apply(def, asset);
            }
        }

        /// <summary>Writes one tunable. Called by the menu on every edit.</summary>
        public void Apply(TuningDef def) => Apply(def, GameRefs.LocalPlayer?.Settings);

        /// <summary>
        /// The value in effect: the host's when there is one, then whatever is configured
        /// locally, and the game's own value when nothing has been configured at all.
        /// </summary>
        public float Effective(TuningDef def)
        {
            float configured = Synced.Value(settings.TuningEntry(def));
            return float.IsNaN(configured) ? SharedAssetGuard.VanillaValue(def.Id) : configured;
        }

        public bool IsDefault(TuningDef def) =>
            float.IsNaN(Synced.Value(settings.TuningEntry(def)));

        /// <summary>True when this value is coming from the host and cannot be edited here.</summary>
        public bool IsFromHost(TuningDef def) => Synced.FromHost(settings.TuningEntry(def));

        /// <summary>Moves a tunable by a step, starting from whatever is in effect now.</summary>
        public void Adjust(TuningDef def, float delta)
        {
            float next = Mathf.Clamp((float)Math.Round(Effective(def) + delta, 4), def.Min, def.Max);
            settings.TuningEntry(def).Value = next;
            Apply(def);
        }

        /// <summary>Hands one tunable back to the game.</summary>
        public void Reset(TuningDef def)
        {
            settings.TuningEntry(def).Value = float.NaN;
            Apply(def);
        }

        /// <summary>Hands every tunable back to the game.</summary>
        public void ResetAll()
        {
            foreach (TuningDef def in TuningCatalog.All)
            {
                settings.TuningEntry(def).Value = float.NaN;
            }

            SharedAssetGuard.RestoreVanilla(GameRefs.LocalPlayer?.Settings);
            applied = false;
        }

        /// <summary>Puts the game's own values back, for shutdown.</summary>
        public void Revert()
        {
            SharedAssetGuard.RestoreVanilla(GameRefs.LocalPlayer?.Settings);
            applied = false;
        }

        /// <summary>Forces the next Tick to write everything again.</summary>
        public void Invalidate() => applied = false;

        private void Apply(TuningDef def, PlayerSettingsSO asset)
        {
            if (asset == null || def.Broken)
            {
                return;
            }

            float configured = Synced.Value(settings.TuningEntry(def));

            float value = float.IsNaN(configured)
                ? SharedAssetGuard.VanillaValue(def.Id)
                : Mathf.Clamp(configured, def.Min, def.Max);

            SharedAssetGuard.SetBaseline(asset, def, value);
        }
    }
}
