using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityGameFramework.Runtime;

namespace Noraneko.Inputs
{
    [Flags]
    public enum InputButtonState : byte
    {
        None = 0,
        Held = 1 << 0,
        Pressed = 1 << 1,
        Released = 1 << 2
    }

    public readonly struct LocalInputSnapshot
    {
        public readonly Vector2 Move;
        public readonly InputButtonState LeftButton;
        public readonly InputButtonState RightButton;

        public LocalInputSnapshot(Vector2 move, InputButtonState leftButton, InputButtonState rightButton)
        {
            Move = move;
            LeftButton = leftButton;
            RightButton = rightButton;
        }
    }

    [DisallowMultipleComponent]
    public sealed class InputCollector : GameFrameworkComponent
    {
        [SerializeField] private InputActionAsset inputActions;

        private InputActionAsset runtimeActions;
        private InputAction move;
        private InputAction leftButton;
        private InputAction rightButton;

        private void OnEnable()
        {
            if (inputActions == null)
            {
                Debug.LogError("输入采集器缺少输入动作资源。", this);
                return;
            }

            runtimeActions = Instantiate(inputActions);
            move = runtimeActions.FindAction("Player/Move");
            leftButton = runtimeActions.FindAction("Player/LeftButton");
            rightButton = runtimeActions.FindAction("Player/RightButton");
            if (move == null || leftButton == null || rightButton == null)
            {
                Debug.LogError("输入动作资源缺少 Player 输入采集所需的动作。", this);
                ReleaseActions();
                return;
            }

            move.Enable();
            leftButton.Enable();
            rightButton.Enable();
        }

        private void OnDisable() => ReleaseActions();

        public LocalInputSnapshot ReadInput()
        {
            if (!isActiveAndEnabled || move == null) return default;

            return new LocalInputSnapshot(move.ReadValue<Vector2>(), ReadButton(leftButton), ReadButton(rightButton));
        }

        private static InputButtonState ReadButton(InputAction action)
        {
            var state = InputButtonState.None;
            if (action.IsPressed()) state |= InputButtonState.Held;
            if (action.WasPressedThisFrame()) state |= InputButtonState.Pressed;
            if (action.WasReleasedThisFrame()) state |= InputButtonState.Released;
            return state;
        }

        private void ReleaseActions()
        {
            if (runtimeActions != null)
            {
                runtimeActions.Disable();
                Destroy(runtimeActions);
            }

            runtimeActions = null;
            move = leftButton = rightButton = null;
        }
    }
}
