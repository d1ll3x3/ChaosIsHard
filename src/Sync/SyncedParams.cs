using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace ChaosIsHard.Sync
{
    /// <summary>
    /// The settings the host decides for the whole lobby, and how they are addressed on the
    /// wire.
    ///
    /// Everything that changes how the game plays is in here: the player tunables, every
    /// effect's on/off, duration and strength, the cooldown, the retrigger rule, challenge
    /// mode and the size side effects. Left out are the things that are nobody else's
    /// business - the key binds, the overlay size and the key logging - because they say
    /// nothing about how the game behaves and a client's own choices there should survive
    /// joining someone's lobby.
    ///
    /// A parameter is addressed by a 20-bit hash of its config key rather than by its
    /// position in this list. Position would be fragile: the spin-to-torque rows are
    /// discovered at runtime and a host and a client that disagreed on how many there were
    /// would silently write each other's values into the wrong fields. A hash of the key
    /// means the same thing on both machines or means nothing at all.
    /// </summary>
    internal static class SyncedParams
    {
        /// <summary>Address space of the hash. Has to stay inside a float32's exact integer range.</summary>
        public const int HashBits = 20;
        public const int HashMask = (1 << HashBits) - 1;

        private static readonly List<ConfigEntryBase> Entries = new();
        private static readonly Dictionary<int, ConfigEntryBase> ByHash = new();

        private static ChaosSettings owner;
        private static int catalogVersion = -1;

        /// <summary>Bumped whenever the list is rebuilt, so callers can notice it grew.</summary>
        public static int Version { get; private set; }

        public static int Count => Entries.Count;

        public static ConfigEntryBase At(int index) => Entries[index];

        public static ConfigEntryBase Find(int hash) =>
            ByHash.TryGetValue(hash, out ConfigEntryBase entry) ? entry : null;

        public static string KeyOf(ConfigEntryBase entry) =>
            $"{entry.Definition.Section}/{entry.Definition.Key}";

        /// <summary>
        /// FNV-1a, folded down to the address space. Chosen because it has to produce the
        /// same number on every machine and every framework version, which a string's own
        /// GetHashCode does not promise.
        /// </summary>
        public static int HashOf(string key)
        {
            unchecked
            {
                uint hash = 2166136261;

                foreach (char c in key)
                {
                    hash = (hash ^ c) * 16777619;
                }

                // Folded rather than truncated, so the bits that do not fit still matter.
                return (int)((hash ^ (hash >> HashBits)) & HashMask);
            }
        }

        /// <summary>
        /// Rebuilds the list. Cheap and idempotent when nothing has changed, which is what
        /// lets it be called as the tuning catalog grows.
        /// </summary>
        public static void Rebuild(ChaosSettings settings)
        {
            owner = settings;

            // The only thing that can grow this list is the tuning catalog discovering the
            // spin-to-torque rows, and this runs several times a second, so that is the one
            // question worth asking.
            if (Entries.Count > 0 && catalogVersion == Tuning.TuningCatalog.Version)
            {
                return;
            }

            catalogVersion = Tuning.TuningCatalog.Version;

            Entries.Clear();

            foreach (ConfigEntryBase entry in settings.ParamEntries())
            {
                if (!IsLocalOnly(entry))
                {
                    Entries.Add(entry);
                }
            }

            Index();
            Version++;
        }

        /// <summary>The float that goes on the wire for this entry, and whether it is unset.</summary>
        public static float Encode(ConfigEntryBase entry, out bool unset)
        {
            unset = false;
            object value = entry.BoxedValue;

            switch (value)
            {
                case float number:
                    // Only the player tunables are ever NaN, and that means "leave the game's
                    // own value alone", which is a state and not a number.
                    unset = float.IsNaN(number);
                    return unset ? 0f : number;

                case bool flag:
                    return flag ? 1f : 0f;

                case Enum choice:
                    return Convert.ToInt32(choice);

                case int number:
                    return number;

                default:
                    ChaosPlugin.Logger.LogWarning(
                        $"{KeyOf(entry)} is a {value?.GetType().Name ?? "null"}, which cannot be synced.");
                    unset = true;
                    return 0f;
            }
        }

        /// <summary>Turns a wire value back into something the entry's type can hold.</summary>
        public static object Decode(ConfigEntryBase entry, float value, bool unset)
        {
            Type type = entry.SettingType;

            if (type == typeof(float))
            {
                return unset ? float.NaN : value;
            }

            if (type == typeof(bool))
            {
                return value >= 0.5f;
            }

            if (type.IsEnum)
            {
                Array values = Enum.GetValues(type);
                int index = Mathf.RoundToInt(value);

                return index >= 0 && index < values.Length ? values.GetValue(index) : entry.BoxedValue;
            }

            if (type == typeof(int))
            {
                return Mathf.RoundToInt(value);
            }

            return entry.BoxedValue;
        }

        /// <summary>Local to whoever set it: never sent, never overridden.</summary>
        private static bool IsLocalOnly(ConfigEntryBase entry)
        {
            if (owner == null)
            {
                return false;
            }

            // LobbyMode is not in here because it travels on the tag of the state message
            // instead: see Lobby. It is in ParamEntries all the same, so it still goes into
            // a preset.
            return ReferenceEquals(entry, owner.OverlayScale) ||
                   ReferenceEquals(entry, owner.LogAllKeyPresses) ||
                   ReferenceEquals(entry, owner.LobbyMode);
        }

        private static void Index()
        {
            ByHash.Clear();

            foreach (ConfigEntryBase entry in Entries)
            {
                string key = KeyOf(entry);
                int hash = HashOf(key);

                // 20 bits over a few dozen keys makes this all but impossible, but a silent
                // collision would write one setting's value into another, so it is checked
                // once at startup rather than trusted.
                if (ByHash.TryGetValue(hash, out ConfigEntryBase clash))
                {
                    ChaosPlugin.Logger.LogError(
                        $"'{key}' and '{KeyOf(clash)}' hash to the same address. " +
                        $"'{key}' will not be synced. Rename it to fix this.");
                    continue;
                }

                ByHash[hash] = entry;
            }
        }
    }
}
