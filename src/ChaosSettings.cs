using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using ChaosIsHard.Effects;
using UnityEngine.InputSystem;

namespace ChaosIsHard
{
    public enum HostSyncMode
    {
        /// <summary>Sync as host, fall back to local when there is a local equivalent.</summary>
        Auto,

        /// <summary>Never go through the network, even as host.</summary>
        ForceLocal,

        /// <summary>As a client, ask the server anyway. Only works if you are whitelisted.</summary>
        ForceRequest,
    }

    /// <summary>Config entries for one effect. Magnitude and Duration are null when unused.</summary>
    public sealed class EffectOptions
    {
        public ConfigEntry<bool> Enabled;
        public ConfigEntry<Key> Key;
        public ConfigEntry<float> Duration;
        public ConfigEntry<float> Magnitude;
    }

    /// <summary>
    /// Binds and options, stored in BepInEx/config/com.dani.chaosishard.cfg. Everything is
    /// generated from EffectCatalog, so the config file and the catalog cannot drift apart.
    ///
    /// The keys are configurable because on stream they are fired by Tikfinity or
    /// StreamerBot, and the bind the game receives depends on how the chat command is set up.
    /// </summary>
    public class ChaosSettings
    {
        /// <summary>The file every entry lives in, kept so the menu can save on demand.</summary>
        private readonly ConfigFile file;

        public ConfigEntry<Key> MenuKey { get; }
        public ConfigEntry<Key> PanicKey { get; }
        public ConfigEntry<Key> DiagnosticsKey { get; }
        public ConfigEntry<float> GlobalCooldown { get; }
        public ConfigEntry<RetriggerMode> Retrigger { get; }
        public ConfigEntry<bool> ChallengeMode { get; }
        public ConfigEntry<bool> AllowSharedAssetEffects { get; }
        public ConfigEntry<HostSyncMode> HostSync { get; }
        public ConfigEntry<LobbyMode> LobbyMode { get; }
        public ConfigEntry<bool> LogAllKeyPresses { get; }

        public ConfigEntry<float> SizeSpinInfluence { get; }
        public ConfigEntry<float> SizeWeightInfluence { get; }

        public ConfigEntry<float> OverlayScale { get; }

        public IReadOnlyDictionary<string, EffectOptions> Effects { get; }

        private readonly Dictionary<string, ConfigEntry<float>> tuning = new();

        /// <summary>
        /// The entry for one of the player tunables, bound the first time it is asked for.
        ///
        /// Lazy rather than bound in the constructor because the rows of the spin-to-torque
        /// table are only discovered once a live asset is in hand, long after this object
        /// exists. Binding the same key twice is not a problem, BepInEx hands back the entry
        /// it already has.
        ///
        /// The default is NaN, meaning "leave whatever the game has". Half of these fields
        /// have no documented default, and writing a guess into an asset shared by the whole
        /// session would change the game for someone who never opened the menu. That is also
        /// why there is no AcceptableValueRange here, it would reject NaN: the menu clamps
        /// from TuningDef.Min/Max instead.
        /// </summary>
        internal ConfigEntry<float> TuningEntry(Tuning.TuningDef def)
        {
            if (!tuning.TryGetValue(def.Id, out ConfigEntry<float> entry))
            {
                entry = file.Bind("Tuning", def.Id, float.NaN,
                    $"{def.Help} NaN keeps the game's own value.");

                tuning[def.Id] = entry;
            }

            return entry;
        }

        /// <summary>
        /// Fires with "Section/Key" whenever any entry changes, whether it was edited in the
        /// menu, loaded from a preset or typed into the .cfg while the game is running.
        /// ChaosNetwork uses it to push a change out at once instead of waiting for its
        /// background sweep to come round to it.
        /// </summary>
        public event Action<string> SettingChanged;

