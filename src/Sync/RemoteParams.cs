using System.Collections.Generic;
using BepInEx.Configuration;

namespace ChaosIsHard.Sync
{
    /// <summary>
    /// The settings the host has decided, as seen by a client.
    ///
    /// These deliberately never touch the client's own config entries. Writing them there
    /// would look identical for as long as the session lasts and then quietly persist: the
    /// menu saves on close, and someone who joined one lobby would find their own settings
    /// replaced by a stranger's. So the host's values live here, on top, and are dropped the
    /// moment the client stops hearing from a host.
    ///
    /// Read them through Synced, which falls back to the local entry when there is nothing
    /// on top of it.
    /// </summary>
    internal static class RemoteParams
    {
        private readonly struct Override
        {
            public readonly float Value;
            public readonly bool Unset;

            public Override(float value, bool unset)
            {
                Value = value;
                Unset = unset;
            }

            public bool SameAs(float value, bool unset) =>
                Unset == unset && (unset || Value.Equals(value));
        }

        private static readonly Dictionary<string, Override> Values = new();

        /// <summary>Bumped on every real change, so PlayerTuning knows to write the asset again.</summary>
        public static int Version { get; private set; }

        public static bool Any => Values.Count > 0;

        /// <summary>Records the host's value. True when it was not already what we had.</summary>
        public static bool Set(string key, float value, bool unset)
        {
            if (Values.TryGetValue(key, out Override existing) && existing.SameAs(value, unset))
            {
                return false;
            }

            Values[key] = new Override(value, unset);
            Version++;
            return true;
        }

        public static bool TryGet(string key, out float value, out bool unset)
        {
            if (Values.TryGetValue(key, out Override entry))
            {
                value = entry.Value;
                unset = entry.Unset;
                return true;
            }

            value = 0f;
            unset = false;
            return false;
        }

        public static bool Has(ConfigEntryBase entry) =>
            Values.ContainsKey(SyncedParams.KeyOf(entry));

        /// <summary>Hands everything back to the local settings. Called when there is no host.</summary>
        public static void Clear()
        {
            if (Values.Count == 0)
            {
                return;
            }

            Values.Clear();
            Version++;

            ChaosPlugin.Logger.LogInfo("No host state any more: back to the local settings.");
        }
    }

    /// <summary>
    /// Reads a setting the way the game should see it: the host's value when there is one,
    /// the local one otherwise. Every gameplay-affecting read goes through here.
    ///
    /// In Personal mode there is no "one" - the whole point of that mode is that each player
    /// runs on their own numbers - so everything read here falls back to the local entry, and
    /// the menu stops greying anything out.
    /// </summary>
    internal static class Synced
    {
        /// <summary>Whether the host's values apply to us at all right now.</summary>
        public static bool HostDecides => !Lobby.IsPersonal;

        public static float Value(ConfigEntry<float> entry, float fallback = 0f)
        {
            if (entry == null)
            {
                return fallback;
            }

            return TryRemote(entry, out float value, out bool unset)
                ? unset ? float.NaN : value
                : entry.Value;
        }

        public static bool Value(ConfigEntry<bool> entry)
        {
            if (entry == null)
            {
                return false;
            }

            return TryRemote(entry, out float value, out _) ? value >= 0.5f : entry.Value;
        }

        public static T Value<T>(ConfigEntry<T> entry) where T : struct, System.Enum
        {
            if (entry == null)
            {
                return default;
            }

            if (!TryRemote(entry, out float value, out _))
            {
                return entry.Value;
            }

            var values = (T[])System.Enum.GetValues(typeof(T));
            int index = UnityEngine.Mathf.RoundToInt(value);

            return index >= 0 && index < values.Length ? values[index] : entry.Value;
        }

        /// <summary>True when this entry is currently being decided by the host.</summary>
        public static bool FromHost(ConfigEntryBase entry) =>
            HostDecides && RemoteParams.Has(entry);

        private static bool TryRemote(ConfigEntryBase entry, out float value, out bool unset)
        {
            if (!HostDecides)
            {
                value = 0f;
                unset = false;
                return false;
            }

            return RemoteParams.TryGet(SyncedParams.KeyOf(entry), out value, out unset);
        }
    }
}
