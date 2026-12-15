using System.Collections;
using Unity.FPS.Game;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Unity.FPS.Gameplay
{
    /// <summary>
    /// Radio chatter for a mission: a couple of squad/command lines when the level opens,
    /// a pair of lines once the fight is under way, and one line when the mission is decided.
    ///
    /// The lines come from <see cref="MatchFlowManager"/>'s campaign table, so the words on
    /// screen always match the story bible. They are delivered through the Microgame's own
    /// <see cref="DisplayMessageEvent"/>, which the scene's DisplayMessageManager turns into
    /// a toast - the same channel <c>BossEncounter</c> uses for its phase announcements.
    ///
    /// Created by <see cref="GameModeManager"/> alongside the HUD, so it exists in
    /// single-player and on every peer of a network session; the toast is a local UI event
    /// and never carries gameplay authority.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("FPS/Game Mode/Mission Chatter")]
    public class MissionChatter : MonoBehaviour
    {
        /// <summary>Delay before the first opening line, long enough for the intro card.</summary>
        const float k_OpeningDelay = 2.5f;

        /// <summary>Gap between two lines of the same beat.</summary>
        const float k_LineGap = 5f;

        /// <summary>How long the mid-fight beat waits if the squad has not reached half the wave.</summary>
        const float k_MidFallback = 45f;

        GameModeManager m_Mode;
        MatchFlowManager.MissionInfo m_Mission;
        float m_StartTime;
        bool m_PlayOpening;
        bool m_OpeningDone;
        bool m_MidDone;
        bool m_EndDone;

        public static MissionChatter Create(GameModeManager mode)
        {
            GameObject go = new GameObject("Mission Chatter");
            MissionChatter chatter = go.AddComponent<MissionChatter>();
            chatter.m_Mode = mode;
            return chatter;
        }

        void Awake() => m_StartTime = Time.time;

        void Start()
        {
            string sceneName = SceneManager.GetActiveScene().name;
            if (!MatchFlowManager.TryGetMission(sceneName, out m_Mission))
            {
                Destroy(gameObject);
                return;
            }

            // The opening lines are part of the mission's identity, not of every rematch:
            // a best-of-5 reloads the level for round 2 and must not repeat them.
            RoundManager round = FindAnyObjectByType<RoundManager>();
            m_PlayOpening = round == null || round.RoundNumber <= 1;

            if (m_PlayOpening)
                StartCoroutine(PlayLines(m_Mission.OpeningChatter, k_OpeningDelay, OnOpeningDone));
            else
                m_OpeningDone = true;
        }

        void OnOpeningDone() => m_OpeningDone = true;

        void Update()
        {
            if (m_Mode == null)
                return;

            if (!m_MidDone && MidFightDue())
            {
                m_MidDone = true;
                StartCoroutine(PlayLines(m_Mission.MidChatter, 0f, null));
            }

            if (m_MidDone && !m_EndDone && MissionDecided())
            {
                m_EndDone = true;
                Say(m_Mode.CurrentOutcome == GameModeManager.Outcome.Victory
                    ? m_Mission.VictoryChatter
                    : m_Mission.DefeatChatter);
            }
        }

        /// <summary>
        /// The mission is over, not merely the round. In a best-of-5
        /// <see cref="GameModeManager.CurrentOutcome"/> flips to Victory after every single
        /// round win, so the victory line ("Foundry is dark") has to wait for the match to
        /// actually be decided, or it plays three times before the squad has cleared anything.
        /// </summary>
        bool MissionDecided()
        {
            if (m_Mode.BestOfFive)
                return m_Mode.MatchOver;

            return m_Mode.CurrentOutcome != GameModeManager.Outcome.InProgress;
        }

        /// <summary>
        /// Half the wave is down, or the fallback timer elapsed. Both peers see the same
        /// kill count (the server broadcasts it), so they fire the same beat.
        /// </summary>
        bool MidFightDue()
        {
            int total = m_Mode.TotalEnemies;
            if (total > 0 && m_Mode.Kills * 2 >= total)
                return true;

            // The opening beat itself already burns the first few seconds of the fallback.
            float baseline = m_PlayOpening && !m_OpeningDone ? k_OpeningDelay + k_LineGap : 0f;
            return Time.time - m_StartTime >= k_MidFallback + baseline;
        }

        static IEnumerator PlayLines(string[] lines, float initialDelay, System.Action onDone)
        {
            if (initialDelay > 0f)
                yield return new WaitForSeconds(initialDelay);

            for (int i = 0; i < lines.Length; i++)
            {
                Say(lines[i]);
                if (i + 1 < lines.Length)
                    yield return new WaitForSeconds(k_LineGap);
            }

            onDone?.Invoke();
        }

        static void Say(string line)
        {
            if (string.IsNullOrEmpty(line))
                return;

            Debug.Log("[Radio] " + line);

            DisplayMessageEvent message = Events.DisplayMessageEvent;
            message.Message = line;
            message.DelayBeforeDisplay = 0f;
            EventManager.Broadcast(message);
        }
    }
}
