using System;
using System.Collections.Generic;
using ChaosIsHard.Effects;
using UnityEngine.InputSystem;

namespace ChaosIsHard
{
    /// <summary>
    /// One row per effect. Config binds, the runner's registry and the README table are all
    /// generated from here, so adding an effect is one row plus one class.
    /// </summary>
    internal sealed class EffectDef
    {
        public string Id;
        public string Display;
        public string Help;

        /// <summary>Null when the effect has no magnitude, which skips the config bind.</summary>
        public string MagnitudeHelp;

        public Key DefaultKey;
        public float DefaultDuration;
        public float DefaultMagnitude;
        public float MinMagnitude;
        public float MaxMagnitude;
        public bool DefaultEnabled = true;
        public bool Instant;

        public EffectGroup Group = EffectGroup.None;
        public EffectScope Scope = EffectScope.LocalInstance;

        public Func<IChaosEffect> Create;

        public bool HasMagnitude => MagnitudeHelp != null;
        public bool HasDuration => !Instant;

        /// <summary>
        /// True when the game already gets this effect to the other players by itself, which
        /// only the GameplayModifiersManager SyncVars really do. Those must not also go
        /// through the mod's state channel or they would be applied twice.
        ///
        /// The game's RPCs deliberately do not count. Break, freeze and vibrate have one
        /// each, but an RPC only carries the *visual*: the destruction state machine, for
        /// one, exists only on its owner's machine and logs "not initialized" if the host
        /// reaches for someone else's. The gameplay half has to be run by each client on its
        /// own player, so those go through the channel like everything else.
        /// </summary>
        public bool AlreadyNetworked => Scope == EffectScope.NetworkedManager;
    }

