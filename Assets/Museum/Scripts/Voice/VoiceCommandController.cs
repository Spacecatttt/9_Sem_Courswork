using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using Whisper;
using Whisper.Utils;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace VirtualMuseum.Voice
{
    /// <summary>
    /// Голосові команди українською для гіда (ПК VR під Windows).
    /// Активація: кнопка X лівого контролера, клавіша V або кнопка «Голосова команда» на пульті гіда.
    /// Фраза розпізнається офлайн моделлю Whisper, розбирається <see cref="VoiceCommandParser"/> і виконується гідом.
    /// Клавіша T відкриває поле для введення команди текстом (перевірка без мікрофона).
    /// </summary>
    public class VoiceCommandController : MonoBehaviour
    {
        public static VoiceCommandController Instance { get; private set; }

        public MuseumGuide guide;

        [Header("Розпізнавання (whisper.unity)")]
        public WhisperManager whisper;
        public MicrophoneRecord microphone;
        [Tooltip("Передати Whisper назви експонатів і авторів як підказку — покращує розпізнавання власних назв")]
        public bool buildInitialPrompt = true;

        [Tooltip("Рядок стану на пульті гіда (необов'язково)")]
        public TMP_Text statusText;

        [Header("Активація")]
        [Tooltip("Прив'язка кнопки XR-контролера (Input System)")]
        public string xrButtonBinding = "<XRController>{LeftHand}/{PrimaryButton}";
#if ENABLE_INPUT_SYSTEM
        public Key keyboardKey = Key.V;
        public Key textInputKey = Key.T;
#endif
        [Tooltip("Максимальна тривалість запису однієї фрази, с")]
        public float maxListenTime = 15f;

        [Header("Репліки")]
        [TextArea(3, 8)] public string helpText =
            "Скажіть, наприклад: «Покажи Мону Лізу», «Розкажи про меч», «Перейди до щита», «Далі», «Попередній», «Повтори», " +
            "«Детальніше», «Скільки експонатів?», «Найдавніший експонат», «Закрий», «Додому» або «Стоп».";
        [TextArea(1, 3)] public string unavailableText =
            "Голосове розпізнавання недоступне.";
        [TextArea(1, 3)] public string noExhibitText = "Спершу виберіть експонат — або назвіть його.";
        [TextArea(1, 3)] public string idleStatus = "Голос: кнопка X лівого контролера або V";
        [Header("Озвучення голосових відповідей")]
            public AudioClip helpClip;
            public AudioClip statisticsClip;
            public AudioClip noExhibitClip;

        public bool IsListening { get; private set; }
        public VoiceCommand LastCommand { get; private set; }
        /// <summary>Відкрито поле введення тексту (інші гарячі клавіші мають ігнорувати клавіатуру).</summary>
        public bool IsTextInputOpen => _textInputOpen;

        /// <summary>Рядок стану (для UI).</summary>
        public event Action<string> StatusChanged;
        /// <summary>Кожна розібрана команда (для логів / тестів).</summary>
        public event Action<VoiceCommand> CommandExecuted;

        ISpeechRecognizer _recognizer;
        float _listenStart;
#if ENABLE_INPUT_SYSTEM
        InputAction _xrAction;
#endif
        bool _textInputOpen;
        int _textInputOpenedFrame;
        string _typed = "";

        MuseumGuide G => guide ? guide : MuseumGuide.Instance;

        void Awake()
        {
            Instance = this;
        }

        void OnEnable()
        {
            if (whisper && microphone)
            {
                _recognizer = new WhisperSpeechRecognizer(whisper, microphone);
                _recognizer.Recognized += OnRecognized;
                _recognizer.Progress += OnProgress;
                _recognizer.Failed += OnFailed;
                InitWhisper();
            }
#if ENABLE_INPUT_SYSTEM
            if (!string.IsNullOrEmpty(xrButtonBinding))
            {
                _xrAction = new InputAction("VoiceCommand", InputActionType.Button, xrButtonBinding);
                _xrAction.performed += _ => ToggleListening();
                _xrAction.Enable();
            }
#endif
            SetStatus(idleStatus);
        }

        void OnDisable()
        {
#if ENABLE_INPUT_SYSTEM
            if (_xrAction != null)
            {
                _xrAction.Disable();
                _xrAction.Dispose();
                _xrAction = null;
            }
#endif
            if (_recognizer != null)
            {
                _recognizer.Recognized -= OnRecognized;
                _recognizer.Progress -= OnProgress;
                _recognizer.Failed -= OnFailed;
                _recognizer.Dispose();
                _recognizer = null;
            }
            IsListening = false;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Update()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null && !_textInputOpen)
            {
                if (kb[keyboardKey].wasPressedThisFrame) ToggleListening();
                if (kb[textInputKey].wasPressedThisFrame) OpenTextInput();
            }
#endif
            // занадто довга фраза - завершуємо запис і розпізнаємо сказане
            if (IsListening && microphone && microphone.IsRecording && Time.time - _listenStart > maxListenTime)
                _recognizer.StopListening();
        }

        // ------------------------------------------------------------------ Public API

        /// <summary>
        /// Кнопка контролера / клавіша / кнопка пульта: почати слухати; повторне натискання під час запису —
        /// завершити фразу достроково; під час розпізнавання — скасувати.
        /// </summary>
        public void ToggleListening()
        {
            if (!IsListening) StartListening();
            else if (microphone && microphone.IsRecording) _recognizer.StopListening();
            else CancelListening();
        }

        public void StartListening()
        {
            if (IsListening) return;
            if (_recognizer == null || !_recognizer.IsAvailable)
            {
                string reason = _recognizer != null ? _recognizer.UnavailableReason : null;
                SetStatus("Голос недоступний — натисніть T, щоб ввести команду");
                if (G) G.ShowConfused(reason ?? unavailableText);
                return;
            }
            IsListening = true;
            _listenStart = Time.time;
            FeedbackAudio.Button(G ? G.transform.position : transform.position);
            if (G) G.SetListening(true);
            SetStatus("Слухаю…");
            _recognizer.StartListening();
        }

        public void CancelListening()
        {
            if (!IsListening) return;
            IsListening = false;
            _recognizer?.Cancel();
            if (G) G.SetListening(false);
            SetStatus(idleStatus);
        }

        /// <summary>Виконати команду, задану текстом (як після розпізнавання).</summary>
        public void Submit(string phrase) => Submit(new List<string> { phrase });

        public void Submit(IList<string> alternatives)
        {
            var cmd = VoiceCommandParser.ParseBest(alternatives, Registry ? Registry.AllData : null);
            SetStatus(string.IsNullOrEmpty(cmd.phrase) ? idleStatus : $"Почуто: «{cmd.phrase}»");
            Debug.Log($"[Voice] «{cmd.phrase}» → {cmd}");
            Execute(cmd);
        }

        // ------------------------------------------------------------------ Recognizer events

        void OnProgress(string text)
        {
            if (IsListening) SetStatus(text);
        }

        async void InitWhisper()
        {
            whisper.language = "uk";
            whisper.translateToEnglish = false;
            if (buildInitialPrompt) whisper.initialPrompt = BuildInitialPrompt();
            if (whisper.IsLoaded || whisper.IsLoading) return;
            string path = WhisperSpeechRecognizer.ModelFullPath(whisper);
            if (!File.Exists(path))
            {
                Debug.LogWarning("[Voice] Модель Whisper не знайдено: " + path +
                                 "\nЗавантажте її: меню Virtual Museum → Download Whisper Model.");
                return;
            }
            await whisper.InitModel();
            Debug.Log(whisper.IsLoaded ? "[Voice] Модель Whisper завантажено: " + path : "[Voice] Не вдалося завантажити модель Whisper");
        }

        /// <summary>Підказка-контекст для Whisper: правопис назв експонатів і авторів.</summary>
        static string BuildInitialPrompt()
        {
            var titles = Registry ? Registry.AllData.Select(d => d.title).Where(t => !string.IsNullOrEmpty(t)) : Enumerable.Empty<string>();
            // лише словник назв, без дієслів-команд: Whisper інколи «повторює» підказку на шумі
            return string.Join(", ", titles) + ", Леонардо да Вінчі, Ван Гог, Айвазовський, Куїнджі, Хокусай, Вермеєр, Мікеланджело.";
        }

        void OnRecognized(IList<string> alternatives)
        {
            if (!IsListening) return;
            IsListening = false;
            if (G) G.SetListening(false);
            Submit(alternatives);
        }

        void OnFailed(string message)
        {
            if (!IsListening) return;
            IsListening = false;
            if (G) G.SetListening(false);
            SetStatus(idleStatus);
            if (!string.IsNullOrEmpty(message))
            {
                Debug.LogWarning("[Voice] " + message);
                if (G) G.ShowConfused(message);
            }
        }

        // ------------------------------------------------------------------ Execution

        static MuseumRegistry Registry => MuseumRegistry.Instance;

        void Execute(VoiceCommand cmd)
        {
            LastCommand = cmd;
            var g = G;
            if (!g) return;
            var reg = Registry;
            var focused = Exhibit.Current ? Exhibit.Current : g.PresentedExhibit;

            switch (cmd.intent)
            {
                case VoiceIntent.Stop:
                    g.StopAll();
                    break;
                case VoiceIntent.Greet:
                    g.Greet();
                    break;
                case VoiceIntent.Help:
                    g.Say(helpText, helpClip);
                    break;
                case VoiceIntent.Statistics:
                    if (reg) g.Say(reg.BuildStatisticsText(false),statisticsClip);
                    break;
                case VoiceIntent.Oldest:
                    if (reg && reg.Oldest) ShowExhibit(reg.FindById(reg.Oldest.id));
                    break;
                case VoiceIntent.Newest:
                    if (reg && reg.Newest) ShowExhibit(reg.FindById(reg.Newest.id));
                    break;
                case VoiceIntent.ShowExhibit:
                    ShowExhibit(reg && cmd.exhibit ? reg.FindById(cmd.exhibit.id) : null);
                    break;
                case VoiceIntent.TeleportToExhibit:
                {
                    var target = cmd.exhibit && reg ? reg.FindById(cmd.exhibit.id) : focused;
                    if (!target) { g.Say(noExhibitText, noExhibitClip); break; }
                    if (Exhibit.Current != target) ShowExhibit(target);
                    if (!UserTeleport.ToExhibit(target)) g.ShowConfused("Не вдалося перемістити вас до експоната.");
                    break;
                }
                case VoiceIntent.CurrentExhibit:
                case VoiceIntent.Repeat:
                    if (focused) g.Narrate(focused);
                    else g.Say(noExhibitText, noExhibitClip);
                    break;
                case VoiceIntent.NextExhibit:
                    ShowExhibit(Step(focused, +1));
                    break;
                case VoiceIntent.PreviousExhibit:
                    ShowExhibit(Step(focused, -1));
                    break;
                case VoiceIntent.MoreDetails:
                    var panel = ExhibitInfoPanel.Instance;
                    if (panel && panel.IsVisible && panel.moreButton) panel.moreButton.onClick.Invoke();
                    else if (focused) ShowExhibit(focused);
                    else g.Say(noExhibitText, noExhibitClip);
                    break;
                case VoiceIntent.ClosePanel:
                    if (Exhibit.Current) Exhibit.Current.Deselect();
                    else if (ExhibitInfoPanel.Instance) ExhibitInfoPanel.Instance.Hide();
                    break;
                case VoiceIntent.GoHome:
                    if (Exhibit.Current) Exhibit.Current.Deselect();
                    g.GoHome();
                    break;
                default:
                    g.ShowConfused(string.IsNullOrEmpty(cmd.phrase)
                        ? null
                        : $"Вибачте, я не зрозумів: «{cmd.phrase}». Скажіть «Допомога», щоб почути команди.");
                    break;
            }
            CommandExecuted?.Invoke(cmd);
        }

        void ShowExhibit(Exhibit exhibit)
        {
            var g = G;
            if (!exhibit)
            {
                if (g) g.ShowConfused("Такого експоната я не знайшов.");
                return;
            }
            exhibit.Select(); // відкриває інформаційну панель; гід реагує на подію вибору
            if (g && g.PresentedExhibit != exhibit) g.PresentExhibit(exhibit);
        }

        static Exhibit Step(Exhibit from, int dir)
        {
            var reg = Registry;
            if (!reg || reg.Count == 0) return null;
            int i = from ? reg.exhibits.IndexOf(from) : -1;
            if (i < 0) return reg.exhibits[dir > 0 ? 0 : reg.Count - 1];
            return reg.exhibits[(i + dir + reg.Count) % reg.Count];
        }

        void SetStatus(string s)
        {
            if (statusText) statusText.text = s;
            StatusChanged?.Invoke(s);
        }

        // ------------------------------------------------------------------ Text input (без мікрофона)

        void OpenTextInput()
        {
            _textInputOpen = true;
            _textInputOpenedFrame = Time.frameCount;
            _typed = "";
        }

        void OnGUI()
        {
            // у кадрі відкриття символ «T» ще надходить в OnGUI - не даємо йому потрапити в поле
            if (!_textInputOpen || Time.frameCount == _textInputOpenedFrame) return;
            const float w = 560f, h = 92f;
            var rect = new Rect((Screen.width - w) * 0.5f, Screen.height - h - 24f, w, h);
            GUI.Box(rect, "Голосова команда текстом (Enter — виконати, Esc — закрити)");

            var e = Event.current;
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    _textInputOpen = false;
                    if (!string.IsNullOrWhiteSpace(_typed)) Submit(_typed);
                    e.Use();
                    return;
                }
                if (e.keyCode == KeyCode.Escape)
                {
                    _textInputOpen = false;
                    e.Use();
                    return;
                }
            }
            GUI.SetNextControlName("VoiceText");
            _typed = GUI.TextField(new Rect(rect.x + 12f, rect.y + 36f, w - 24f, 32f), _typed);
            GUI.FocusControl("VoiceText");
        }
    }
}
