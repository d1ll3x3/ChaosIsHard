using System;
using System.Reflection;

namespace ChaosIsHard.Tuning
{
    /// <summary>
    /// Reads a nested IL2CPP collection through Length/Count and its indexer.
    ///
    /// Written this way rather than over IEnumerable because iterating an
    /// Il2CppReferenceArray through the managed enumerator is not something this interop
    /// supports reliably, and because the element type is not known at compile time.
    /// </summary>
    internal static class Sequence
    {
        /// <summary>Number of elements, or -1 when the object is not an indexable sequence.</summary>
        public static int Length(object sequence)
        {
            if (sequence == null)
            {
                return -1;
            }

            Type type = sequence.GetType();
            PropertyInfo count = type.GetProperty("Length") ?? type.GetProperty("Count");

            if (count == null || Indexer(type) == null)
            {
                return -1;
            }

            try
            {
                return Convert.ToInt32(count.GetValue(sequence));
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogWarning($"Could not read the length of {type.Name}: {ex.Message}");
                return -1;
            }
        }

        /// <summary>The element at index, or null when it cannot be read.</summary>
        public static object Element(object sequence, int index)
        {
            PropertyInfo indexer = sequence == null ? null : Indexer(sequence.GetType());
            if (indexer == null)
            {
                return null;
            }

            try
            {
                return indexer.GetValue(sequence, new object[] { index });
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogWarning($"Could not read element {index}: {ex.Message}");
                return null;
            }
        }

        private static PropertyInfo Indexer(Type type)
        {
            PropertyInfo item = type.GetProperty("Item");
            return item != null && item.GetIndexParameters().Length == 1 ? item : null;
        }
    }
}
