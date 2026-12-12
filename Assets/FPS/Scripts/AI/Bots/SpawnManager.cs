using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unity.FPS.AI
{
    /// <summary>
    /// Collects the spawn candidates for a mission and hands out spawn poses for the wave.
    /// Candidate order is sorted by hierarchy path (same rule as the replicated enemy list),
    /// and the pose math is pure, so every peer places the bots identically.
    /// </summary>
    public class SpawnManager : MonoBehaviour
    {
        readonly List<Vector3> m_Positions = new List<Vector3>();
        readonly List<Quaternion> m_Rotations = new List<Quaternion>();

        public int CandidateCount => m_Positions.Count;

        /// <summary>
        /// Fallback chain: explicit Bot-role SpawnPoint markers, then the enemies placed in
        /// the scene, then the players, then the origin. Called once per scene load, before
        /// any bot is spawned, so it only ever sees scene content. Player-role markers are
        /// ignored here - they belong to the human squad.
        /// </summary>
        public void Build()
        {
            m_Positions.Clear();
            m_Rotations.Clear();

            SpawnPoint[] markers = FindObjectsByType<SpawnPoint>();
            Array.Sort(markers, CompareByHierarchy);
            for (int i = 0; i < markers.Length; i++)
            {
                if (markers[i].SpawnRole != SpawnPoint.Role.Bot)
                    continue;

                Add(markers[i].transform);
            }

            if (m_Positions.Count == 0)
            {
                EnemyController[] enemies = FindObjectsByType<EnemyController>();
                Array.Sort(enemies, CompareByHierarchy);
                for (int i = 0; i < enemies.Length; i++)
                    Add(enemies[i].transform);
            }

            if (m_Positions.Count == 0)
            {
                GameObject[] players = GameObject.FindGameObjectsWithTag("Player");
                Array.Sort(players, CompareByHierarchy);
                for (int i = 0; i < players.Length; i++)
                    Add(players[i].transform);
            }

            if (m_Positions.Count == 0)
            {
                m_Positions.Add(Vector3.zero);
                m_Rotations.Add(Quaternion.identity);
            }
        }

        /// <summary>
        /// Pose for spawn slot <paramref name="index"/>: candidates are used in order and,
        /// once they run out, wrapped around with a golden-angle ring offset so bots never
        /// stack on exactly the same point.
        /// </summary>
        public void GetSpawnPose(int index, out Vector3 position, out Quaternion rotation)
        {
            int candidate = index % m_Positions.Count;
            int ring = index / m_Positions.Count;

            float angle = index * 2.39996323f; // golden angle keeps the offsets evenly spread
            float radius = 1f + ring;
            Vector3 offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;

            position = m_Positions[candidate] + offset;
            rotation = m_Rotations[candidate];
        }

        void Add(Transform source)
        {
            m_Positions.Add(source.position);
            m_Rotations.Add(source.rotation);
        }

        static int CompareByHierarchy(Component a, Component b) => CompareByHierarchy(a.gameObject, b.gameObject);

        static int CompareByHierarchy(GameObject a, GameObject b)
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
    }
}
