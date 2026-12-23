using UnityEngine;
using UnityEngine.InputSystem;

namespace Solaria
{
    /// <summary>Réunit le tactile, la manette et le clavier en une seule lecture par image.</summary>
    public static class InputHub
    {
        // remplis par les boutons à l'écran
        public static Vector2 TouchMove, TouchLook;
        public static bool TouchRun, TouchJump, TouchAction, TouchPlace, TouchInteract, TouchNextTool, TouchMenu;

        public static Vector2 Move, Look;                 // Look : degrés pour cette image
        public static bool Run, Jump, JumpPressed, Action, Place, InteractPressed, NextToolPressed, MenuPressed, MapPressed;
        public static int ToolPressed = -1;
        public static bool UsingGamepad { get; private set; }

        static bool lastJump, lastInteract, lastNext, lastMenu;

        static Vector2 Dead(Vector2 v) => v.magnitude < .15f ? Vector2.zero : v;

        public static void Poll()
        {
            var move = TouchMove;
            var look = TouchLook;                          // déjà en degrés
            bool run = TouchRun, jump = TouchJump, action = TouchAction, place = TouchPlace;
            bool interact = TouchInteract, next = TouchNextTool, menu = TouchMenu, map = false;
            int tool = -1;
            if (move != Vector2.zero || look != Vector2.zero || action || jump) UsingGamepad = false;
            TouchLook = Vector2.zero;
            TouchInteract = TouchNextTool = TouchMenu = false;

            var pad = Gamepad.current;
            if (pad != null)
            {
                var l = Dead(pad.leftStick.ReadValue());
                var r = Dead(pad.rightStick.ReadValue());
                if (l != Vector2.zero || r != Vector2.zero || pad.buttonSouth.isPressed || pad.rightTrigger.isPressed) UsingGamepad = true;
                move += l;
                look += r * r.magnitude * 190f * Time.unscaledDeltaTime;
                run |= pad.leftStickButton.isPressed || l.magnitude > .97f;
                jump |= pad.buttonSouth.isPressed;
                action |= pad.rightTrigger.ReadValue() > .35f;
                place |= pad.leftTrigger.ReadValue() > .35f;
                interact |= pad.buttonWest.isPressed;
                next |= pad.rightShoulder.isPressed || pad.leftShoulder.isPressed;
                menu |= pad.startButton.isPressed;
                map |= pad.selectButton.wasPressedThisFrame || pad.buttonNorth.wasPressedThisFrame;
            }

            var keys = Keyboard.current;
            if (keys != null)
            {
                float x = (keys.dKey.isPressed ? 1 : 0) - (keys.aKey.isPressed ? 1 : 0);
                float y = (keys.wKey.isPressed || keys.upArrowKey.isPressed ? 1 : 0) - (keys.sKey.isPressed || keys.downArrowKey.isPressed ? 1 : 0);
                move += new Vector2(x, y);
                float turn = (keys.rightArrowKey.isPressed ? 1 : 0) - (keys.leftArrowKey.isPressed ? 1 : 0);
                look.x += turn * 100f * Time.unscaledDeltaTime;
                run |= keys.leftShiftKey.isPressed;
                jump |= keys.spaceKey.isPressed;
                action |= keys.fKey.isPressed;
                place |= keys.rKey.isPressed;
                interact |= keys.eKey.isPressed;
                next |= keys.tabKey.isPressed;
                menu |= keys.escapeKey.isPressed;
                map |= keys.mKey.wasPressedThisFrame;
                if (keys.digit1Key.wasPressedThisFrame) tool = 0;
                if (keys.digit2Key.wasPressedThisFrame) tool = 1;
                if (keys.digit3Key.wasPressedThisFrame) tool = 2;
            }

            Move = Vector2.ClampMagnitude(move, 1f);
            Look = look * Settings.Sensitivity;
            if (Settings.InvertY) Look.y = -Look.y;
            Run = run;
            Jump = jump;
            JumpPressed = jump && !lastJump;
            Action = action;
            Place = place;
            InteractPressed = interact && !lastInteract;
            NextToolPressed = next && !lastNext;
            MenuPressed = menu && !lastMenu;
            MapPressed = map;
            ToolPressed = tool;
            lastJump = jump;
            lastInteract = interact;
            lastNext = next;
            lastMenu = menu;
        }

        public static void Release()
        {
            TouchMove = TouchLook = Vector2.zero;
            TouchRun = TouchJump = TouchAction = TouchPlace = false;
        }
    }
}
