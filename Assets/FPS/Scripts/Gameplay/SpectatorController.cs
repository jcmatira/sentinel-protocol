using UnityEngine;
using UnityEngine.InputSystem;

namespace Unity.FPS.Gameplay
{
    /// <summary>
    /// Free-fly spectator camera for a downed player.
    ///
    /// While the owning player is dead its input is blocked and its character controller stops
    /// writing to the camera, so this component can drive the player camera's local transform
    /// directly: mouse to look, WASD to fly, Jump/Crouch to rise/sink, Sprint to move faster.
    /// The camera is never reparented - it stays on the player, which means it is cleaned up
    /// automatically when the player despawns at the end of the round.
    ///
    /// <see cref="Begin"/> saves the camera pose and <see cref="End"/> restores it, so the
    /// respawn teleport puts the player back exactly where the character controller expects.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("FPS/Game Mode/Spectator Controller")]
    public class SpectatorController : MonoBehaviour
    {
        [Tooltip("Fly speed in metres per second")]
        public float MoveSpeed = 8f;

        [Tooltip("Speed multiplier while Sprint is held")]
        public float SprintSpeedMultiplier = 3f;

        [Tooltip("Mouse look speed; matches the player's RotationSpeed so spectating feels like walking around")]
        public float LookSensitivity = 200f;

        Camera m_Camera;
        Vector3 m_SavedLocalPosition;
        Quaternion m_SavedLocalRotation;
        float m_Yaw;
        float m_Pitch;
        bool m_Active;

        InputAction m_MoveAction;
        InputAction m_LookAction;
        InputAction m_SprintAction;
        InputAction m_JumpAction;
        InputAction m_CrouchAction;

        /// <summary>True while the camera is under spectator control.</summary>
        public bool IsActive => m_Active;

        /// <summary>Takes over the player camera. Safe to call more than once.</summary>
        public void Begin()
        {
            if (m_Active)
                return;

            PlayerCharacterController player = GetComponent<PlayerCharacterController>();
            if (player == null || player.PlayerCamera == null)
                return;

            m_Camera = player.PlayerCamera;
            ResolveActions();

            m_SavedLocalPosition = m_Camera.transform.localPosition;
            m_SavedLocalRotation = m_Camera.transform.localRotation;

            // Start looking wherever the player was looking, so death never snaps the view.
            Vector3 euler = m_SavedLocalRotation.eulerAngles;
            m_Pitch = euler.x > 180f ? euler.x - 360f : euler.x;
            m_Yaw = euler.y;

            m_Active = true;
        }

        /// <summary>Hands the camera back to the character controller. Safe to call when not active.</summary>
        public void End()
        {
            if (!m_Active)
                return;

            m_Active = false;

            if (m_Camera != null)
            {
                m_Camera.transform.localPosition = m_SavedLocalPosition;
                m_Camera.transform.localRotation = m_SavedLocalRotation;
            }

            m_Camera = null;
        }

        void OnDisable() => End();

        void OnDestroy() => End();

        void ResolveActions()
        {
            if (m_MoveAction != null)
                return;

            // The same Player action map the live player uses, so movement and look feel identical.
            m_MoveAction = InputSystem.actions != null ? InputSystem.actions.FindAction("Player/Move") : null;
            m_LookAction = InputSystem.actions != null ? InputSystem.actions.FindAction("Player/Look") : null;
            m_SprintAction = InputSystem.actions != null ? InputSystem.actions.FindAction("Player/Sprint") : null;
            m_JumpAction = InputSystem.actions != null ? InputSystem.actions.FindAction("Player/Jump") : null;
            m_CrouchAction = InputSystem.actions != null ? InputSystem.actions.FindAction("Player/Crouch") : null;

            m_MoveAction?.Enable();
            m_LookAction?.Enable();
            m_SprintAction?.Enable();
            m_JumpAction?.Enable();
            m_CrouchAction?.Enable();
        }

        void Update()
        {
            if (!m_Active || m_Camera == null)
                return;

            Transform cameraTransform = m_Camera.transform;
            Transform parent = cameraTransform.parent;

            // Look: same per-frame mouse delta maths as PlayerCharacterController, applied to
            // the camera's local rotation so the player body underneath never spins.
            if (m_LookAction != null)
            {
                Vector2 look = m_LookAction.ReadValue<Vector2>();
                m_Yaw += look.x * LookSensitivity;
                m_Pitch = Mathf.Clamp(m_Pitch + look.y * LookSensitivity, -89f, 89f);
            }

            cameraTransform.localRotation = Quaternion.Euler(m_Pitch, m_Yaw, 0f);

            // Move along the camera's yaw (not its pitch) so WASD flies like walking and
            // Jump/Crouch still go straight up and down.
            Vector2 move = m_MoveAction != null ? m_MoveAction.ReadValue<Vector2>() : Vector2.zero;

            float vertical = 0f;
            if (m_JumpAction != null && m_JumpAction.IsPressed())
                vertical += 1f;
            if (m_CrouchAction != null && m_CrouchAction.IsPressed())
                vertical -= 1f;

            Vector3 localMove = Vector3.ClampMagnitude(new Vector3(move.x, vertical, move.y), 1f);
            if (localMove == Vector3.zero)
                return;

            float speed = MoveSpeed;
            if (m_SprintAction != null && m_SprintAction.IsPressed())
                speed *= SprintSpeedMultiplier;

            float worldYaw = (parent != null ? parent.eulerAngles.y : 0f) + m_Yaw;
            Vector3 worldDelta = Quaternion.Euler(0f, worldYaw, 0f) * (localMove * speed * Time.deltaTime);

            cameraTransform.localPosition +=
                parent != null ? parent.InverseTransformVector(worldDelta) : worldDelta;
        }
    }
}
