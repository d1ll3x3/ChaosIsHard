using System;
using System.Collections.Generic;
using EHS;
using UnityEngine;

namespace ChaosIsHard.Tuning
{
    internal enum TuningSection
    {
        Spin,
        Jump,
        Air,
    }

    /// <summary>
    /// One tunable on PlayerSettingsSO. Config binds, the menu rows and the preset files are
    /// all generated from these, so adding a tunable is one row here and nothing else.
    /// </summary>
    internal sealed class TuningDef
    {
        public string Id;
        public string Display;
        public TuningSection Section;
        public string Help;

        /// <summary>Menu bounds. Not a ConfigDescription range: see ChaosSettings.Tuning.</summary>
        public float Min;
        public float Max;
        public float Step;

        public Func<PlayerSettingsSO, float> Read;
        public Action<PlayerSettingsSO, float> Write;

        /// <summary>
        /// Set when a write turned out not to stick, which is how a value-type row in a
        /// nested table gives itself away. Such a row is shown greyed out instead of lying
        /// about being editable.
        /// </summary>
        public bool Broken;
    }

    /// <summary>
    /// The tunables the mod is allowed to write.
    ///
    /// Deliberately an explicit list and not reflection over every property: this is a
    /// ScriptableObject shared by the whole session, several of these fields have real
    /// setters that do more than assign, and the two AnimationCurve fields next to them
    /// (jumpHorizontalDemultiplierByVerticality, AirControlStrengthByVelocity) cannot be
    /// driven from a numeric row at all - and neither can AirControlInitialEaseIn, which
    /// turns out to be a curve too.
    ///
    /// The one exception is the spin-to-torque table, whose shape is only known once a live
    /// asset is in hand. See Discover.
    /// </summary>
    internal static class TuningCatalog
    {
        private static readonly List<TuningDef> Defs = new()
        {
            // --- Spin -------------------------------------------------------------------
            new()
            {
                Id = "torque_strength",
                Display = "Torque strength",
                Section = TuningSection.Spin,
                Help = "How hard Flippy is turned. The main spin speed dial.",
                Min = 0f, Max = 300f, Step = 1f,
                Read = s => s.torqueStrength,
                Write = (s, v) => s.SetTorqueStrength(v),
            },
            new()
            {
                Id = "max_angular_velocity",
                Display = "Max angular velocity",
                Section = TuningSection.Spin,
                Help = "Top spin speed. Raising the torque past this does nothing.",
                Min = 0f, Max = 100f, Step = 0.5f,
                Read = s => s.maxAngularVelocity,
                Write = (s, v) => s.SetMaxAngularVelocity(v),
            },
            new()
            {
                Id = "angular_velocity_demultiplier",
                Display = "Angular damping",
                Section = TuningSection.Spin,
                Help = "How fast the spin bleeds off. Lower is slipperier.",
                Min = 0f, Max = 5f, Step = 0.05f,
                Read = s => s.angularVelocityDemultiplier,
                Write = (s, v) => s.SetAngularVelocityDemultiplier(v),
            },
            new()
            {
                Id = "phone_torque_x",
                Display = "Phone torque X",
                Section = TuningSection.Spin,
                Help = "Per-axis torque multiplier.",
                Min = 0f, Max = 10f, Step = 0.05f,
                Read = s => s.phoneTorqueMultiplier.x,
                Write = (s, v) => WritePhoneTorque(s, 0, v),
            },
            new()
            {
                Id = "phone_torque_y",
                Display = "Phone torque Y",
                Section = TuningSection.Spin,
                Help = "Per-axis torque multiplier.",
                Min = 0f, Max = 10f, Step = 0.05f,
                Read = s => s.phoneTorqueMultiplier.y,
                Write = (s, v) => WritePhoneTorque(s, 1, v),
            },
            new()
            {
                Id = "phone_torque_z",
                Display = "Phone torque Z",
                Section = TuningSection.Spin,
                Help = "Per-axis torque multiplier.",
                Min = 0f, Max = 10f, Step = 0.05f,
                Read = s => s.phoneTorqueMultiplier.z,
                Write = (s, v) => WritePhoneTorque(s, 2, v),
            },
            new()
            {
                Id = "error_margin",
                Display = "Error margin",
                Section = TuningSection.Spin,
                Help = "The game's tolerance when it decides a rotation has landed.",
                Min = 0f, Max = 5f, Step = 0.05f,
                Read = s => s.errorMargin,
                Write = (s, v) => s.errorMargin = v,
            },

            // --- Jump -------------------------------------------------------------------
            new()
            {
                Id = "jump_vertical_force",
                Display = "Jump vertical force",
                Section = TuningSection.Jump,
                Help = "How high a jump goes.",
                Min = 0f, Max = 30f, Step = 0.1f,
                Read = s => s.jumpVerticalForce,
                Write = (s, v) => s.jumpVerticalForce = v,
            },
            new()
            {
                Id = "jump_horizontal_force",
                Display = "Jump horizontal force",
                Section = TuningSection.Jump,
                Help = "How far a jump carries.",
                Min = 0f, Max = 30f, Step = 0.1f,
                Read = s => s.jumpHorizontalForce,
                Write = (s, v) => s.jumpHorizontalForce = v,
            },
            new()
            {
                Id = "jump_no_input_vertical_force",
                Display = "Jump force, no input",
                Section = TuningSection.Jump,
                Help = "Vertical force for a jump with no direction held.",
                Min = 0f, Max = 30f, Step = 0.1f,
                Read = s => s.jumpNoInputVerticalForce,
                Write = (s, v) => s.jumpNoInputVerticalForce = v,
            },
            new()
            {
                Id = "jump_cooldown",
                Display = "Jump cooldown",
                Section = TuningSection.Jump,
                Help = "Seconds before you can jump again.",
                Min = 0f, Max = 5f, Step = 0.05f,
                Read = s => s.jumpCooldown,
                Write = (s, v) => s.jumpCooldown = v,
            },
            new()
            {
                Id = "jump_buffer_time",
                Display = "Jump buffer",
                Section = TuningSection.Jump,
                Help = "How early a jump press is still remembered when you land.",
                Min = 0f, Max = 2f, Step = 0.05f,
                Read = s => s.jumpBufferTime,
                Write = (s, v) => s.jumpBufferTime = v,
            },
            new()
            {
                Id = "anti_wall_jump_wall_duration",
                Display = "Anti wall jump (wall)",
                Section = TuningSection.Jump,
                Help = "Window the game uses to refuse a jump off a wall.",
                Min = 0f, Max = 2f, Step = 0.01f,
                Read = s => s.antiWallJumpWallDuration,
                Write = (s, v) => s.antiWallJumpWallDuration = v,
            },
            new()
            {
                Id = "anti_wall_jump_ground_duration",
                Display = "Anti wall jump (ground)",
                Section = TuningSection.Jump,
                Help = "Same window, measured from leaving the ground.",
                Min = 0f, Max = 2f, Step = 0.01f,
                Read = s => s.antiWallJumpGroundDuration,
                Write = (s, v) => s.antiWallJumpGroundDuration = v,
            },

            // --- Fall and air control ---------------------------------------------------
            // These are get-only properties in the game, so the compiler-generated backing
            // field is the only way in. The interop exposes it as a writable property.
            new()
            {
                Id = "max_fall_speed",
                Display = "Max fall speed",
                Section = TuningSection.Air,
                Help = "Terminal velocity.",
                Min = 0f, Max = 300f, Step = 1f,
                Read = s => s._MaxFallSpeed_k__BackingField,
                Write = (s, v) => s._MaxFallSpeed_k__BackingField = v,
            },
            new()
            {
                Id = "air_control_delay",
                Display = "Air control delay",
                Section = TuningSection.Air,
                Help = "Seconds in the air before air control kicks in.",
                Min = 0f, Max = 10f, Step = 0.05f,
                Read = s => s._AirControlDelay_k__BackingField,
                Write = (s, v) => s._AirControlDelay_k__BackingField = v,
            },
            new()
            {
                Id = "air_control_fall_dist_threshold",
                Display = "Air control fall distance",
                Section = TuningSection.Air,
                Help = "Distance fallen before air control kicks in. Either condition is enough.",
                Min = 0f, Max = 50f, Step = 0.5f,
                Read = s => s._AirControlFallDistThreshold_k__BackingField,
                Write = (s, v) => s._AirControlFallDistThreshold_k__BackingField = v,
            },
            new()
            {
                Id = "air_control_base_strength",
                Display = "Air control strength",
                Section = TuningSection.Air,
                Help = "How much steering you get in the air.",
                Min = 0f, Max = 50f, Step = 0.25f,
                Read = s => s._AirControlBaseStrength_k__BackingField,
                Write = (s, v) => s._AirControlBaseStrength_k__BackingField = v,
            },
            new()
            {
                Id = "air_control_max_speed_base",
                Display = "Air control max speed",
                Section = TuningSection.Air,
                Help = "Cap on the speed air control can push you to.",
                Min = 0f, Max = 100f, Step = 0.5f,
                Read = s => s._AirControlMaxSpeedBase_k__BackingField,
                Write = (s, v) => s._AirControlMaxSpeedBase_k__BackingField = v,
            },
        };

