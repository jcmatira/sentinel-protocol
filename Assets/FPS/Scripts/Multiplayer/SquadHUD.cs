using Unity.FPS.Gameplay;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Unity.FPS.Multiplayer
{
    /// <summary>
    /// In-game squad roster for a LAN session, built from code so no prefab or scene
    /// editing is needed.
    ///
    /// It shows two things the menu panel cannot: how many players are in the session right
    /// now (so a mid-mission drop is visible without opening the pause menu), and - for a
    /// client that joined after the mission started - the deployment screen it waits behind
    /// until the next round boundary gives it an avatar.
    /// </summary>
    [DisallowMultipleComponent]
    public class SquadHUD : MonoBehaviour
    {
        static readonly Color k_PanelColor = new Color(0.02f, 0.04f, 0.07f, 0.62f);
        static readonly Color k_Accent = new Color(0.42f, 0.88f, 1f);
        static readonly Color k_Text = new Color(0.95f, 0.97f, 1f);
        static readonly Color k_Muted = new Color(0.62f, 0.70f, 0.79f);

        static SquadHUD s_Instance;
        static Font s_Font;

        Canvas m_Canvas;
        Text m_RosterText;
        CanvasGroup m_WaitGroup;
        Text m_WaitText;

        public static SquadHUD EnsureExists()
        {
            if (s_Instance != null)
                return s_Instance;

            GameObject go = new GameObject("Squad HUD");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<SquadHUD>();
            s_Instance.Build();
            return s_Instance;
        }

        public static void Shutdown()
        {
            if (s_Instance == null)
                return;

            Destroy(s_Instance.gameObject);
            s_Instance = null;
        }

        void Awake()
        {
            if (s_Instance != null && s_Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            s_Instance = this;
        }

        void OnDestroy()
        {
            if (s_Instance == this)
                s_Instance = null;
        }

        void Build()
        {
            GameObject canvasObject = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);

            m_Canvas = canvasObject.GetComponent<Canvas>();
            m_Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            m_Canvas.sortingOrder = 160;

            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // ---------- roster panel (top left) ----------
            RectTransform panel = CreateRect("Roster Panel", canvasObject.transform);
            SetRect(panel, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(24f, -24f), new Vector2(330f, 74f));

            Image background = panel.gameObject.AddComponent<Image>();
            background.color = k_PanelColor;
            background.raycastTarget = false;

            RectTransform accent = CreateRect("Accent", panel);
            SetRect(accent, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f),
                Vector2.zero, new Vector2(3f, 0f));
            Image accentImage = accent.gameObject.AddComponent<Image>();
            accentImage.color = k_Accent;
            accentImage.raycastTarget = false;

            m_RosterText = CreateText("Roster", panel, 16, FontStyle.Bold, TextAnchor.MiddleLeft,
                k_Text, string.Empty);
            SetRect(m_RosterText.rectTransform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                new Vector2(-14f, 0f), new Vector2(-28f, 0f));
            m_RosterText.horizontalOverflow = HorizontalWrapMode.Wrap;
            m_RosterText.lineSpacing = 1.15f;

            // ---------- deployment screen (mid-mission joiner with no avatar yet) ----------
            RectTransform wait = CreateRect("Deployment Screen", canvasObject.transform);
            wait.anchorMin = Vector2.zero;
            wait.anchorMax = Vector2.one;
            wait.offsetMin = Vector2.zero;
            wait.offsetMax = Vector2.zero;

            m_WaitGroup = wait.gameObject.AddComponent<CanvasGroup>();
            m_WaitGroup.alpha = 0f;
            m_WaitGroup.blocksRaycasts = false;
            m_WaitGroup.interactable = false;

            Image veil = CreateRect("Veil", wait).gameObject.AddComponent<Image>();
            veil.rectTransform.anchorMin = Vector2.zero;
            veil.rectTransform.anchorMax = Vector2.one;
            veil.rectTransform.offsetMin = Vector2.zero;
            veil.rectTransform.offsetMax = Vector2.zero;
            veil.color = new Color(0.01f, 0.03f, 0.05f, 0.82f);
            veil.raycastTarget = false;

            m_WaitText = CreateText("Message", wait, 34, FontStyle.Bold, TextAnchor.MiddleCenter,
                k_Accent, string.Empty);
            SetRect(m_WaitText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1300f, 220f));
            AddShadow(m_WaitText);
        }

        void Update()
        {
            NetworkSession session = NetworkSession.Instance;
            string sceneName = SceneManager.GetActiveScene().name;

            bool inMission = session != null && session.IsOnline &&
                             sceneName != "IntroMenu" && sceneName != "WinScene" &&
                             sceneName != "LoseScene";

            if (!inMission)
            {
                m_Canvas.enabled = false;
                return;
            }

            m_Canvas.enabled = true;

            bool hasAvatar = LocalAvatar() != null;
            int count = session.PlayerCount;

            m_RosterText.text = "SQUAD   " + count + "/" + NetworkSession.MaxPlayers +
                                (session.IsHost ? "     HOST" : string.Empty) + "\n" +
                                (hasAvatar
                                    ? "YOU  IN THE FIGHT"
                                    : "YOU  DEPLOYING NEXT ROUND");

            bool waiting = !hasAvatar;
            bool visible = m_WaitGroup.alpha > 0f;
            if (visible != waiting)
                m_WaitGroup.alpha = waiting ? 1f : 0f;

            if (waiting)
                m_WaitText.text = "REINFORCEMENT PENDING\n" +
                                  "The squad is still in the fight.\n" + DeploymentLine();
        }

        /// <summary>How a mid-mission joiner gets in: now if the round is opening, else at the next one.</summary>
        static string DeploymentLine()
        {
            RoundManager round = FindAnyObjectByType<RoundManager>();
            if (round == null)
                return "You deploy at the next round.";

            if (round.CurrentPhase == RoundManager.Phase.Warmup)
            {
                int seconds = Mathf.Max(1, Mathf.CeilToInt(round.PhaseTimeRemaining));
                return "You deploy in " + seconds + "s.";
            }

            return "You deploy when this round ends.";
        }

        NetworkPlayer LocalAvatar()
        {
            NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>();
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] != null && players[i].IsSpawned && players[i].IsOwner)
                    return players[i];
            }

            return null;
        }

        static Font GetFont()
        {
            if (s_Font == null)
            {
                s_Font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (s_Font == null)
                    s_Font = Font.CreateDynamicFontFromOSFont("Arial", 16);
            }

            return s_Font;
        }

        static RectTransform CreateRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform) go.transform;
        }

        static void SetRect(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
            Vector2 anchoredPosition, Vector2 size)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPosition;
            rt.sizeDelta = size;
        }

        static Text CreateText(string name, Transform parent, int fontSize, FontStyle style,
            TextAnchor alignment, Color color, string content)
        {
            RectTransform rt = CreateRect(name, parent);
            Text text = rt.gameObject.AddComponent<Text>();
            text.font = GetFont();
            text.fontSize = fontSize;
            text.fontStyle = style;
            text.alignment = alignment;
            text.color = color;
            text.text = content;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }

        static void AddShadow(Text text)
        {
            Shadow shadow = text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
        }
    }
}
