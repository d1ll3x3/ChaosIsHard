using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ChaosIsHard.Menu
{
    /// <summary>One editable value on a row.</summary>
    internal sealed class MenuField
    {
        public string Name;
        public Func<string> Text;

        /// <summary>direction is -1 or +1; fast is the shift modifier.</summary>
        public Action<int, bool> Adjust;

        public Action Reset;

        /// <summary>Key fields are rebound by capture instead of adjusted.</summary>
        public bool IsKey;

        public Action<Key> Bind;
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

    /// <summary>
    /// Builds the menu rows from the effect catalog and the config entries.
    ///
    /// Every field is a small adapter over a ConfigEntry, so editing in the menu and
    /// editing the .cfg by hand are the same thing, and the value ranges come from the
    /// config descriptions rather than being repeated here.
    /// </summary>
    internal static class MenuModel
    {
        public static List<MenuRow> Build(ChaosSettings settings)
        {
            var rows = new List<MenuRow>
            {
                new() { Label = "EFFECTS", IsHeader = true },
            };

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
                rows.Add(new MenuRow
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

            rows.Add(new MenuRow { Label = "GLOBAL", IsHeader = true });

            rows.Add(Row("Challenge mode", Toggle("on", settings.ChallengeMode, false)));
            rows.Add(Row("Retrigger", Enum("mode", settings.Retrigger)));
            rows.Add(Row("Cooldown", Number("secs", settings.GlobalCooldown, 0.25f, 0.05f, "0.00", "s")));
            rows.Add(Row("Host sync", Enum("mode", settings.HostSync)));
            rows.Add(Row("Shared tuning", Toggle("on", settings.AllowSharedAssetEffects, false)));
            rows.Add(Row("Log key presses", Toggle("on", settings.LogAllKeyPresses, false)));

            rows.Add(new MenuRow { Label = "SIZE SIDE EFFECTS", IsHeader = true });

            // Named "spin fix" rather than "influence" because it compensates the coupling
            // the game already has, it does not add one.
            rows.Add(Row("Spin fix (0=raw 1=even)", Number("amount", settings.SizeSpinInfluence, 0.8f, 0.05f, "0.00", "")));
            rows.Add(Row("Weight influence", Number("amount", settings.SizeWeightInfluence, 1f, 0.05f, "0.00", "")));

            rows.Add(new MenuRow { Label = "INTERFACE", IsHeader = true });

            rows.Add(Row("Overlay size", Number("scale", settings.OverlayScale, 1f, 0.05f, "0.00", "x")));
            rows.Add(Row("Menu key", KeyBind("key", settings.MenuKey, Key.Insert)));
            rows.Add(Row("Panic key", KeyBind("key", settings.PanicKey, Key.Numpad0)));
            rows.Add(Row("Diagnostics key", KeyBind("key", settings.DiagnosticsKey, Key.NumpadPeriod)));

            return rows;
        }

        private static MenuRow Row(string label, params MenuField[] fields) =>
            new() { Label = label, Fields = fields };

        private static MenuField Toggle(string name, ConfigEntry<bool> entry, bool fallback) => new()
        {
            Name = name,
            Text = () => entry.Value ? "ON" : "off",
            Adjust = (_, _) => entry.Value = !entry.Value,
            Reset = () => entry.Value = fallback,
        };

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
                Text = () => entry.Value.ToString(format) + suffix,
                Adjust = (direction, fast) =>
                {
                    float delta = step * direction * (fast ? 10f : 1f);
                    entry.Value = Mathf.Clamp((float)Math.Round(entry.Value + delta, 3), min, max);
                },
                Reset = () => entry.Value = fallback,
            };
        }

        private static MenuField Enum<T>(string name, ConfigEntry<T> entry) where T : struct, Enum
        {
            T[] values = (T[])System.Enum.GetValues(typeof(T));

            return new MenuField
            {
                Name = name,
                Text = () => entry.Value.ToString(),
                Adjust = (direction, _) =>
                {
                    int index = Array.IndexOf(values, entry.Value) + direction;
                    entry.Value = values[(index % values.Length + values.Length) % values.Length];
                },
                Reset = () => entry.Value = values[0],
            };
        }

        private static MenuField KeyBind(string name, ConfigEntry<Key> entry, Key fallback) => new()
        {
            Name = name,
            Text = () => entry.Value == Key.None ? "-" : entry.Value.ToString(),
            IsKey = true,
            Bind = key => entry.Value = key,
            Adjust = (_, _) => { },
            Reset = () => entry.Value = fallback,
        };
    }
}
