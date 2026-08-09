using System;
using System.Reflection;
using System.Text;
using EHS;
using UnityEngine;

namespace ChaosIsHard.Tuning
{
    /// <summary>
    /// Logs every scalar on a live PlayerSettingsSO, plus the nested spin-to-torque table.
    ///
    /// The interop carries signatures and not values, so what a field is actually set to in a
    /// given build can only be read off a running game. TuningCatalog is written from this
    /// output rather than from the inspector, which crops long names and hides the nested
    /// rows behind a fold.
    /// </summary>
    internal static class SettingsDump
    {
        public static void Log(PlayerSettingsSO settings)
        {
            if (settings == null)
            {
                ChaosPlugin.Logger.LogWarning("No PlayerSettingsSO to dump: get in-game first.");
                return;
            }

            ChaosPlugin.Logger.LogInfo("===== PlayerSettingsSO =====");

            PropertyInfo[] properties = settings.GetType()
                .GetProperties(BindingFlags.Public | BindingFlags.Instance);

            Array.Sort(properties, (a, b) => string.CompareOrdinal(a.Name, b.Name));

            foreach (PropertyInfo property in properties)
            {
                // Indexers cannot be read without an argument, and the interop adds a few.
                if (property.GetIndexParameters().Length > 0 || !property.CanRead)
                {
                    continue;
                }

                object value = Read(property, settings);
                if (value == null)
                {
                    continue;
                }

                if (IsScalar(value))
                {
                    ChaosPlugin.Logger.LogInfo(
                        $"  {property.Name} : {property.PropertyType.Name} = {value}");
                }
                else
                {
                    DumpSequence(property.Name, value);
                }
            }

            ChaosPlugin.Logger.LogInfo("===== end PlayerSettingsSO =====");
        }

        /// <summary>Prints a nested collection one element per line.</summary>
        private static void DumpSequence(string name, object sequence)
        {
            string typeName = sequence.GetType().Name;
            int length = Sequence.Length(sequence);

            if (length < 0)
            {
                ChaosPlugin.Logger.LogInfo($"  {name} : {typeName} (not a readable sequence)");
                return;
            }

            ChaosPlugin.Logger.LogInfo($"  {name} : {typeName}[{length}]");

            for (int i = 0; i < length; i++)
            {
                ChaosPlugin.Logger.LogInfo($"    [{i}] {Describe(Sequence.Element(sequence, i))}");
            }
        }

        /// <summary>One line with every scalar the element carries.</summary>
        private static string Describe(object element)
        {
            if (element == null)
            {
                return "null";
            }

            var line = new StringBuilder(element.GetType().Name).Append(": ");

            foreach (PropertyInfo property in element.GetType()
                         .GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length > 0 || !property.CanRead)
                {
                    continue;
                }

                object value = Read(property, element);
                if (value != null && IsScalar(value))
                {
                    line.Append(property.Name).Append('=').Append(value).Append(' ');
                }
            }

            return line.ToString();
        }

        private static object Read(PropertyInfo property, object target)
        {
            try
            {
                return property.GetValue(target);
            }
            catch (Exception ex)
            {
                // A property backed by a stripped native method throws rather than returning
                // anything, and there is no way to tell which ones from the signature alone.
                ChaosPlugin.Logger.LogInfo($"  {property.Name} : unreadable ({ex.Message})");
                return null;
            }
        }

        private static bool IsScalar(object value) =>
            value is float or int or bool or string or Vector2 or Vector3 || value.GetType().IsEnum;
    }
}
