using UnityEngine;
using UnityEngine.InputSystem;

namespace ChaosIsHard.Menu
{
    /// <summary>
    /// Mouse hit-testing for the menu.
    ///
    /// GUI.Button does not fire in this IL2CPP build, so a clickable thing is drawn like
    /// everything else and tested by hand against the cursor. Two rules make that work:
    ///
    ///  - only during Repaint. OnGUI runs several times per frame and wasPressedThisFrame
    ///    stays true across all of them, so testing in any other pass fires the same click
    ///    two or three times.
    ///  - one click per frame for the whole menu, so overlapping rects cannot both take it.
    ///
    /// Reads the Input System rather than legacy Input, like the rest of the mod.
    /// </summary>
    internal static class MouseInput
    {
        private static bool clickUsed;
        private static bool scrollUsed;
        private static Vector2 lastPosition = new(-1f, -1f);
        private static bool moved;

        /// <summary>Cursor position in GUI space, which is y-down unlike the Input System.</summary>
        public static Vector2 Position
        {
            get
            {
                Mouse mouse = Mouse.current;
                if (mouse == null)
                {
                    return new Vector2(-1f, -1f);
                }

                Vector2 point = mouse.position.ReadValue();
                point.y = Screen.height - point.y;
                return point;
            }
        }

        public static bool Available => Mouse.current != null;

        /// <summary>
        /// True when the cursor has moved since the last frame.
        ///
        /// Hovering a row selects it, which would otherwise fight the arrow keys: a cursor
        /// resting anywhere over the list would drag the selection back every frame. Only a
        /// cursor that is actually being moved gets to take it.
        /// </summary>
        public static bool Moved => moved;

        /// <summary>Call once at the top of OnGUI, before anything is drawn.</summary>
        public static void BeginFrame()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint)
            {
                return;
            }

            clickUsed = false;
            scrollUsed = false;

            Vector2 now = Position;
            moved = (now - lastPosition).sqrMagnitude > 1f;
            lastPosition = now;
        }

        /// <summary>True on the frame the cursor is pressed inside the rect.</summary>
        public static bool Hit(Rect rect)
        {
            if (clickUsed || Event.current == null || Event.current.type != EventType.Repaint)
            {
                return false;
            }

            Mouse mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame || !rect.Contains(Position))
            {
                return false;
            }

            clickUsed = true;
            return true;
        }

        public static bool Hover(Rect rect) => Available && rect.Contains(Position);

        /// <summary>
        /// Wheel direction over the rect, +1 up and -1 down. Repaint-gated for the same
        /// reason clicks are: OnGUI runs more than once per frame and the wheel value does
        /// not reset in between.
        ///
        /// Like clicks, one notch is spent once. A value field sitting inside a scrolling
        /// list takes the wheel first, and the list only gets what is left, so pointing at a
        /// number and rolling changes that number instead of scrolling past it.
        /// </summary>
        public static float ScrollOver(Rect rect)
        {
            Mouse mouse = Mouse.current;

            if (mouse == null || scrollUsed || Event.current == null ||
                Event.current.type != EventType.Repaint || !rect.Contains(Position))
            {
                return 0f;
            }

            // The wheel reports 120 per notch on Windows, so only the sign is useful.
            float delta = mouse.scroll.ReadValue().y;
            if (delta == 0f)
            {
                return 0f;
            }

            scrollUsed = true;
            return Mathf.Sign(delta);
        }

        /// <summary>Stops anything drawn later this frame from also taking the click.</summary>
        public static void ConsumeClick() => clickUsed = true;
    }
}