        private static bool discovered;

        public static IReadOnlyList<TuningDef> All => Defs;

        /// <summary>
        /// Bumped whenever the list grows, so the menu knows to rebuild its rows. Discovery
        /// only happens once, but it happens after the menu has already been built.
        /// </summary>
        public static int Version { get; private set; }

        public static TuningDef Find(string id)
        {
            foreach (TuningDef def in Defs)
            {
                if (string.Equals(def.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return def;
                }
            }

            return null;
        }

        /// <summary>
        /// Adds one row per entry of the spin-to-torque table.
        ///
        /// Its length and the fields of an entry are not knowable from the interop
        /// signatures, so they are read off the live asset the first time one is available.
        /// SpinTorqueRow checks that a write actually sticks, which is what tells a
        /// reference-type entry apart from a value-type one the indexer only ever copies.
        /// </summary>
        public static void Discover(PlayerSettingsSO settings)
        {
            if (discovered || settings == null)
            {
                return;
            }

            discovered = true;

            try
            {
                foreach (TuningDef def in SpinTorqueRow.Build(settings))
                {
                    Defs.Add(def);
                }

                Version++;
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not read the spin-to-torque table: {ex}");
            }
        }

        // The Vector3 has a real setter, so a component is changed by rewriting the whole
        // vector through it rather than by assigning into the struct, which would be writing
        // to a copy.
        private static void WritePhoneTorque(PlayerSettingsSO settings, int axis, float value)
        {
            Vector3 current = settings.phoneTorqueMultiplier;
            current[axis] = value;
            settings.SetPhoneTorqueMultiplier(current);
        }
    }
}
