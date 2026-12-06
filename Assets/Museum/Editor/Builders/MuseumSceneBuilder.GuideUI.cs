using System.Collections.Generic;
using System.Linq;
using TMPro;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace VirtualMuseum.EditorTools
{
    /// <summary>Гід-робот, інформаційна панель експоната та World Space UI лобі.</summary>
    public static partial class MuseumSceneBuilder
    {
        public static readonly Vector3 GuideHome = new Vector3(1.5f, 0f, -4.7f);
        public const float GuideHoverHeight = 1.3f;
        const string VoiceIdleStatus = "X (лівий контролер) або V — голос  •  T — команда текстом  •  1–7, 0 — дії пульта";
        static TMP_Text _voiceStatusText;

        // ------------------------------------------------------------------ info panel

        static void BuildInfoPanel(Transform ui)
        {
            var root = new GameObject("ExhibitInfoPanel");
            root.transform.SetParent(ui, false);
            root.transform.position = new Vector3(0f, -10f, 0f);
            var panel = root.AddComponent<ExhibitInfoPanel>();

            var canvas = UIFactory.WorldCanvas("Canvas", root.transform, new Vector2(1000f, 640f), 0.00085f, true);
            panel.canvas = canvas;
            var group = canvas.gameObject.AddComponent<CanvasGroup>();
            panel.canvasGroup = group;

            var card = UIFactory.Image("Card", canvas.transform, UIFactory.PanelColor, UIFactory.Rounded);
            UIFactory.Stretch(card.rectTransform);
            card.raycastTarget = true;
            panel.card = card.rectTransform;
            var accent = UIFactory.Image("Accent", card.transform, UIFactory.AccentColor, UIFactory.Rounded);
            UIFactory.Place(accent.rectTransform, 28f, 14f, 944f, 6f);

            var frame = UIFactory.Image("PreviewFrame", card.transform, new Color(0.02f, 0.02f, 0.025f, 1f), UIFactory.Rounded);
            UIFactory.Place(frame.rectTransform, 28f, 36f, 300f, 300f);
            var imgRt = UIFactory.Rect("Preview", frame.transform);
            UIFactory.Stretch(imgRt, 10f);
            var raw = imgRt.gameObject.AddComponent<RawImage>();
            raw.raycastTarget = false;
            var fitter = imgRt.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            panel.previewImage = raw;
            panel.previewFitter = fitter;

            panel.categoryText = UIFactory.Text("Category", card.transform, "КАТЕГОРІЯ", 22f, UIFactory.AccentColor, TextAlignmentOptions.TopLeft, FontStyles.Bold);
            UIFactory.Place(panel.categoryText.rectTransform, 352f, 36f, 620f, 28f);
            panel.titleText = UIFactory.Text("Title", card.transform, "Назва експоната", 42f, UIFactory.TextColor, TextAlignmentOptions.TopLeft, FontStyles.Bold);
            UIFactory.Place(panel.titleText.rectTransform, 352f, 66f, 620f, 104f);
            panel.titleText.enableAutoSizing = true;
            panel.titleText.fontSizeMin = 26f;
            panel.titleText.fontSizeMax = 42f;
            panel.authorText = UIFactory.Text("Author", card.transform, "Автор", 28f, UIFactory.MutedText, TextAlignmentOptions.TopLeft, FontStyles.Italic);
            UIFactory.Place(panel.authorText.rectTransform, 352f, 172f, 620f, 34f);
            panel.metaText = UIFactory.Text("Meta", card.transform, "", 23f, UIFactory.TextColor);
            UIFactory.Place(panel.metaText.rectTransform, 352f, 212f, 620f, 124f);
            panel.metaText.enableAutoSizing = true;
            panel.metaText.fontSizeMin = 17f;
            panel.metaText.fontSizeMax = 23f;

            var divider = UIFactory.Image("Divider", card.transform, new Color(1f, 1f, 1f, 0.08f));
            UIFactory.Place(divider.rectTransform, 28f, 350f, 944f, 2f);
            panel.bodyText = UIFactory.Text("Body", card.transform, "", 27f, UIFactory.TextColor);
            UIFactory.Place(panel.bodyText.rectTransform, 28f, 362f, 944f, 178f);
            panel.bodyText.enableAutoSizing = true;
            panel.bodyText.fontSizeMin = 17f;
            panel.bodyText.fontSizeMax = 27f;
            panel.bodyText.lineSpacing = 4f;

            // 4 кнопки по 221 px з проміжком 20 px на ширині 944 px
            panel.moreButton = UIFactory.Button("MoreButton", card.transform, "Детальніше", 26f, out var moreLabel);
            UIFactory.Place((RectTransform)panel.moreButton.transform, 28f, 556f, 221f, 60f);
            panel.moreButtonLabel = moreLabel;
            panel.guideButton = UIFactory.Button("GuideButton", card.transform, "Розповідь гіда", 26f, out _, new Color(0.13f, 0.32f, 0.42f, 1f));
            UIFactory.Place((RectTransform)panel.guideButton.transform, 269f, 556f, 221f, 60f);
            panel.teleportButton = UIFactory.Button("TeleportButton", card.transform, "Перейти", 26f, out _, new Color(0.14f, 0.36f, 0.2f, 1f));
            UIFactory.Place((RectTransform)panel.teleportButton.transform, 510f, 556f, 221f, 60f);
            panel.closeButton = UIFactory.Button("CloseButton", card.transform, "Закрити", 26f, out _, new Color(0.38f, 0.14f, 0.14f, 1f));
            UIFactory.Place((RectTransform)panel.closeButton.transform, 751f, 556f, 221f, 60f);

            PrefabUtility.SaveAsPrefabAssetAndConnect(root, PrefabDir + "/ExhibitInfoPanel.prefab", InteractionMode.AutomatedAction);
        }

        // ------------------------------------------------------------------ guide

        static MuseumGuide BuildGuide(UnityEditor.Animations.AnimatorController controller)
        {
            var root = new GameObject("MuseumGuide_RoboGuide");
            root.transform.position = GuideHome + Vector3.up * GuideHoverHeight;
            root.transform.rotation = Quaternion.LookRotation(new Vector3(-1.5f, 0f, -1.9f).normalized);
            var mod = root.AddComponent<NavMeshModifier>();
            mod.ignoreFromBuild = true;

            var agent = root.AddComponent<NavMeshAgent>();
            agent.baseOffset = GuideHoverHeight;
            agent.radius = 0.4f;
            agent.height = 0.9f;
            agent.speed = 1.5f;
            agent.angularSpeed = 240f;
            agent.acceleration = 3f;
            agent.stoppingDistance = 0.1f;
            agent.autoBraking = true;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.LowQualityObstacleAvoidance;

            var visual = new GameObject("Visual").transform;
            visual.SetParent(root.transform, false);
            var robotPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MuseumAssets.Models + "/Robot/SpaceRobot.fbx");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(robotPrefab, visual);
            model.transform.localPosition = Vector3.zero;
            visual.localRotation = _modelCorrection;
            var animator = model.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            Renderer lens = null, tip = null;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    // меш лінзи має 2 матеріали (метал + світло), антена - лише світло
                    if (r.name.StartsWith("Lens")) mats[i] = i == 0 ? M["Robot_Metal"] : M["Robot_Light"];
                    else if (r.name.StartsWith("AntennaTip")) mats[i] = M["Robot_Light"];
                    else if (r.name.StartsWith("Body") || r.name.StartsWith("Shoulder") || r.name.StartsWith("Elbow") || r.name.StartsWith("Wrist") || r.name.StartsWith("Neck"))
                        mats[i] = M["Robot_White"];
                    else mats[i] = M["Robot_Metal"];
                }
                r.sharedMaterials = mats;
                if (r.name.StartsWith("Lens")) lens = r;
                if (r.name.StartsWith("AntennaTip")) tip = r;
            }

            var guide = root.AddComponent<MuseumGuide>();
            guide.animator = animator;
            guide.agent = agent;
            guide.lightRenderers = new[] { lens, tip }.Where(r => r).ToArray();

            if (lens)
            {
                var lensLight = AddLight("LensLight", lens.transform, Vector3.zero, LightType.Point, new Color(0.3f, 0.8f, 1f), 0.8f, 1.6f);
                lensLight.transform.position = lens.bounds.center + root.transform.forward * 0.08f;
                guide.lensLight = lensLight;
            }

            var voice = root.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 1f;
            voice.minDistance = 1.5f;
            voice.maxDistance = 20f;
            voice.rolloffMode = AudioRolloffMode.Linear;
            guide.voice = voice;

            var humGo = Go("HoverHum", root.transform, Vector3.zero);
            var hum = humGo.AddComponent<AudioSource>();
            hum.clip = MuseumAssets.Audio.GetValueOrDefault("robot_hum_loop");
            hum.loop = true;
            hum.playOnAwake = true;
            hum.volume = 0.12f;
            hum.spatialBlend = 1f;
            hum.minDistance = 0.5f;
            hum.maxDistance = 6f;
            hum.rolloffMode = AudioRolloffMode.Linear;
            guide.hoverHum = hum;

            var A = MuseumAssets.Audio;
            guide.greetClip = A.GetValueOrDefault("robot_greet");
            guide.pointClip = A.GetValueOrDefault("robot_point");
            guide.listenClip = A.GetValueOrDefault("robot_listen");
            guide.confusedClip = A.GetValueOrDefault("robot_confused");
            guide.chirpClips = Enumerable.Range(1, 4).Select(i => A.GetValueOrDefault("robot_chirp_" + i)).Where(c => c).ToArray();

            // інтерактивність: наведення/вибір самого гіда
            var col = root.AddComponent<SphereCollider>();
            col.radius = 0.42f;
            col.center = new Vector3(0f, 0.08f, 0f);
            guide.interactable = root.AddComponent<XRSimpleInteractable>();

            // «антигравітаційне» світіння під роботом
            var glow = Go("HoverGlow", root.transform, new Vector3(0f, -0.42f, 0f));
            glow.AddComponent<MeshFilter>().sharedMesh = MeshFactory.FlatQuad(0.7f);
            var gmr = glow.AddComponent<MeshRenderer>();
            gmr.sharedMaterial = M["FX_Glow"];
            gmr.shadowCastingMode = ShadowCastingMode.Off;

            guide.bubble = BuildSpeechBubble(root.transform);

            var home = new GameObject("GuideHomePoint").transform;
            home.position = GuideHome;
            guide.homePoint = home;

            PrefabUtility.SaveAsPrefabAssetAndConnect(root, PrefabDir + "/MuseumGuide_RoboGuide.prefab", InteractionMode.AutomatedAction);
            return guide;
        }

        static GuideSpeechBubble BuildSpeechBubble(Transform parent)
        {
            var holder = Go("SpeechBubble", parent, new Vector3(0f, 0.7f, 0f));
            holder.AddComponent<Billboard>();
            var bubble = holder.AddComponent<GuideSpeechBubble>();
            var canvas = UIFactory.WorldCanvas("Canvas", holder.transform, new Vector2(620f, 400f), 0.0015f, false);
            ((RectTransform)canvas.transform).pivot = new Vector2(0.5f, 0f);
            var group = canvas.gameObject.AddComponent<CanvasGroup>();
            var panel = UIFactory.Image("Panel", canvas.transform, new Color(0.06f, 0.1f, 0.14f, 0.92f), UIFactory.Rounded);
            var prt = panel.rectTransform;
            prt.anchorMin = prt.anchorMax = new Vector2(0.5f, 0f);
            prt.pivot = new Vector2(0.5f, 0f);
            prt.anchoredPosition = Vector2.zero;
            prt.sizeDelta = new Vector2(620f, 140f);
            var border = UIFactory.Image("Accent", panel.transform, new Color(0.3f, 0.8f, 1f, 1f), UIFactory.Rounded);
            border.rectTransform.anchorMin = new Vector2(0f, 0f);
            border.rectTransform.anchorMax = new Vector2(0f, 1f);
            border.rectTransform.pivot = new Vector2(0f, 0.5f);
            border.rectTransform.offsetMin = new Vector2(10f, 14f);
            border.rectTransform.offsetMax = new Vector2(18f, -14f);
            var text = UIFactory.Text("Text", panel.transform, "", 32f, UIFactory.TextColor, TextAlignmentOptions.MidlineLeft);
            UIFactory.Stretch(text.rectTransform);
            text.rectTransform.offsetMin = new Vector2(36f, 28f);
            text.rectTransform.offsetMax = new Vector2(-36f, -28f);
            text.overflowMode = TextOverflowModes.Overflow;
            bubble.canvas = canvas;
            bubble.canvasGroup = group;
            bubble.panel = prt;
            bubble.text = text;
            bubble.width = 620f;
            bubble.padding = new Vector2(36f, 28f);
            return bubble;
        }

        // ------------------------------------------------------------------ lobby UI

        static void BuildLobbyUI(Transform ui, MuseumGuide guide)
        {
            // табло привітання та статистики на центральній стіні лобі
            var board = new GameObject("WelcomeBoard");
            board.transform.SetParent(ui, false);
            board.transform.position = new Vector3(0f, 2.55f, ZFront - 0.17f);
            var info = board.AddComponent<MuseumInfoBoard>();
            var c = UIFactory.WorldCanvas("Canvas", board.transform, new Vector2(1500f, 760f), 0.0029f, false);
            var bg = UIFactory.Image("Background", c.transform, new Color(0.06f, 0.06f, 0.075f, 0.96f), UIFactory.Rounded);
            UIFactory.Stretch(bg.rectTransform);
            var acc = UIFactory.Image("Accent", bg.transform, UIFactory.AccentColor, UIFactory.Rounded);
            UIFactory.Place(acc.rectTransform, 50f, 40f, 1400f, 8f);
            info.titleText = UIFactory.Text("Title", bg.transform, "Віртуальний музей мистецтва та історії", 72f, UIFactory.TextColor, TextAlignmentOptions.Top, FontStyles.Bold);
            UIFactory.Place(info.titleText.rectTransform, 50f, 66f, 1400f, 96f);
            info.titleText.enableAutoSizing = true;
            info.titleText.fontSizeMin = 40f;
            info.titleText.fontSizeMax = 68f;
            var sub = UIFactory.Text("Subtitle", bg.transform, "Ласкаво просимо! Ліворуч — Зала мистецтва, праворуч — Лицарська зала.", 34f, UIFactory.AccentColor, TextAlignmentOptions.Top);
            UIFactory.Place(sub.rectTransform, 50f, 164f, 1400f, 50f);

            var statsHeader = UIFactory.Text("StatsHeader", bg.transform, "Експозиція", 38f, UIFactory.TextColor, TextAlignmentOptions.TopLeft, FontStyles.Bold);
            UIFactory.Place(statsHeader.rectTransform, 70f, 250f, 640f, 50f);
            info.statsText = UIFactory.Text("Stats", bg.transform, PreviewStatistics(), 28f, UIFactory.MutedText);
            UIFactory.Place(info.statsText.rectTransform, 70f, 306f, 660f, 420f);
            info.statsText.enableAutoSizing = true;
            info.statsText.fontSizeMin = 18f;
            info.statsText.fontSizeMax = 34f;

            var helpHeader = UIFactory.Text("HelpHeader", bg.transform, "Як користуватися", 38f, UIFactory.TextColor, TextAlignmentOptions.TopLeft, FontStyles.Bold);
            UIFactory.Place(helpHeader.rectTransform, 790f, 250f, 640f, 50f);
            var help = UIFactory.Text("Help", bg.transform,
                "• <b>Промінь + курок</b> — вибрати експонат і відкрити опис\n" +
                "• <b>Телепорт</b> — стік уперед, наведіть дугу на підлогу або кільце біля експоната; або кнопка «Перейти» на панелі\n" +
                "• <b>Робо-гід</b> підлетить і розповість про вибраний експонат\n" +
                "• <b>Меч, щит і спис</b> можна взяти в руки — вони повернуться на місце\n" +
                "• <b>Голос</b>: кнопка X лівого контролера, далі — «Покажи Мону Лізу», «Далі», «Допомога»\n" +
                "• Пульт гіда праворуч від вас демонструє його анімації", 27f, UIFactory.MutedText);
            UIFactory.Place(help.rectTransform, 790f, 306f, 650f, 420f);
            help.enableAutoSizing = true;
            help.fontSizeMin = 18f;
            help.fontSizeMax = 33f;

            // вивіски над прорізами залів
            HallSign(ui, "Sign_ArtHall", new Vector3(-5.5f, 4.4f, ZFront - 0.17f), "ЗАЛА МИСТЕЦТВА", "← Живопис • Скульптура");
            HallSign(ui, "Sign_KnightHall", new Vector3(5.5f, 4.4f, ZFront - 0.17f), "ЛИЦАРСЬКА ЗАЛА", "Зброя • Обладунки →");

            // пульт керування гідом
            var stand = new GameObject("GuideControlStand");
            stand.transform.SetParent(ui, false);
            stand.transform.position = new Vector3(2.6f, 0f, -5.7f);
            stand.transform.rotation = Quaternion.LookRotation(new Vector3(2.6f, 0f, -5.7f) - new Vector3(0f, 0f, -6.8f));
            Box("Post", stand.transform, new Vector3(0f, 0.5f, 0f), new Vector3(0.08f, 1.0f, 0.08f), M["Metal_Brass"], true, true, false, false);
            Box("Foot", stand.transform, new Vector3(0f, 0.015f, 0f), new Vector3(0.45f, 0.03f, 0.45f), M["Metal_Brass"], false, true, false, false);
            var tilt = Go("Tilt", stand.transform, new Vector3(0f, 1.12f, -0.02f), Quaternion.Euler(35f, 0f, 0f)).transform;
            Box("Back", tilt, new Vector3(0f, 0f, 0.012f), new Vector3(0.84f, 0.61f, 0.02f), M["Plaque_Dark"], false, true, false, false);
            var pc = UIFactory.WorldCanvas("Canvas", tilt, new Vector2(800f, 580f), 0.001f, true);
            pc.transform.localPosition = new Vector3(0f, 0f, -0.002f);
            var pbg = UIFactory.Image("Background", pc.transform, UIFactory.PanelColor, UIFactory.Rounded);
            UIFactory.Stretch(pbg.rectTransform);
            var title = UIFactory.Text("Title", pbg.transform, "Пульт Робо-гіда", 40f, UIFactory.TextColor, TextAlignmentOptions.Top, FontStyles.Bold);
            UIFactory.Place(title.rectTransform, 20f, 18f, 760f, 52f);
            var st = UIFactory.Text("Subtitle", pbg.transform, "Демонстрація станів і анімацій помічника", 22f, UIFactory.AccentColor, TextAlignmentOptions.Top);
            UIFactory.Place(st.rectTransform, 20f, 70f, 760f, 32f);
            var cp = stand.AddComponent<GuideControlPanel>();
            cp.guide = guide;
            string[] labels = { "Привітання", "Розповідь", "Слухання", "Вказівка", "Не зрозумів", "Екскурсія ▶", "Додому", "Стоп" };
            var buttons = new Button[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                int col = i % 2, row = i / 2;
                var color = i == 7 ? new Color(0.38f, 0.14f, 0.14f, 1f) : i == 5 ? new Color(0.13f, 0.32f, 0.42f, 1f) : UIFactory.ButtonColor;
                buttons[i] = UIFactory.Button("Button_" + i, pbg.transform, labels[i], 28f, out _, color);
                UIFactory.Place((RectTransform)buttons[i].transform, 30f + col * 380f, 112f + row * 86f, 360f, 72f);
            }
            // голосова команда - на всю ширину під сіткою кнопок
            cp.voiceButton = UIFactory.Button("Button_Voice", pbg.transform, "Голосова команда (X / V)", 28f, out _, new Color(0.14f, 0.36f, 0.2f, 1f));
            UIFactory.Place((RectTransform)cp.voiceButton.transform, 30f, 456f, 740f, 72f);
            cp.greetButton = buttons[0];
            cp.talkButton = buttons[1];
            cp.listenButton = buttons[2];
            cp.pointButton = buttons[3];
            cp.confusedButton = buttons[4];
            cp.tourButton = buttons[5];
            cp.homeButton = buttons[6];
            cp.stopButton = buttons[7];
            var foot = UIFactory.Text("Footer", pbg.transform, VoiceIdleStatus, 18f, UIFactory.MutedText, TextAlignmentOptions.Top);
            UIFactory.Place(foot.rectTransform, 20f, 538f, 760f, 34f);
            foot.enableAutoSizing = true;
            foot.fontSizeMin = 14f;
            foot.fontSizeMax = 20f;
            _voiceStatusText = foot;
        }

        static void HallSign(Transform ui, string name, Vector3 pos, string title, string subtitle)
        {
            var go = new GameObject(name);
            go.transform.SetParent(ui, false);
            go.transform.position = pos;
            var c = UIFactory.WorldCanvas("Canvas", go.transform, new Vector2(1100f, 240f), 0.0042f, false);
            var bg = UIFactory.Image("Background", c.transform, new Color(0.05f, 0.05f, 0.06f, 0.92f), UIFactory.Rounded);
            UIFactory.Stretch(bg.rectTransform);
            var t = UIFactory.Text("Title", bg.transform, title, 96f, UIFactory.AccentColor, TextAlignmentOptions.Top, FontStyles.Bold);
            UIFactory.Place(t.rectTransform, 20f, 24f, 1060f, 120f);
            t.characterSpacing = 4f;
            t.enableAutoSizing = true;
            t.fontSizeMin = 56f;
            t.fontSizeMax = 92f;
            t.overflowMode = TextOverflowModes.Overflow;
            var s = UIFactory.Text("Subtitle", bg.transform, subtitle, 46f, UIFactory.TextColor, TextAlignmentOptions.Top);
            UIFactory.Place(s.rectTransform, 20f, 150f, 1060f, 70f);
        }

        static string PreviewStatistics()
        {
            var data = MuseumAssets.Data.Values.ToList();
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Експонатів в експозиції: <b>{data.Count}</b>");
            foreach (var g in data.GroupBy(d => d.category).OrderByDescending(g => g.Count()))
                sb.AppendLine($"  • {ExhibitData.GetCategoryName(g.Key)}: {g.Count()}");
            var halls = data.GroupBy(d => d.hall).ToList();
            sb.AppendLine($"Залів: <b>{halls.Count}</b>");
            foreach (var h in halls) sb.AppendLine($"  • {h.Key}: {h.Count()}");
            var oldest = data.OrderBy(d => d.year).First();
            var newest = data.OrderByDescending(d => d.year).First();
            sb.AppendLine($"Найдавніший: <b>{oldest.title}</b> ({oldest.dateText})");
            sb.Append($"Наймолодший: <b>{newest.title}</b> ({newest.dateText})");
            return sb.ToString();
        }
    }
}