        public ChaosSettings(ConfigFile config)
        {
            file = config;

            file.SettingChanged += (_, args) =>
            {
                ConfigDefinition definition = args.ChangedSetting.Definition;
                SettingChanged?.Invoke($"{definition.Section}/{definition.Key}");
            };

            MenuKey = config.Bind("General", "MenuKey", Key.Insert,
                "Opens the in-game settings menu.");

            PanicKey = config.Bind("General", "PanicKey", Key.Numpad0,
                "Reverts every active effect right now.");

            DiagnosticsKey = config.Bind("General", "DiagnosticsKey", Key.NumpadPeriod,
                "Dumps player scale, gravity and multiplier ranges to the BepInEx log. " +
                "Only useful when reporting a problem.");

            GlobalCooldown = config.Bind("General", "GlobalCooldown", 0.25f,
                new ConfigDescription(
                    "Seconds before the same effect can fire again. Absorbs the double " +
                    "key presses some stream integrations send.",
                    new AcceptableValueRange<float>(0f, 10f)));

            Retrigger = config.Bind("General", "Retrigger", RetriggerMode.Refresh,
                "What happens when an active effect is triggered again. Refresh resets the " +
                "timer, Extend adds to it, Ignore drops the command.");

            ChallengeMode = config.Bind("General", "ChallengeMode", false,
                "Effects stay on until you turn them off instead of expiring. Press an " +
                "effect's key again to remove it. For building a run with a fixed set of " +
                "handicaps.");

            AllowSharedAssetEffects = config.Bind("General", "AllowSharedAssetEffects", true,
                "Enables the effects that write to the game's shared player settings asset " +
                "(moon_jump, ice, spin). They are reverted on a timer and on exit, but a hard " +
                "crash mid-effect leaves the tuning changed until the game is restarted.");

            HostSync = config.Bind("General", "HostSyncMode", HostSyncMode.Auto,
                "Auto syncs to the whole lobby when you host and falls back to local otherwise. " +
                "ForceLocal never touches the network. ForceRequest asks the server even as a " +
                "client, which only works if the server has whitelisted your Steam id.");

            LobbyMode = config.Bind("General", "LobbyMode", ChaosIsHard.LobbyMode.Shared,
                "Shared: what you fire as host hits everyone, and your settings decide how it " +
                "behaves. Personal: everyone for themselves, each player fires their own " +
                "effects with their own settings and nothing lands on anybody else. Only the " +
                "host's choice counts; a client follows whatever the host is in.");

            LogAllKeyPresses = config.Bind("General", "LogAllKeyPresses", false,
                "Logs every key the game sees. Use it to check what your stream integration " +
                "is actually sending when a bind does not fire.");

            SizeSpinInfluence = config.Bind("Size", "SpinInfluence", 0.8f,
                new ConfigDescription(
                    "How much of the spin change that resizing causes on its own gets " +
                    "cancelled out. 0 is the game untouched: a tiny Flippy spins like a top " +
                    "and a huge one barely turns, because PhysX builds the inertia from the " +
                    "scaled collider. 1 divides that out so the spin rate feels the same at " +
                    "any size. Above 1 it overshoots and reverses which size turns faster.",
                    new AcceptableValueRange<float>(0f, 1.5f)));

            SizeWeightInfluence = config.Bind("Size", "WeightInfluence", 1f,
                new ConfigDescription(
                    "How much being resized changes Flippy's weight. Mass is multiplied by " +
                    "the size raised to this, so 3 is the realistic volume scaling and 0 " +
                    "leaves the weight alone. It also feeds the spin, since the inertia " +
                    "PhysX builds grows with mass as well as with size.",
                    new AcceptableValueRange<float>(0f, 3f)));

            OverlayScale = config.Bind("UI", "Scale", 1f,
                new ConfigDescription("Overlay size.", new AcceptableValueRange<float>(0.5f, 2.5f)));

            var effects = new Dictionary<string, EffectOptions>(EffectCatalog.All.Length);

            foreach (EffectDef def in EffectCatalog.All)
            {
                string section = "Effect." + def.Id;
                var options = new EffectOptions
                {
                    Enabled = config.Bind(section, "Enabled", def.DefaultEnabled, def.Help),
                    Key = config.Bind(section, "Key", def.DefaultKey,
                        "Key that fires it. Set it to None to leave it unbound."),
                };

                if (def.HasDuration)
                {
                    options.Duration = config.Bind(section, "Duration", def.DefaultDuration,
                        new ConfigDescription("Seconds the effect lasts.",
                            new AcceptableValueRange<float>(0f, 120f)));
                }

                if (def.HasMagnitude)
                {
                    options.Magnitude = config.Bind(section, "Magnitude", def.DefaultMagnitude,
                        new ConfigDescription(def.MagnitudeHelp,
                            new AcceptableValueRange<float>(def.MinMagnitude, def.MaxMagnitude)));
                }

                effects[def.Id] = options;
            }

            Effects = effects;
        }

