using System.Collections;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VirtualMuseum
{
    /// <summary>
    /// Інформаційна панель експоната (World Space UI). З'являється біля вибраного експоната
    /// з анімацією та звуком, показує мультимедійний опис і кнопки керування.
    /// </summary>
    public class ExhibitInfoPanel : MonoBehaviour
    {
        public static ExhibitInfoPanel Instance { get; private set; }

        [Header("Елементи")]
        public Canvas canvas;
        public CanvasGroup canvasGroup;
        public RectTransform card;
        public TMP_Text categoryText;
        public TMP_Text titleText;
        public TMP_Text authorText;
        public TMP_Text metaText;
        public TMP_Text bodyText;
        public RawImage previewImage;
        public AspectRatioFitter previewFitter;
        public Button moreButton;
        public Button guideButton;
        public Button teleportButton;
        public Button closeButton;
        public TMP_Text moreButtonLabel;

        [Header("Поведінка")]
        public float animDuration = 0.28f;
        [Tooltip("Плавно повертати панель до користувача")]
        public bool faceUser = true;
        [Tooltip("Автоматично закрити, якщо користувач відійшов далі, ніж на N метрів (0 - вимкнено)")]
        public float autoCloseDistance = 7f;
        [Tooltip("Показувати панель поруч із користувачем, а не біля експоната")]
        public bool placeNearUser = true;
        [Tooltip("Відстань від очей користувача до панелі, м")]
        public float distanceFromUser = 1.3f;
        [Tooltip("Зміщення панелі по висоті відносно очей, м")]
        public float heightOffset = -0.15f;

        Exhibit _current;
        bool _expanded;
        bool _visible;
        float _vis;
        float _openDistance;
        bool _repositioning; // після телепорту, доки панель не переставлено, автозакриття вимкнене
        Camera _cam;

        public Exhibit Current => _current;
        public bool IsVisible => _visible;

        void Awake()
        {
            Instance = this;
            if (moreButton) moreButton.onClick.AddListener(ToggleMore);
            if (guideButton) guideButton.onClick.AddListener(AskGuide);
            if (teleportButton) teleportButton.onClick.AddListener(GoToExhibit);
            if (closeButton) closeButton.onClick.AddListener(Close);
            ApplyVisibility(0f);
        }

        void OnEnable()
        {
            Exhibit.AnySelected += Show;
            Exhibit.AnyDeselected += OnDeselected;
            UserTeleport.Teleported += OnUserTeleported;
        }

        void OnDisable()
        {
            Exhibit.AnySelected -= Show;
            Exhibit.AnyDeselected -= OnDeselected;
            UserTeleport.Teleported -= OnUserTeleported;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void Show(Exhibit exhibit)
        {
            if (!exhibit || !exhibit.data) return;
            bool same = _current == exhibit && _visible;
            _current = exhibit;
            if (!same) _expanded = false;
            Fill();
            Place(true);
            if (!same) FeedbackAudio.PanelOpen(transform.position);
            _visible = true;
            // експонат могли вибрати променем здалеку - відлік ведемо від відстані на момент відкриття
            _openDistance = _cam ? Vector3.Distance(_cam.transform.position, transform.position) : 0f;
        }

        public void Hide()
        {
            if (!_visible) return;
            _visible = false;
            FeedbackAudio.PanelClose(transform.position);
        }

        void OnDeselected(Exhibit exhibit)
        {
            if (exhibit == _current) Hide();
        }

        void ToggleMore()
        {
            _expanded = !_expanded;
            FeedbackAudio.Button(transform.position);
            Fill();
        }

        void AskGuide()
        {
            FeedbackAudio.Button(transform.position);
            if (_current && MuseumGuide.Instance) MuseumGuide.Instance.Narrate(_current);
        }

        void GoToExhibit()
        {
            FeedbackAudio.Button(transform.position);
            if (_current) UserTeleport.ToExhibit(_current);
        }

        void OnUserTeleported(Exhibit exhibit)
        {
            if (!_visible || !_current) return;
            _repositioning = true;
            StartCoroutine(ReplaceAfterTeleport());
        }

        /// <summary>Телепорт виконується в наступних кадрах — потім ставимо панель перед користувачем на новому місці.</summary>
        IEnumerator ReplaceAfterTeleport()
        {
            for (int i = 0; i < 3; i++) yield return null;
            _repositioning = false;
            if (!_visible || !_current) yield break;
            Place(true);
            _openDistance = _cam ? Vector3.Distance(_cam.transform.position, transform.position) : 0f;
        }

        void Close()
        {
            FeedbackAudio.Button(transform.position);
            if (_current) _current.Deselect();
            else Hide();
        }

        void Fill()
        {
            var d = _current.data;
            if (categoryText) categoryText.text = $"{d.CategoryName.ToUpperInvariant()}  •  {d.hall}";
            if (titleText) titleText.text = d.title;
            if (authorText) authorText.text = string.IsNullOrEmpty(d.dateText) ? d.author : $"{d.author}, {d.dateText}";

            if (metaText)
            {
                var sb = new StringBuilder();
                AppendMeta(sb, "Техніка", d.technique);
                AppendMeta(sb, "Розміри", d.dimensions);
                AppendMeta(sb, "Зберігається", d.location);
                metaText.text = sb.ToString().TrimEnd();
            }

            if (bodyText)
            {
                if (_expanded)
                {
                    var sb = new StringBuilder(d.fullDescription);
                    if (d.facts != null && d.facts.Length > 0)
                    {
                        sb.Append("\n\n<color=#E3B65C><b>Цікаві факти</b></color>");
                        foreach (var f in d.facts) sb.Append("\n• ").Append(f);
                    }
                    bodyText.text = sb.ToString();
                }
                else
                {
                    bodyText.text = d.shortDescription;
                }
            }

            if (moreButtonLabel) moreButtonLabel.text = _expanded ? "Коротко" : "Детальніше";
            if (teleportButton) teleportButton.interactable = UserTeleport.CanTeleportTo(_current);

            if (previewImage)
            {
                previewImage.texture = d.previewImage;
                previewImage.enabled = d.previewImage != null;
                if (previewFitter && d.previewImage)
                    previewFitter.aspectRatio = (float)d.previewImage.width / Mathf.Max(1, d.previewImage.height);
            }
        }

        static void AppendMeta(StringBuilder sb, string label, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            sb.Append("<color=#9C9486>").Append(label).Append(":</color> ").Append(value).Append('\n');
        }

        void Place(bool snap)
        {
            Transform anchor = _current.infoPanelAnchor ? _current.infoPanelAnchor : _current.transform;
            transform.position = anchor.position;
            if (!_cam) _cam = Camera.main;
            if (placeNearUser && _cam)
            {
                // панель з'являється перед користувачем (у бік якоря), щоб текст було добре видно у VR
                Vector3 eye = _cam.transform.position;
                Vector3 dir = anchor.position - eye;
                dir.y = 0f;
                float dist = dir.magnitude;
                if (dist > 0.01f)
                    transform.position = eye + dir / dist * Mathf.Min(dist, distanceFromUser) + Vector3.up * heightOffset;
            }
            if (snap) transform.rotation = anchor.rotation;
            FaceUser(snap ? 1f : Time.deltaTime * 3f);
        }

        void FaceUser(float t)
        {
            if (!faceUser) return;
            if (!_cam) _cam = Camera.main;
            if (!_cam) return;
            Vector3 dir = transform.position - _cam.transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir.normalized, Vector3.up), Mathf.Clamp01(t));
        }

        void Update()
        {
            float target = _visible ? 1f : 0f;
            if (!Mathf.Approximately(_vis, target))
            {
                _vis = Mathf.MoveTowards(_vis, target, Time.deltaTime / Mathf.Max(0.01f, animDuration));
                ApplyVisibility(_vis);
            }

            if (_visible && _current)
            {
                FaceUser(Time.deltaTime * 2.5f);
                if (autoCloseDistance > 0f && _cam && !_repositioning &&
                    Vector3.Distance(_cam.transform.position, transform.position) > Mathf.Max(autoCloseDistance, _openDistance + 3f))
                {
                    _current.Deselect();
                }
            }
        }

        void ApplyVisibility(float v)
        {
            if (canvasGroup)
            {
                canvasGroup.alpha = v;
                canvasGroup.interactable = _visible;
                canvasGroup.blocksRaycasts = v > 0.5f;
            }
            if (card)
            {
                // ease-out-back для «пружного» появи
                float e = 1f + 2.2f * Mathf.Pow(v - 1f, 3f) + 1.2f * Mathf.Pow(v - 1f, 2f);
                card.localScale = Vector3.one * Mathf.LerpUnclamped(0.82f, 1f, e);
            }
            if (canvas) canvas.enabled = v > 0.001f;
        }
    }
}
