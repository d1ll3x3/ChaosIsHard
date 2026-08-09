using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using BepInEx.Configuration;

namespace ChaosIsHard.Presets
{
    /// <summary>Which half of the settings a preset file carries.</summary>
    internal enum PresetKind
    {
        Params,
        Binds,
    }

    /// <summary>What a preset file contains. Values are keyed "Section/Key", as in the .cfg.</summary>
    internal sealed class PresetFile
    {
        public const int CurrentFormatVersion = 1;

        public int FormatVersion { get; set; } = CurrentFormatVersion;
        public string Name { get; set; }
        public Dictionary<string, string> Values { get; set; } = new();
    }

    /// <summary>One row of the preset browser. ValueCount is -1 when the file is unreadable.</summary>
    internal sealed class PresetInfo
    {
        public string FileName;
        public string Name;
        public int ValueCount;
        public DateTime LastWrite;

        public bool Readable => ValueCount >= 0;
    }

    /// <summary>
    /// Named settings saved next to the mod, as JSON.
    ///
    /// Values are stored exactly as the .cfg stores them, through the same
    /// GetSerializedValue/SetSerializedValue that BepInEx uses when it writes the file. That
    /// keeps floats, enums and key names in one format and means a preset never needs its
    /// own converters.
    ///
    /// Unknown keys are skipped and missing ones are left alone, so a preset saved by an
    /// older version still loads and only sets what it knows about.
    /// </summary>
    internal static class PresetStore
    {
        public const string ParamsExtension = ".params.json";
        public const string BindsExtension = ".binds.json";

        // One instance: System.Text.Json caches its reflection metadata per options object,
        // so a fresh one per call would rebuild it every time.
        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

        public static string Directory =>
            Path.Combine(ChaosPlugin.DataFolder, "Presets");

        public static string Extension(PresetKind kind) =>
            kind == PresetKind.Binds ? BindsExtension : ParamsExtension;

        public static string PathFor(PresetKind kind, string fileName) =>
            Path.Combine(Directory, fileName + Extension(kind));

        public static bool Exists(PresetKind kind, string fileName) =>
            File.Exists(PathFor(kind, fileName));

        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "unnamed";
            }

            foreach (char invalid in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(invalid, '_');
            }

            // Dots would be eaten by the two-part extension when the name is read back.
            name = name.Replace('.', '_').Trim();

