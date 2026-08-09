using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace ChaosIsHard
{
    /// <summary>
    /// Single-key polling through the Input System, which is what the game uses.
    ///
    /// Note that the Input System reads physical key positions on a US layout, so a bind
    /// is a position on the keyboard and not the letter printed on the cap. The defaults
    /// live on the numpad for that reason.
    /// </summary>
    internal static class InputReader
    {
        // BepInEx's interop does not expose the Keyboard[Key] indexer, so the control is
        // resolved through the property Unity generates for each key, and then cached.
        private static readonly Dictionary<Key, PropertyInfo> Properties = new();

        private const float RepeatDelay = 0.4f;
        private const float RepeatInterval = 0.06f;

        private static Key[] allKeys;

        public static bool WasPressedThisFrame(Key key)
        {
            if (key == Key.None)
            {
                return false;
            }

            KeyControl control = ResolveControl(key);
            return control != null && control.wasPressedThisFrame;
        }

        public static bool IsHeld(Key key)
        {
            if (key == Key.None)
            {
                return false;
            }

            KeyControl control = ResolveControl(key);
            return control != null && control.isPressed;
        }

        public static bool ShiftHeld => IsHeld(Key.LeftShift) || IsHeld(Key.RightShift);

        /// <summary>
        /// True when the key repeats: fires once immediately, then steadily while held.
        /// Used by the menu so a value can be dragged instead of tapped.
        /// </summary>
        public static bool WasPressedOrRepeating(Key key, ref float nextRepeatAt)
        {
            if (WasPressedThisFrame(key))
            {
                nextRepeatAt = Time.unscaledTime + RepeatDelay;
                return true;
            }

            if (!IsHeld(key))
            {
                nextRepeatAt = 0f;
                return false;
            }

            if (Time.unscaledTime < nextRepeatAt)
            {
                return false;
            }

            nextRepeatAt = Time.unscaledTime + RepeatInterval;
            return true;
        }

        /// <summary>First key pressed this frame, for rebinding. Key.None when there is none.</summary>
        public static Key ReadAnyKey()
        {
            if (Keyboard.current == null)
            {
                return Key.None;
            }

            allKeys ??= (Key[])Enum.GetValues(typeof(Key));

            foreach (Key key in allKeys)
            {
                if (key != Key.None && WasPressedThisFrame(key))
                {
                    return key;
                }
            }

            return Key.None;
        }

        /// <summary>
        /// The character a key stands for when typing a name, or '\0' when it does not
        /// stand for one.
        ///
        /// Hand-rolled because GUI.TextField crashes in this build and the Input System's
        /// text events are not reachable through the interop. It reads physical key
        /// positions on a US layout, like every other bind in the mod, which is good enough
        /// for naming a preset.
        /// </summary>
        public static char TypedChar(Key key, bool shift)
        {
            if (key >= Key.A && key <= Key.Z)
            {
                char letter = (char)('a' + (key - Key.A));
                return shift ? char.ToUpperInvariant(letter) : letter;
            }

            if (key >= Key.Digit1 && key <= Key.Digit9)
            {
                return (char)('1' + (key - Key.Digit1));
            }

            if (key >= Key.Numpad1 && key <= Key.Numpad9)
            {
                return (char)('1' + (key - Key.Numpad1));
            }

            return key switch
            {
                Key.Digit0 or Key.Numpad0 => '0',
                Key.Space => ' ',
                Key.Minus or Key.NumpadMinus => '-',
                _ => '\0',
            };
        }

        /// <summary>
        /// Logs every key pressed this frame. Some stream integrations send virtual keys
        /// instead of scancodes, and this is the quickest way to see what actually arrives.
        /// </summary>
        public static void LogPressedKeys()
        {
            if (Keyboard.current == null)
            {
                return;
            }

            allKeys ??= (Key[])Enum.GetValues(typeof(Key));

            foreach (Key key in allKeys)
            {
                if (key != Key.None && WasPressedThisFrame(key))
                {
                    ChaosPlugin.Logger.LogInfo($"[key] {key}");
                }
            }
        }

        private static KeyControl ResolveControl(Key key)
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return null;
            }

            if (!Properties.TryGetValue(key, out PropertyInfo property))
            {
                property = typeof(Keyboard).GetProperty(ToPropertyName(key),
                    BindingFlags.Public | BindingFlags.Instance);

                if (property == null)
                {
                    ChaosPlugin.Logger.LogWarning($"Key '{key}' has no control on Keyboard, ignoring it.");
                }

                Properties[key] = property;
            }

            return property?.GetValue(keyboard) as KeyControl;
        }

        // Key.LeftBracket -> leftBracketKey, Key.Space -> spaceKey, Key.A -> aKey
        private static string ToPropertyName(Key key)
        {
            string name = key.ToString();
            return char.ToLowerInvariant(name[0]) + name.Substring(1) + "Key";
        }
    }
}
