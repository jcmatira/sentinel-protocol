using Unity.FPS.Game;
using UnityEngine;

namespace Unity.FPS.AI
{
    public class FollowPlayer : MonoBehaviour
    {
        Transform m_PlayerTransform;
        ActorsManager m_ActorsManager;
        Vector3 m_OriginalOffset;
        bool m_HasOffset;

        void Start()
        {
            // A session may not have a player yet (networked levels spawn their avatars
            // after scene load), so a missing player only disables the light when the
            // scene has no ActorsManager at all.
            if (!AcquireTarget() && m_ActorsManager == null)
                enabled = false;
        }

        void LateUpdate()
        {
            // The tracked player can be destroyed under the light mid-scene (round
            // reloads swap the scene player for spawned avatars), so re-resolve the
            // target instead of holding a stale reference forever.
            if (m_PlayerTransform == null && !AcquireTarget())
                return;

            transform.position = m_PlayerTransform.position + m_OriginalOffset;
        }

        bool AcquireTarget()
        {
            if (m_ActorsManager == null)
                m_ActorsManager = FindAnyObjectByType<ActorsManager>();

            if (m_ActorsManager == null)
            {
                enabled = false;
                return false;
            }

            if (m_ActorsManager.Player == null)
                return false;

            m_PlayerTransform = m_ActorsManager.Player.transform;

            // Keep the offset captured from the very first target: the light has been
            // riding it since, so re-basing here would yank the light across the level.
            if (!m_HasOffset)
            {
                m_OriginalOffset = transform.position - m_PlayerTransform.position;
                m_HasOffset = true;
            }

            return true;
        }
    }
}
