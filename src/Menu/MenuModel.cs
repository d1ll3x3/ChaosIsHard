using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using ChaosIsHard.Sync;
using ChaosIsHard.Tuning;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ChaosIsHard.Menu
{
    /// <summary>
    /// How a field behaves, which is what tells the mouse what a click on it means: stepping
    /// a number needs a direction and so gets arrows, everything else acts on the whole field.
    /// </summary>
    internal enum FieldKind
    {
        /// <summary>Stepped up and down, by arrows or by the ← → keys.</summary>
        Value,

        /// <summary>Flipped by any click or Enter.</summary>
        Toggle,

        /// <summary>Rebound by capturing the next key pressed.</summary>
        Key,

        /// <summary>Does its one thing and has nothing to step through.</summary>
        Button,
    }

    /// <summary>One editable value on a row.</summary>
    internal sealed class MenuField
    {
        public string Name;
        public Func<string> Text;
        public FieldKind Kind = FieldKind.Value;

        /// <summary>direction is -1 or +1; fast is the shift modifier.</summary>
        public Action<int, bool> Adjust;

        public Action Reset;

        public Action<Key> Bind;

        /// <summary>
        /// Non-null when this value is being decided elsewhere - in practice by the host -
        /// with the reason to show. A locked field is drawn greyed out and refuses edits,
        /// because letting it move while the host's value keeps winning would just look
        /// broken.
        /// </summary>
        public Func<string> LockedReason;

        /// <summary>Wider than a value field, so a label like "RESET ALL" fits.</summary>
        public float Width = 108f;
    }

    internal sealed class MenuRow
    {
        public string Label;

        /// <summary>Section headers are drawn but cannot be selected.</summary>
        public bool IsHeader;

        public MenuField[] Fields = Array.Empty<MenuField>();

        /// <summary>Greyed out and refused, with this reason shown.</summary>
        public Func<string> DisabledReason;
    }

    /// <summary>A page of the menu. Presets has no rows: it draws the preset browser instead.</summary>
    internal sealed class MenuTab
    {
        public string Title;
        public List<MenuRow> Rows = new();
        public bool IsPresets;
    }

    /// <summary>
    /// Builds the menu pages from the effect catalog, the tuning catalog and the config
    /// entries.
    ///
    /// Every field is a small adapter over a ConfigEntry, so editing in the menu and editing
    /// the .cfg by hand are the same thing, and the value ranges come from the config
    /// descriptions rather than being repeated here. The player tunables are the exception:
    /// their entries have no range (they use NaN to mean "leave the game alone") so the
    /// bounds come from TuningDef.
    /// </summary>
    internal static class MenuModel
    {
        public static List<MenuTab> Build(ChaosSettings settings, PlayerTuning tuning)
        {
            return new List<MenuTab>
            {
                EffectsTab(settings),
                Tunables("SPIN", TuningSection.Spin, tuning),
                Tunables("JUMP", TuningSection.Jump, tuning),
                Tunables("AIR", TuningSection.Air, tuning),
                GlobalTab(settings),
                new() { Title = "PRESETS", IsPresets = true },
            };
        }

        private static MenuTab EffectsTab(ChaosSettings settings)
        {
            var tab = new MenuTab { Title = "EFFECTS" };

            foreach (EffectDef def in EffectCatalog.All)
            {
                EffectOptions options = settings.Effects[def.Id];
                var fields = new List<MenuField>
                {
                    Toggle("on", options.Enabled, def.DefaultEnabled),
                    KeyBind("key", options.Key, def.DefaultKey),
                };

                if (options.Duration != null)
                {
                    fields.Add(Number("time", options.Duration, def.DefaultDuration, 0.5f, "0.0", "s"));
                }

                if (options.Magnitude != null)
                {
                    float step = Mathf.Max(0.01f, (def.MaxMagnitude - def.MinMagnitude) / 40f);
                    fields.Add(Number("amount", options.Magnitude, def.DefaultMagnitude, step, "0.00", ""));
                }

                EffectDef captured = def;
                tab.Rows.Add(new MenuRow
                {
                    Label = def.Display,
                    Fields = fields.ToArray(),
                    DisabledReason = () =>
                        captured.Scope == Effects.EffectScope.SharedAsset &&
                        !settings.AllowSharedAssetEffects.Value
                            ? "needs Shared tuning"
                            : null,
                });
            }

            return tab;
        }

        /// <summary>
        /// One page per group of player tunables. Built from the catalog, so the rows of the
        /// spin-to-torque table appear on their own once they have been discovered.
        /// </summary>
        private static MenuTab Tunables(string title, TuningSection section, PlayerTuning tuning)
        {
            var tab = new MenuTab { Title = title };

            foreach (TuningDef def in TuningCatalog.All)
            {
                if (def.Section != section)
                {
                    continue;
                }

                TuningDef captured = def;
                tab.Rows.Add(new MenuRow
                {
                    Label = def.Display,
                    Fields = new[] { TuningValue(def, tuning) },
                    DisabledReason = () => captured.Broken ? "read-only in this build" : null,
                });
            }

            if (tab.Rows.Count == 0)
            {
                tab.Rows.Add(new MenuRow { Label = "Get in-game to load these", IsHeader = true });
                return tab;
            }

            tab.Rows.Add(new MenuRow { Label = "", IsHeader = true });
            tab.Rows.Add(new MenuRow
            {
                Label = "Hand everything back to the game",
                Fields = new[] { Button("do", "RESET ALL", tuning.ResetAll, 140f) },
            });

            return tab;
        }

        private static MenuTab GlobalTab(ChaosSettings settings)
        {
            var tab = new MenuTab { Title = "GLOBAL" };

            // First, because it decides what everything under it even means.
            tab.Rows.Add(new MenuRow
            {
                Label = "Session mode",
                Fields = new[] { Enum("mode", settings.LobbyMode) },
                DisabledReason = () => Lobby.FollowingHost ? "the host decides this" : null,
            });

            tab.Rows.Add(Row("Challenge mode", Toggle("on", settings.ChallengeMode, false)));
            tab.Rows.Add(Row("Retrigger", Enum("mode", settings.Retrigger)));
            tab.Rows.Add(Row("Cooldown", Number("secs", settings.GlobalCooldown, 0.25f, 0.05f, "0.00", "s")));
            tab.Rows.Add(Row("Host sync", Enum("mode", settings.HostSync)));
            tab.Rows.Add(Row("Shared tuning", Toggle("on", settings.AllowSharedAssetEffects, false)));
            tab.Rows.Add(Row("Log key presses", Toggle("on", settings.LogAllKeyPresses, false)));

            tab.Rows.Add(new MenuRow { Label = "SIZE SIDE EFFECTS", IsHeader = true });

            // Named "spin fix" rather than "influence" because it compensates the coupling
            // the game already has, it does not add one.
            tab.Rows.Add(Row("Spin fix (0=raw 1=even)", Number("amount", settings.SizeSpinInfluence, 0.8f, 0.05f, "0.00", "")));
            tab.Rows.Add(Row("Weight influence", Number("amount", settings.SizeWeightInfluence, 1f, 0.05f, "0.00", "")));

            tab.Rows.Add(new MenuRow { Label = "INTERFACE", IsHeader = true });

            tab.Rows.Add(Row("Overlay size", Number("scale", settings.OverlayScale, 1f, 0.05f, "0.00", "x")));
            tab.Rows.Add(Row("Menu key", KeyBind("key", settings.MenuKey, Key.Insert)));
            tab.Rows.Add(Row("Panic key", KeyBind("key", settings.PanicKey, Key.Numpad0)));
            tab.Rows.Add(Row("Diagnostics key", KeyBind("key", settings.DiagnosticsKey, Key.NumpadPeriod)));

            return tab;
        }

        private static MenuRow Row(string label, params MenuField[] fields) =>
            new() { Label = label, Fields = fields };

        private static MenuField Toggle(string name, ConfigEntry<bool> entry, bool fallback) => new()
        {
            Name = name,
            Kind = FieldKind.Toggle,
            Text = () => Synced.Value(entry) ? "ON" : "off",
            Adjust = (_, _) => entry.Value = !entry.Value,
            Reset = () => entry.Value = fallback,
            LockedReason = HostLock(entry),
        };

        /// <summary>The "this is the host's call" marker, for any setting that gets synced.</summary>
        private static Func<string> HostLock(ConfigEntryBase entry) =>
            () => Synced.FromHost(entry) ? "set by the host" : null;

        private static MenuField Number(string name, ConfigEntry<float> entry, float fallback,
            float step, string format, string suffix)
        {
            // The bounds come from the config description, so the menu can never write a
            // value that BepInEx would reject when saving.
            var range = entry.Description?.AcceptableValues as AcceptableValueRange<float>;
            float min = range?.MinValue ?? 0f;
            float max = range?.MaxValue ?? 999f;

            return new MenuField
            {
                Name = name,
                Text = () => Synced.Value(entry).ToString(format) + suffix,
                Adjust = (direction, fast) =>
                {
                    float delta = step * direction * (fast ? 10f : 1f);
                    entry.Value = Mathf.Clamp((float)Math.Round(entry.Value + delta, 3), min, max);
                },
                Reset = () => entry.Value = fallback,
                LockedReason = HostLock(entry),
            };
        }

        /// <summary>
        /// A player tunable. Unset entries show the game's own value marked as such, so it is
        /// always clear whether a number is the mod's doing or the game's.
        /// </summary>
        private static MenuField TuningValue(TuningDef def, PlayerTuning tuning) => new()
        {
            Name = "value",
            Width = 150f,
            Text = () => tuning.Effective(def).ToString("0.###") + (tuning.IsDefault(def) ? " (game)" : ""),
            Adjust = (direction, fast) => tuning.Adjust(def, def.Step * direction * (fast ? 10f : 1f)),
            Reset = () => tuning.Reset(def),
            LockedReason = () => tuning.IsFromHost(def) ? "set by the host" : null,
        };

        private static MenuField Button(string name, string label, Action action, float width) => new()
        {
            Name = name,
            Kind = FieldKind.Button,
            Width = width,
            Text = () => label,
            Adjust = (_, _) => action(),
        };

        private static MenuField Enum<T>(string name, ConfigEntry<T> entry) where T : struct, Enum
        {
            T[] values = (T[])System.Enum.GetValues(typeof(T));

            return new MenuField
            {
                Name = name,
                Text = () => Synced.Value(entry).ToString(),
                Adjust = (direction, _) =>
                {
                    int index = Array.IndexOf(values, entry.Value) + direction;
                    entry.Value = values[(index % values.Length + values.Length) % values.Length];
                },
                Reset = () => entry.Value = values[0],
                LockedReason = HostLock(entry),
            };
        }

        private static MenuField KeyBind(string name, ConfigEntry<Key> entry, Key fallback) => new()
        {
            Name = name,
            Kind = FieldKind.Key,
            Text = () => entry.Value == Key.None ? "-" : entry.Value.ToString(),
            Bind = key => entry.Value = key,
            Adjust = (_, _) => { },
            Reset = () => entry.Value = fallback,
        };
    }
}
