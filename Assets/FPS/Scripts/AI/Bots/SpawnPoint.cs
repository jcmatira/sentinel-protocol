using UnityEngine;

namespace Unity.FPS.AI
{
    /// <summary>
    /// Optional marker for bot spawn locations. Scenes without markers fall back to the
    /// positions of the enemies already placed in the level (see <see cref="SpawnManager"/>),
    /// so levels converted before markers existed keep working unchanged.
    /// </summary>
    public class SpawnPoint : MonoBehaviour
    {
        void OnDrawGizmos()
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(transform.position, 0.5f);
            Gizmos.DrawLine(transform.position, transform.position + transform.forward);
        }
    }
}