        /// <summary>
        /// The key binds, which are what a "binds" preset carries.
        ///
        /// Kept separate from the parameters because the two are shared for different
        /// reasons: a preset of parameters describes how the game should feel and travels
        /// between people, while binds are personal and depend on what a stream integration
        /// is set up to send.
        /// </summary>
        public IEnumerable<ConfigEntryBase> BindEntries()
        {
            yield return MenuKey;
            yield return PanicKey;
            yield return DiagnosticsKey;

            foreach (EffectDef def in EffectCatalog.All)
            {
                yield return Effects[def.Id].Key;
            }
        }

        /// <summary>Everything that is not a key bind, which is what a "params" preset carries.</summary>
        public IEnumerable<ConfigEntryBase> ParamEntries()
        {
            yield return GlobalCooldown;
            yield return Retrigger;
            yield return ChallengeMode;
            yield return AllowSharedAssetEffects;
            yield return HostSync;
            yield return LobbyMode;
            yield return LogAllKeyPresses;
            yield return SizeSpinInfluence;
            yield return SizeWeightInfluence;
            yield return OverlayScale;

            foreach (EffectDef def in EffectCatalog.All)
            {
                EffectOptions options = Effects[def.Id];

                yield return options.Enabled;

                if (options.Duration != null)
                {
                    yield return options.Duration;
                }

                if (options.Magnitude != null)
                {
                    yield return options.Magnitude;
                }
            }

            // Last, and read from the catalog rather than from the dictionary, so the rows
            // discovered from the live asset are included once they exist.
            foreach (Tuning.TuningDef def in Tuning.TuningCatalog.All)
            {
                yield return TuningEntry(def);
            }
        }

        /// <summary>
        /// Writes everything to disk. Called when the menu closes, so settings survive a
        /// crash or an alt-F4 rather than only a clean shutdown.
        /// </summary>
        public void Save()
        {
            try
            {
                file.Save();
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not save the settings: {ex}");
            }
        }

        public EffectOptions For(string effectId) =>
            Effects.TryGetValue(effectId, out EffectOptions options) ? options : null;

        /// <summary>
        /// Warns about two enabled effects sharing a key, which is the most common
        /// configuration mistake and is otherwise silent.
        /// </summary>
        public void Validate()
        {
            var seen = new Dictionary<Key, string>();

            void Claim(Key key, string owner)
            {
                if (key == Key.None)
                {
                    return;
                }

                if (seen.TryGetValue(key, out string previous))
                {
                    ChaosPlugin.Logger.LogWarning(
                        $"Key {key} is bound to both '{previous}' and '{owner}'. Only one of them will fire.");
                    return;
                }

                seen[key] = owner;
            }

            Claim(MenuKey.Value, "General.MenuKey");
            Claim(PanicKey.Value, "General.PanicKey");
            Claim(DiagnosticsKey.Value, "General.DiagnosticsKey");

            foreach (EffectDef def in EffectCatalog.All)
            {
                EffectOptions options = Effects[def.Id];
                if (options.Enabled.Value)
                {
                    Claim(options.Key.Value, def.Id);
                }
            }
        }

        /// <summary>One line listing what is enabled, for the load message.</summary>
        public string Summary()
        {
            var builder = new StringBuilder();
            int enabled = 0;

            foreach (EffectDef def in EffectCatalog.All)
            {
                EffectOptions options = Effects[def.Id];
                if (!options.Enabled.Value)
                {
                    continue;
                }

                if (enabled > 0)
                {
                    builder.Append(", ");
                }

                builder.Append(def.Id).Append('=').Append(options.Key.Value);
                enabled++;
            }

            return $"{enabled}/{EffectCatalog.All.Length} effects enabled: {builder}";
        }
    }
}
