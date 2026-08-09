using System;
using System.Collections.Generic;
using System.Reflection;
using EHS;
using UnityEngine;

namespace ChaosIsHard.Tuning
{
    /// <summary>
    /// Builds one tunable per float on each entry of PlayerSettingsSO.spinVelocityToTorqueDatas.
    ///
    /// The table maps how fast Flippy is already spinning to how much torque it gets, so it
    /// is the other half of the spin feel next to torqueStrength, but neither its length nor
    /// the names of its columns can be read from the interop signatures. They are discovered
    /// from a live asset instead.
    /// </summary>
    internal static class SpinTorqueRow
    {
        private const string BackingSuffix = "_k__BackingField";

        public static List<TuningDef> Build(PlayerSettingsSO settings)
        {
            var defs = new List<TuningDef>();

            object table = settings.spinVelocityToTorqueDatas;
            int length = Sequence.Length(table);

            if (length <= 0)
            {
                ChaosPlugin.Logger.LogInfo("Spin-to-torque table is empty or unreadable; skipping it.");
                return defs;
            }

            object first = Sequence.Element(table, 0);
            if (first == null)
            {
                return defs;
            }

            foreach (PropertyInfo property in Columns(first.GetType()))
            {
                for (int i = 0; i < length; i++)
                {
                    TuningDef def = Row(settings, property, i);
                    if (def != null)
                    {
                        defs.Add(def);
                    }
                }
            }

            ChaosPlugin.Logger.LogInfo(
                $"Spin-to-torque table: {length} entries, {defs.Count} tunable values.");

            return defs;
        }

        private static IEnumerable<PropertyInfo> Columns(Type elementType)
        {
            foreach (PropertyInfo property in elementType
                         .GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.PropertyType == typeof(float) &&
                    property.CanRead && property.CanWrite &&
                    property.GetIndexParameters().Length == 0)
                {
                    yield return property;
                }
            }
        }

        private static TuningDef Row(PlayerSettingsSO settings, PropertyInfo property, int index)
        {
            float current = ReadAt(settings, property, index);
            if (float.IsNaN(current))
            {
                return null;
            }

            // No sensible bounds exist for a column nobody has documented, so the current
            // value sets the scale: four times what the game ships with, floored so a
            // column that starts at 0 is still adjustable.
            float max = Mathf.Max(10f, Mathf.Abs(current) * 4f);

            var def = new TuningDef
            {
                Id = $"spin_torque_{index}_{Clean(property.Name).ToLowerInvariant()}",
                Display = $"[{index}] {Clean(property.Name)}",
                Section = TuningSection.Spin,
                Help = "Row of the game's spin speed to torque table.",
                Min = 0f,
                Max = max,
                Step = max / 100f,
                Read = s => ReadAt(s, property, index),
                Write = (s, v) => WriteAt(s, property, index, v),
            };

            def.Broken = !WriteSticks(settings, def, current);
            if (def.Broken)
            {
                ChaosPlugin.Logger.LogWarning(
                    $"{def.Id} does not keep what is written to it (the table hands out copies), " +
                    "so it is shown but not editable.");
            }

            return def;
        }

        /// <summary>
        /// Writes a different value, reads it back and puts the original one back.
        ///
        /// If the table entries are value types the indexer returns a copy, the write lands
        /// on that copy and the asset never changes. There is no way to tell from the type
        /// alone under this interop, so the only honest test is to try it once, at startup,
        /// while nothing is relying on the value yet.
        /// </summary>
        private static bool WriteSticks(PlayerSettingsSO settings, TuningDef def, float original)
        {
            float probe = original + 1f;

            def.Write(settings, probe);
            bool stuck = Mathf.Approximately(def.Read(settings), probe);
            def.Write(settings, original);

            return stuck;
        }

        private static float ReadAt(PlayerSettingsSO settings, PropertyInfo property, int index)
        {
            // The element is re-fetched every time on purpose: an IL2CPP wrapper held across
            // frames can end up pointing at freed memory, the same rule PlayerRef follows.
            object element = Sequence.Element(settings.spinVelocityToTorqueDatas, index);
            if (element == null)
            {
                return float.NaN;
            }

            try
            {
                return (float)property.GetValue(element);
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogWarning($"Could not read {property.Name}[{index}]: {ex.Message}");
                return float.NaN;
            }
        }

        private static void WriteAt(PlayerSettingsSO settings, PropertyInfo property, int index, float value)
        {
            object element = Sequence.Element(settings.spinVelocityToTorqueDatas, index);
            if (element == null)
            {
                return;
            }

            try
            {
                property.SetValue(element, value);
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogWarning($"Could not write {property.Name}[{index}]: {ex.Message}");
            }
        }

        private static string Clean(string name)
        {
            string trimmed = name.EndsWith(BackingSuffix, StringComparison.Ordinal)
                ? name.Substring(0, name.Length - BackingSuffix.Length)
                : name;

            return trimmed.TrimStart('_');
        }
    }
}