            return name.Length == 0 ? "unnamed" : name;
        }

        /// <summary>The given name, or the first free "name_2", "name_3"... after it.</summary>
        public static string AvailableName(PresetKind kind, string name)
        {
            string fileName = SanitizeFileName(name);

            if (!Exists(kind, fileName))
            {
                return fileName;
            }

            int suffix = 2;
            while (Exists(kind, $"{fileName}_{suffix}"))
            {
                suffix++;
            }

            return $"{fileName}_{suffix}";
        }

        /// <summary>
        /// Writes the given entries out under a free file name derived from the one asked
        /// for. Returns the file name used, or null on failure.
        /// </summary>
        public static string Save(PresetKind kind, string name, IEnumerable<ConfigEntryBase> entries)
        {
            string fileName = AvailableName(kind, name);

            // The typed name is kept as-is for display, so "my run 2" stays readable even
            // when the file underneath had to become my_run_2_3.
            var preset = new PresetFile { Name = name.Trim() };

            foreach (ConfigEntryBase entry in entries)
            {
                try
                {
                    preset.Values[Key(entry)] = entry.GetSerializedValue();
                }
                catch (Exception ex)
                {
                    ChaosPlugin.Logger.LogWarning($"Skipping {Key(entry)} while saving: {ex.Message}");
                }
            }

            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                File.WriteAllText(PathFor(kind, fileName), JsonSerializer.Serialize(preset, Options));

                ChaosPlugin.Logger.LogInfo(
                    $"Saved preset '{fileName}' ({kind}, {preset.Values.Count} values).");

                return fileName;
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not save preset '{fileName}': {ex}");
                return null;
            }
        }

        /// <summary>Applies a preset onto the given entries. Returns how many were set, or -1 on failure.</summary>
        public static int Load(PresetKind kind, string fileName, IEnumerable<ConfigEntryBase> entries)
        {
            PresetFile preset = Read(kind, fileName);
            if (preset == null)
            {
                return -1;
            }

            var byKey = new Dictionary<string, ConfigEntryBase>(StringComparer.OrdinalIgnoreCase);
            foreach (ConfigEntryBase entry in entries)
            {
                byKey[Key(entry)] = entry;
            }

            int applied = 0;
            int unknown = 0;

            foreach (KeyValuePair<string, string> value in preset.Values)
            {
                if (!byKey.TryGetValue(value.Key, out ConfigEntryBase entry))
                {
                    unknown++;
                    continue;
                }

                try
                {
                    entry.SetSerializedValue(value.Value);
                    applied++;
                }
                catch (Exception ex)
                {
                    ChaosPlugin.Logger.LogWarning(
                        $"Preset '{fileName}' has a value {Key(entry)} cannot take: {ex.Message}");
                }
            }

            if (unknown > 0)
            {
                // Not an error: a preset from another version simply knows about settings
                // this build does not have.
                ChaosPlugin.Logger.LogInfo($"Preset '{fileName}': ignored {unknown} unknown keys.");
            }

            ChaosPlugin.Logger.LogInfo($"Loaded preset '{fileName}' ({kind}, {applied} values).");
            return applied;
        }

        public static bool Delete(PresetKind kind, string fileName)
        {
            try
            {
                File.Delete(PathFor(kind, fileName));
                return true;
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not delete preset '{fileName}': {ex}");
                return false;
            }
        }

        /// <summary>
        /// Metadata for every preset of this kind, newest first.
        ///
        /// A file that will not parse is still listed, with ValueCount at -1, so it can be
        /// deleted from the browser instead of leaving the list broken with no way out.
        /// </summary>
        public static List<PresetInfo> List(PresetKind kind)
        {
            var result = new List<PresetInfo>();
            string extension = Extension(kind);

            if (!System.IO.Directory.Exists(Directory))
            {
                return result;
            }

            string[] files;
            try
            {
                files = System.IO.Directory.GetFiles(Directory, "*" + extension);
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not list presets: {ex}");
                return result;
            }

            foreach (string path in files)
            {
                string fileName = Path.GetFileName(path);
                fileName = fileName.Substring(0, fileName.Length - extension.Length);

                var info = new PresetInfo
                {
                    FileName = fileName,
                    Name = fileName,
                    LastWrite = File.GetLastWriteTime(path),
                };

                PresetFile preset = Read(kind, fileName);

                if (preset == null)
                {
                    info.Name = fileName + " (unreadable)";
                    info.ValueCount = -1;
                }
                else
                {
                    info.Name = string.IsNullOrWhiteSpace(preset.Name) ? fileName : preset.Name;
                    info.ValueCount = preset.Values?.Count ?? 0;
                }

                result.Add(info);
            }

            result.Sort((a, b) => b.LastWrite.CompareTo(a.LastWrite));
            return result;
        }

        private static PresetFile Read(PresetKind kind, string fileName)
        {
            try
            {
                var preset = JsonSerializer.Deserialize<PresetFile>(
                    File.ReadAllText(PathFor(kind, fileName)), Options);

                if (preset?.Values == null)
                {
                    return null;
                }

                if (preset.FormatVersion > PresetFile.CurrentFormatVersion)
                {
                    ChaosPlugin.Logger.LogWarning(
                        $"Preset '{fileName}' is format v{preset.FormatVersion}, newer than " +
                        $"v{PresetFile.CurrentFormatVersion}. Loading it anyway.");
                }

                return preset;
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogWarning($"Could not read preset '{fileName}': {ex.Message}");
                return null;
            }
        }

        private static string Key(ConfigEntryBase entry) =>
            $"{entry.Definition.Section}/{entry.Definition.Key}";
    }
}
