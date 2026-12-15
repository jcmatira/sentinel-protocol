using Unity.FPS.Game;
using Unity.FPS.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Unity.FPS.Multiplayer
{
    /// <summary>
    /// Adds a LEAVE SESSION button to the pause menu of a networked mission.
    ///
    /// The menu prefab has no way out of a LAN session - the only disconnect control lives
    /// on the IntroMenu panel, which you cannot reach from inside a level. Without this a
    /// client that wants to bail out has to kill the process.
    ///
    /// Built from code and attached when a mission scene loads, so the prefab and every
    /// level scene stay untouched.
    /// </summary>
    [DisallowMultipleComponent]
    public class SessionLeaveButton : MonoBehaviour
    {
        static Font s_Font;

        Button m_Button;
        Text m_Label;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode loadMode)
        {
            if (scene.name == "IntroMenu" || scene.name == "WinScene" || scene.name == "LoseScene")
                return;

            if (NetworkSession.Instance == null)
                return;

            InGameMenuManager menu = FindAnyObjectByType<InGameMenuManager>();
            if (menu == null || menu.MenuRoot == null)
                return;

            if (menu.MenuRoot.GetComponent<SessionLeaveButton>() != null)
                return;

            menu.MenuRoot.AddComponent<SessionLeaveButton>();
        }

        void Start() => Build();

        void Update()
        {
            if (m_Button == null)
                return;

            NetworkSession session = NetworkSession.Instance;
            bool online = session != null && session.IsOnline;

            if (m_Button.interactable != online)
                m_Button.interactable = online;

            string text = online ? "LEAVE SESSION" : "OFFLINE";
            if (m_Label != null && m_Label.text != text)
                m_Label.text = text;
        }

        void Build()
        {
            if (!(transform is RectTransform))
                return;

            RectTransform rt = CreateRect("Leave Session Button", transform);
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 26f);
            rt.sizeDelta = new Vector2(320f, 46f);

            Image image = rt.gameObject.AddComponent<Image>();
            image.color = new Color(0.52f, 0.18f, 0.18f, 0.95f);

            m_Button = rt.gameObject.AddComponent<Button>();
            m_Button.targetGraphic = image;
            m_Button.onClick.AddListener(OnLeaveClicked);

            m_Label = CreateText("Label", rt, 16, FontStyle.Bold, TextAnchor.MiddleCenter,
                new Color(0.95f, 0.97f, 1f), "LEAVE SESSION");
            m_Label.rectTransform.anchorMin = Vector2.zero;
            m_Label.rectTransform.anchorMax = Vector2.one;
            m_Label.rectTransform.offsetMin = Vector2.zero;
            m_Label.rectTransform.offsetMax = Vector2.zero;

            m_Button.interactable = false;
        }

        void OnLeaveClicked()
        {
            // The pause menu froze time and dropped the master volume; a session that
            // leaves must not carry either of those into the menu.
            Time.timeScale = 1f;
            AudioUtility.SetMasterVolume(1f);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (NetworkSession.Instance != null)
                NetworkSession.Instance.Shutdown();

            SceneManager.LoadScene("IntroMenu");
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
    }
}
