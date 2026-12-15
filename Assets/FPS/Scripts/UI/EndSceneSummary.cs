using Unity.FPS.Gameplay;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Unity.FPS.UI
{
    /// <summary>
    /// Adds the campaign summary to WinScene and LoseScene: which missions the session
    /// cleared, how each one ended, and the running session score.
    ///
    /// The end scenes ship with a bare "You WIN" / "You LOSE" and their Play Again / Menu
    /// buttons; this panel supplies the results half of the loop without touching either
    /// scene. The rows come from <see cref="MatchFlowManager"/>'s session record, which
    /// every peer fills in independently, so host and clients all see the same table.
    ///
    /// Built from code, exactly like the rest of the runtime UI in this project.
    /// </summary>
    [DisallowMultipleComponent]
    public class EndSceneSummary : MonoBehaviour
    {
        enum Column
        {
            Left,
            Middle,
            Right
        }

        static readonly Color k_PanelColor = new Color(0.02f, 0.04f, 0.07f, 0.86f);
        static readonly Color k_Accent = new Color(0.42f, 0.88f, 1f);
        static readonly Color k_Text = new Color(0.95f, 0.97f, 1f);
        static readonly Color k_Muted = new Color(0.62f, 0.70f, 0.79f);
        static readonly Color k_Success = new Color(0.45f, 1f, 0.62f);
        static readonly Color k_Danger = new Color(1f, 0.36f, 0.32f);

        const float k_Width = 660f;
        const float k_RowHeight = 40f;

        static Font s_Font;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode loadMode)
        {
            if (scene.name != "WinScene" && scene.name != "LoseScene")
                return;

            if (FindAnyObjectByType<EndSceneSummary>() != null)
                return;

            new GameObject("End Scene Summary").AddComponent<EndSceneSummary>();
        }

        void Start() => Build();

        void Build()
        {
            bool victory = SceneManager.GetActiveScene().name == "WinScene";

            GameObject canvasObject = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);

            Canvas canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 200;

            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var results = MatchFlowManager.Results;
            int rows = Mathf.Max(1, results.Count);

            float height = 136f + rows * k_RowHeight + 72f;

            RectTransform panel = CreateRect("Summary Panel", canvas.transform);
            panel.anchorMin = new Vector2(0f, 1f);
            panel.anchorMax = new Vector2(0f, 1f);
            panel.pivot = new Vector2(0f, 1f);
            panel.anchoredPosition = new Vector2(40f, -40f);
            panel.sizeDelta = new Vector2(k_Width, height);

            Image background = panel.gameObject.AddComponent<Image>();
            background.color = k_PanelColor;
            background.raycastTarget = false;

            RectTransform accent = CreateRect("Accent", panel);
            accent.anchorMin = new Vector2(0f, 0f);
            accent.anchorMax = new Vector2(0f, 1f);
            accent.pivot = new Vector2(0f, 0.5f);
            accent.anchoredPosition = Vector2.zero;
            accent.sizeDelta = new Vector2(3f, 0f);
            Image accentImage = accent.gameObject.AddComponent<Image>();
            accentImage.color = victory ? k_Success : k_Danger;
            accentImage.raycastTarget = false;

            float y = -20f;

            Cell(panel, Column.Left, y, 30f, 22, FontStyle.Bold, victory ? k_Success : k_Danger,
                victory ? "OPERATION BLACKOUT" : "OPERATION TERMINATED");
            y -= 34f;

            Cell(panel, Column.Left, y, 24f, 15, FontStyle.Bold, k_Accent,
                MatchFlowManager.MissionsCleared + " / " + MatchFlowManager.Campaign.Length +
                " MISSIONS CLEARED");
            y -= 32f;

            Cell(panel, Column.Left, y, 20f, 13, FontStyle.Bold, k_Muted, "MISSION");
            Cell(panel, Column.Middle, y, 20f, 13, FontStyle.Bold, k_Muted, "RESULT");
            Cell(panel, Column.Right, y, 20f, 13, FontStyle.Bold, k_Muted, "SCORE");
            y -= 26f;

            if (results.Count == 0)
            {
                Cell(panel, Column.Left, y, 24f, 15, FontStyle.Italic, k_Muted,
                    "No mission was recorded for this session.");
                y -= k_RowHeight;
            }

            for (int i = 0; i < results.Count; i++)
            {
                var result = results[i];
                Color rowColor = result.Cleared ? k_Text : k_Danger;
                FontStyle rowStyle = result.Cleared ? FontStyle.Bold : FontStyle.Normal;

                Cell(panel, Column.Left, y, 26f, 15, rowStyle, rowColor,
                    (i + 1).ToString("0") + "   " + result.Codename);
                Cell(panel, Column.Middle, y, 26f, 15, rowStyle, rowColor,
                    result.Cleared ? "CLEARED" : "LOST");
                Cell(panel, Column.Right, y, 26f, 15, rowStyle, rowColor,
                    result.Score.ToString("00000"));

                y -= k_RowHeight;
            }

            RectTransform divider = CreateRect("Divider", panel);
            divider.anchorMin = new Vector2(0f, 1f);
            divider.anchorMax = new Vector2(1f, 1f);
            divider.pivot = new Vector2(0.5f, 1f);
            divider.anchoredPosition = new Vector2(0f, y - 6f);
            divider.sizeDelta = new Vector2(-36f, 1f);
            Image dividerImage = divider.gameObject.AddComponent<Image>();
            dividerImage.color = new Color(1f, 1f, 1f, 0.16f);
            dividerImage.raycastTarget = false;
            y -= 18f;

            Cell(panel, Column.Left, y, 34f, 20, FontStyle.Bold, k_Accent,
                "SESSION SCORE   " + MatchFlowManager.TotalScore.ToString("00000"));

            Debug.Log("[Summary] " + (victory ? "campaign complete" : "campaign failed") + ": " +
                      MatchFlowManager.MissionsCleared + "/" + MatchFlowManager.Campaign.Length +
                      " missions cleared, session score " + MatchFlowManager.TotalScore);
        }

        /// <summary>
        /// One cell of the table. The panel is split into three fixed columns - mission,
        /// result and score - so the rows line up regardless of the font's character widths.
        /// </summary>
        static Text Cell(Transform parent, Column column, float y, float height, int fontSize,
            FontStyle style, Color color, string content)
        {
            RectTransform rt = CreateRect("Cell", parent);

            switch (column)
            {
                case Column.Middle:
                    rt.anchorMin = new Vector2(0f, 1f);
                    rt.anchorMax = new Vector2(0f, 1f);
                    rt.pivot = new Vector2(0f, 1f);
                    rt.anchoredPosition = new Vector2(360f, y);
                    rt.sizeDelta = new Vector2(150f, height);
                    break;

                case Column.Right:
                    rt.anchorMin = new Vector2(1f, 1f);
                    rt.anchorMax = new Vector2(1f, 1f);
                    rt.pivot = new Vector2(1f, 1f);
                    rt.anchoredPosition = new Vector2(-18f, y);
                    rt.sizeDelta = new Vector2(160f, height);
                    break;

                default:
                    rt.anchorMin = new Vector2(0f, 1f);
                    rt.anchorMax = new Vector2(0f, 1f);
                    rt.pivot = new Vector2(0f, 1f);
                    rt.anchoredPosition = new Vector2(18f, y);
                    rt.sizeDelta = new Vector2(330f, height);
                    break;
            }

            Text text = rt.gameObject.AddComponent<Text>();
            text.font = GetFont();
            text.fontSize = fontSize;
            text.fontStyle = style;
            text.alignment = column == Column.Right ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
            text.color = color;
            text.text = content;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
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
    }
}
