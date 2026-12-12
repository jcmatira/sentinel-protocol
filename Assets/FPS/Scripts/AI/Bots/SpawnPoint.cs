using System;
using UnityEngine;

namespace Unity.FPS.AI
{
    /// <summary>
    /// Marker for mission spawn locations. Two roles:
    ///
    ///   Bot    - feeds <see cref="SpawnManager"/>'s candidate list for the bot wave.
    ///   Player - decides where the human squad spawns and respawns in a network session
    ///            (see NetworkSession.ServerSpawnPlayers).
    ///
    /// Scenes without markers fall back to the positions of the enemies already placed in
    /// the level (see <see cref="SpawnManager"/>) and the single-player start, so levels
    /// converted before markers existed keep working unchanged.
    /// </summary>
    public class SpawnPoint : MonoBehaviour
    {
        /// <summary>Who the marker is for.</summary>
        public enum Role
        {
            Bot = 0,
            Player = 1
        }

        [Tooltip("Bot markers feed the BotDirector's wave; Player markers decide where the squad spawns.")]
        public Role SpawnRole = Role.Bot;

        /// <summary>
        /// Every Player-role marker in the scene, sorted by hierarchy path so client 0, 1, 2...
        /// always receive the same markers on every load. Empty when the level was converted
        /// before markers existed.
        /// </summary>
        public static SpawnPoint[] FindPlayerSpawns()
        {
            SpawnPoint[] all = FindObjectsByType<SpawnPoint>();

            int playerCount = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].SpawnRole == Role.Player)
                    playerCount++;
            }

            SpawnPoint[] result = new SpawnPoint[playerCount];
            for (int i = 0, j = 0; i < all.Length; i++)
            {
                if (all[i].SpawnRole == Role.Player)
                    result[j++] = all[i];
            }

            Array.Sort(result, CompareByHierarchyPath);
            return result;
        }

        static int CompareByHierarchyPath(SpawnPoint a, SpawnPoint b)
        {
            int byName = string.CompareOrdinal(a.name, b.name);
            if (byName != 0)
                return byName;

            return string.CompareOrdinal(GetHierarchyPath(a.transform), GetHierarchyPath(b.transform));
        }

        static string GetHierarchyPath(Transform transform)
        {
            string path = transform.name;
            Transform current = transform.parent;
            while (current != null)
            {
                path = current.name + "/" + path;
                current = current.parent;
            }

            return path;
        }

        void OnDrawGizmos()
        {
            Gizmos.color = SpawnRole == Role.Player ? Color.green : Color.cyan;
            Gizmos.DrawWireSphere(transform.position, 0.5f);
            Gizmos.DrawLine(transform.position, transform.position + transform.forward);
        }
    }
}