    internal static class EffectCatalog
    {
        // Defaults live on the numpad: it is layout-invariant (the Input System reads
        // physical key positions on a US layout) and it is what Tikfinity and StreamerBot
        // send as scancodes. F5-F12, T, B, R, comma and period are avoided on purpose,
        // they are taken by the TAS tool, the trainer and the map editor, and a streamer
        // may well have all of them loaded at once.
        public static readonly EffectDef[] All =
        {
            new()
            {
                Id = "tiny",
                Display = "TINY",
                Help = "Shrinks Flippy.",
                MagnitudeHelp = "Size multiplier while active. Below 1 is smaller.",
                DefaultKey = Key.Numpad1,
                DefaultDuration = 10f,
                DefaultMagnitude = 0.35f,
                MinMagnitude = 0.1f,
                MaxMagnitude = 5f,
                Group = EffectGroup.Size,
                Scope = EffectScope.NetworkedManager,
                Create = () => new SizeEffect(),
            },
            new()
            {
                Id = "huge",
                Display = "HUGE",
                Help = "Makes Flippy enormous.",
                MagnitudeHelp = "Size multiplier while active. Above 1 is bigger.",
                DefaultKey = Key.Numpad2,
                DefaultDuration = 10f,
                DefaultMagnitude = 2.5f,
                MinMagnitude = 0.1f,
                MaxMagnitude = 5f,
                Group = EffectGroup.Size,
                Scope = EffectScope.NetworkedManager,
                Create = () => new SizeEffect(),
            },
            new()
            {
                Id = "break",
                Display = "BREAK",
                Help = "Shatters the phone and holds it broken for the duration. " +
                       "Set the duration to 0 to let the game repair it on its own schedule.",
                MagnitudeHelp = "Explosion force. Raised at runtime if it is below the game's own threshold.",
                DefaultKey = Key.Numpad3,
                DefaultDuration = 6f,
                DefaultMagnitude = 15f,
                MinMagnitude = 1f,
                MaxMagnitude = 100f,
                Create = () => new BreakEffect(),
            },
            new()
            {
                Id = "checkpoint_up",
                Display = "CHECKPOINT UP",
                Help = "Teleports up to a higher unlocked checkpoint.",
                MagnitudeHelp = "How many checkpoints to skip.",
                DefaultKey = Key.Numpad4,
                DefaultMagnitude = 1f,
                MinMagnitude = 1f,
                MaxMagnitude = 10f,
                Instant = true,
                Create = () => new CheckpointJumpEffect(1),
            },
            new()
            {
                Id = "checkpoint_down",
                Display = "CHECKPOINT DOWN",
                Help = "Teleports down to a lower unlocked checkpoint.",
                MagnitudeHelp = "How many checkpoints to skip.",
                DefaultKey = Key.Numpad5,
                DefaultMagnitude = 1f,
                MinMagnitude = 1f,
                MaxMagnitude = 10f,
                Instant = true,
                Create = () => new CheckpointJumpEffect(-1),
            },
            new()
            {
                Id = "gravity_high",
                // Not "HEAVY": that is the mass effect further down, and the two are not the
                // same thing. Gravity pulls Flippy down harder; mass changes how hard it hits.
                Display = "HIGH GRAVITY",
                Help = "Cranks gravity up. Pulls Flippy down harder without making it heavier.",
                MagnitudeHelp = "Gravity multiplier while active.",
                DefaultKey = Key.Numpad6,
                DefaultDuration = 10f,
                DefaultMagnitude = 2.5f,
                MinMagnitude = 0.05f,
                MaxMagnitude = 5f,
                Group = EffectGroup.Gravity,
                Scope = EffectScope.NetworkedManager,
                Create = () => new MultiplierEffect(MultiplierKind.Gravity),
            },
            new()
            {
                Id = "gravity_low",
                Display = "FLOATY",
                Help = "Drops gravity to near nothing.",
                MagnitudeHelp = "Gravity multiplier while active.",
                DefaultKey = Key.Numpad7,
                DefaultDuration = 10f,
                DefaultMagnitude = 0.25f,
                MinMagnitude = 0.05f,
                MaxMagnitude = 5f,
                Group = EffectGroup.Gravity,
                Scope = EffectScope.NetworkedManager,
                Create = () => new MultiplierEffect(MultiplierKind.Gravity),
            },
            new()
            {
                Id = "reverse_controls",
                Display = "REVERSED",
                Help = "Inverts the controls, jump direction included.",
                DefaultKey = Key.Numpad8,
                DefaultDuration = 15f,
                Group = EffectGroup.Controls,
                Create = () => new FlagEffect(FlagEffect.Flag.ReverseControls),
            },
            new()
            {
                Id = "no_jump",
                Display = "NO JUMP",
                Help = "Blocks jumping.",
                DefaultKey = Key.NumpadDivide,
                DefaultDuration = 8f,
                Group = EffectGroup.Jump,
                Create = () => new JumpBlockEffect(),
            },
            new()
            {
                Id = "no_air_control",
                Display = "NO AIR CONTROL",
                Help = "Removes air control.",
                DefaultKey = Key.NumpadMultiply,
                DefaultDuration = 10f,
                Group = EffectGroup.Controls,
                Create = () => new FlagEffect(FlagEffect.Flag.NoAirControl),
            },
            new()
            {
                Id = "slowmo",
                Display = "SLOW MOTION",
                Help = "Slows the whole session down. Host only: changing time scale as a " +
                       "client desyncs from the server simulation and FishNet rubber-bands you.",
                MagnitudeHelp = "Time scale multiplier while active.",
                DefaultKey = Key.NumpadMinus,
                DefaultDuration = 8f,
                DefaultMagnitude = 0.5f,
                MinMagnitude = 0.25f,
                MaxMagnitude = 2f,
                Group = EffectGroup.TimeScale,
                Scope = EffectScope.NetworkedManager,
                Create = () => new MultiplierEffect(MultiplierKind.TimeScale),
            },
            new()
            {
                Id = "speedup",
                Display = "FAST FORWARD",
                Help = "Speeds the whole session up. Host only, same reason as slowmo.",
                MagnitudeHelp = "Time scale multiplier while active.",
                DefaultKey = Key.NumpadPlus,
                DefaultDuration = 8f,
                DefaultMagnitude = 1.75f,
                MinMagnitude = 0.25f,
                MaxMagnitude = 2f,
                Group = EffectGroup.TimeScale,
                Scope = EffectScope.NetworkedManager,
                Create = () => new MultiplierEffect(MultiplierKind.TimeScale),
            },

            // Everything below is off by default. The three SharedAsset ones write to
            // PlayerSettingsSO, a ScriptableObject shared by the whole session, and also
            // need General.AllowSharedAssetEffects before they will run.
            new()
            {
                Id = "freeze",
                Display = "FROZEN",
                Help = "Locks Flippy in place and ignores input. Very aggressive, keep it short.",
                DefaultKey = Key.F1,
                DefaultDuration = 3f,
                Group = EffectGroup.Controls,
                Create = () => new FlagEffect(FlagEffect.Flag.Freeze),
            },
            new()
            {
                Id = "moon_jump",
                Display = "MOON JUMP",
                Help = "Multiplies jump force.",
                MagnitudeHelp = "Jump force multiplier applied over the pristine value.",
                DefaultKey = Key.F2,
                DefaultDuration = 10f,
                DefaultMagnitude = 1.8f,
                MinMagnitude = 0.5f,
                MaxMagnitude = 4f,
                Group = EffectGroup.Jump,
                Scope = EffectScope.SharedAsset,
                Create = () => new SettingsTweakEffect("jump_vertical_force"),
            },
            new()
            {
                Id = "ice",
                Display = "ICE",
                Help = "Cuts the angular velocity damping so Flippy spins and slides everywhere.",
                MagnitudeHelp = "Angular damping multiplier. Below 1 is slipperier.",
                DefaultKey = Key.F3,
                DefaultDuration = 12f,
                DefaultMagnitude = 0.2f,
                MinMagnitude = 0.05f,
                MaxMagnitude = 3f,
                Group = EffectGroup.Physics,
                Scope = EffectScope.SharedAsset,
                Create = () => new SettingsTweakEffect("angular_velocity_demultiplier"),
            },
            new()
            {
                Id = "spin",
                Display = "SPIN",
                Help = "Multiplies torque strength.",
                MagnitudeHelp = "Torque multiplier applied over the pristine value.",
                DefaultKey = Key.F4,
                DefaultDuration = 8f,
                DefaultMagnitude = 3f,
                MinMagnitude = 0.5f,
                MaxMagnitude = 6f,
                Group = EffectGroup.Physics,
                Scope = EffectScope.SharedAsset,
                Create = () => new SettingsTweakEffect("torque_strength"),
            },
            new()
            {
                Id = "heavy",
                Display = "HEAVY (MASS)",
                Help = "Makes Flippy weigh more, which changes how hard it hits things. " +
                       "Gravity is left alone, so it does not fall any faster.",
                MagnitudeHelp = "Mass multiplier.",
                DefaultKey = Key.F5,
                DefaultDuration = 12f,
                DefaultMagnitude = 4f,
                MinMagnitude = 0.05f,
                MaxMagnitude = 50f,
                Group = EffectGroup.Weight,
                Create = () => new RigidbodyTweakEffect(RigidbodyTweakEffect.Property.Mass),
            },
            new()
            {
                Id = "light",
                Display = "LIGHT",
                Help = "Makes Flippy weigh almost nothing.",
                MagnitudeHelp = "Mass multiplier.",
                DefaultKey = Key.F6,
                DefaultDuration = 12f,
                DefaultMagnitude = 0.15f,
                MinMagnitude = 0.05f,
                MaxMagnitude = 50f,
                Group = EffectGroup.Weight,
                Create = () => new RigidbodyTweakEffect(RigidbodyTweakEffect.Property.Mass),
            },
            new()
            {
                Id = "drag",
                Display = "THICK AIR",
                Help = "Adds linear damping, so Flippy moves as if through syrup.",
                MagnitudeHelp = "Linear damping, absolute. The game's own value is 0.",
                DefaultKey = Key.F7,
                DefaultDuration = 10f,
                DefaultMagnitude = 3f,
                MinMagnitude = 0f,
                MaxMagnitude = 20f,
                Group = EffectGroup.Drag,
                Create = () => new RigidbodyTweakEffect(RigidbodyTweakEffect.Property.LinearDamping),
            },
            new()
            {
                Id = "feather",
                Display = "FEATHER",
                Help = "Caps how fast Flippy can fall.",
                MagnitudeHelp = "Max fall speed multiplier.",
                DefaultKey = Key.F8,
                DefaultDuration = 12f,
                DefaultMagnitude = 0.25f,
                MinMagnitude = 0.05f,
                MaxMagnitude = 5f,
                Scope = EffectScope.SharedAsset,
                Create = () => new SettingsTweakEffect("max_fall_speed"),
            },
            new()
            {
                Id = "bouncy",
                Display = "BOUNCY",
                Help = "Turns Flippy into a rubber ball.",
                MagnitudeHelp = "Bounciness, 0 to 1. Around 0.9 is a superball.",
                DefaultKey = Key.F9,
                DefaultDuration = 12f,
                DefaultMagnitude = 0.9f,
                MinMagnitude = 0f,
                MaxMagnitude = 1f,
                Create = () => new BouncyEffect(),
            },
            new()
            {
                Id = "long_jump",
                Display = "LONG JUMP",
                Help = "Multiplies the horizontal part of the jump.",
                MagnitudeHelp = "Horizontal jump force multiplier.",
                DefaultKey = Key.F10,
                DefaultDuration = 10f,
                DefaultMagnitude = 2.5f,
                MinMagnitude = 0.1f,
                MaxMagnitude = 6f,
                Scope = EffectScope.SharedAsset,
                Create = () => new SettingsTweakEffect("jump_horizontal_force"),
            },
            new()
            {
                Id = "vibrate",
                Display = "VIBRATE",
                Help = "Shakes Flippy the way the help beam does, without the beam.",
                MagnitudeHelp = "Shake strength.",
                DefaultKey = Key.Numpad9,
                DefaultDuration = 8f,
                DefaultMagnitude = 1f,
                MinMagnitude = 0.1f,
                MaxMagnitude = 10f,
                Create = () => new VibrateEffect(),
            },
            new()
            {
                Id = "player_collisions",
                Display = "BUMPER CARS",
                Help = "Players stop walking through each other and start bumping. " +
                       "Everyone needs the mod for it to feel mutual.",
                DefaultKey = Key.F11,
                DefaultDuration = 20f,
                Create = () => new PlayerCollisionEffect(),
            },
        };

        public static IReadOnlyDictionary<string, EffectDef> ById { get; } = BuildIndex();

        private static Dictionary<string, EffectDef> BuildIndex()
        {
            var map = new Dictionary<string, EffectDef>(All.Length, StringComparer.OrdinalIgnoreCase);
            foreach (EffectDef def in All)
            {
                map[def.Id] = def;
            }

            return map;
        }
    }
}
