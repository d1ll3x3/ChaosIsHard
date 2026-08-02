using System;
using System.Collections.Generic;
using EHS;

namespace ChaosIsHard.Effects
{
    /// <summary>Tunables on PlayerSettingsSO that effects are allowed to touch.</summary>
    internal enum SharedField
    {
        TorqueStrength,
        MaxAngularVelocity,
        AngularVelocityDemultiplier,
        JumpVerticalForce,
        JumpHorizontalForce,
        MaxFallSpeed,
    }

    /// <summary>
    /// Protects PlayerSettingsSO, which is a ScriptableObject shared by the whole session.
    /// Anything written to it stays written until something puts it back.
    ///
    /// There is one pristine snapshot for the whole mod, taken the first time any effect
    /// touches the asset, plus a reference count. A snapshot per effect would be wrong:
    /// if two effects write the same field, the second one would capture a value the first
    /// had already changed, and reverting would leave the contamination behind. With a
    /// single pristine copy the restore is correct whatever order effects come and go in.
    /// </summary>
    internal static class SharedAssetGuard
    {
        private static readonly SharedField[] AllFields =
            (SharedField[])Enum.GetValues(typeof(SharedField));

        private static readonly Dictionary<SharedField, float> Pristine = new();

        private static bool captured;
        private static int users;

        // Kept from the first capture so the asset can still be restored when the player is
        // gone, which is exactly when the restore matters most.
        private static PlayerSettingsSO asset;

        /// <summary>Takes the pristine snapshot if needed and adds one user.</summary>
        public static void Acquire(PlayerSettingsSO settings)
        {
            if (settings == null)
            {
                return;
            }

            Capture(settings);
            users++;
        }

        /// <summary>Drops one user and restores everything once the last one is gone.</summary>
        public static void Release(PlayerSettingsSO settings)
        {
            if (users > 0)
            {
                users--;
            }

            if (users == 0)
            {
                RestoreAll(settings);
            }
        }

        /// <summary>
        /// Writes every pristine value back regardless of the reference count. Used on
        /// panic, on unload and when leaving to the menu.
        /// </summary>
        public static void RestoreAll(PlayerSettingsSO settings)
        {
            users = 0;
            settings ??= asset;

            if (!captured || settings == null)
            {
                return;
            }

            foreach (SharedField field in AllFields)
            {
                try
                {
                    Write(settings, field, Pristine[field]);
                }
                catch (Exception ex)
                {
                    ChaosPlugin.Logger.LogError($"Could not restore {field}: {ex}");
                }
            }
        }

        /// <summary>The value the field had before the mod ever touched it.</summary>
        public static float PristineValue(SharedField field) =>
            Pristine.TryGetValue(field, out float value) ? value : 0f;

        public static float Read(PlayerSettingsSO settings, SharedField field)
        {
            return field switch
            {
                SharedField.TorqueStrength => settings.torqueStrength,
                SharedField.MaxAngularVelocity => settings.maxAngularVelocity,
                SharedField.AngularVelocityDemultiplier => settings.angularVelocityDemultiplier,
                SharedField.JumpVerticalForce => settings.jumpVerticalForce,
                SharedField.JumpHorizontalForce => settings.jumpHorizontalForce,
                SharedField.MaxFallSpeed => settings._MaxFallSpeed_k__BackingField,
                _ => 0f,
            };
        }

        public static void Write(PlayerSettingsSO settings, SharedField field, float value)
        {
            switch (field)
            {
                // These three have real setters, which may do more than assign.
                case SharedField.TorqueStrength:
                    settings.SetTorqueStrength(value);
                    break;

                case SharedField.MaxAngularVelocity:
                    settings.SetMaxAngularVelocity(value);
                    break;

                case SharedField.AngularVelocityDemultiplier:
                    settings.SetAngularVelocityDemultiplier(value);
                    break;

                case SharedField.JumpVerticalForce:
                    settings.jumpVerticalForce = value;
                    break;

                case SharedField.JumpHorizontalForce:
                    settings.jumpHorizontalForce = value;
                    break;

                // Get-only property in the game, so the compiler-generated backing field is
                // the only way in. Interop exposes it as a writable property.
                case SharedField.MaxFallSpeed:
                    settings._MaxFallSpeed_k__BackingField = value;
                    break;
            }
        }

        private static void Capture(PlayerSettingsSO settings)
        {
            if (captured)
            {
                return;
            }

            asset = settings;

            foreach (SharedField field in AllFields)
            {
                Pristine[field] = Read(settings, field);
            }

            captured = true;

            // Logged so the pristine values can be read back and restored by hand if the
            // process dies mid-effect. It is the only safety net possible in that case.
            ChaosPlugin.Logger.LogInfo($"[SNAPSHOT] {string.Join(" ", Describe())}");
        }

        private static IEnumerable<string> Describe()
        {
            foreach (SharedField field in AllFields)
            {
                yield return $"{field}={Pristine[field]}";
            }
        }
    }
}
