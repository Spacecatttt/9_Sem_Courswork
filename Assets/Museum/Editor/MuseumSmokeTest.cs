using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using VirtualMuseum.EditorTools;

namespace VirtualMuseum.EditorTests
{
    /// <summary>
    /// Автоматична перевірка сцени у Play Mode без VR-шолома:
    /// гід вітається, вибір експоната відкриває панель, гід летить до експоната (NavMesh),
    /// вказує на нього та розповідає; перевіряються стани Animator і реакція на «нерозпізнаний запит».
    /// Запуск: меню Virtual Museum → Run Smoke Test, або batch -executeMethod VirtualMuseum.EditorTests.MuseumSmokeTest.RunBatch
    /// </summary>
    [InitializeOnLoad]
    public static class MuseumSmokeTest
    {
        const string ActiveKey = "VM_SmokeTest_Active";
        const string BatchKey = "VM_SmokeTest_Batch";

        static float _t0 = -1f;
        static int _step;
        static readonly List<string> Log = new List<string>();
        static int _fails;
        static Exhibit _target;
        static float _stepStart;
        static System.Threading.Tasks.Task<Whisper.WhisperResult> _whisperTask;
        static float _whisperStart, _whisperTime = -1f;

        static MuseumSmokeTest()
        {
            if (SessionState.GetBool(ActiveKey, false))
                EditorApplication.update += Tick;
        }

        [MenuItem("Virtual Museum/Run Smoke Test (Play Mode)", priority = 30)]
        public static void RunMenu() => Start(false);

        public static void RunBatch() => Start(true);

        static void Start(bool batch)
        {
            EditorSceneManager.OpenScene(MuseumSceneBuilder.ScenePath, OpenSceneMode.Single);
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetBool(BatchKey, batch);
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }

        static void Check(bool ok, string what)
        {
            Log.Add((ok ? "PASS  " : "FAIL  ") + what);
            if (!ok) _fails++;
        }

        static string AnimState(MuseumGuide g)
        {
            var info = g.animator.GetCurrentAnimatorStateInfo(0);
            foreach (var n in new[] { "Idle", "Talk", "Listen", "Wave", "Point", "Confused", "Fly" })
                if (info.IsName(n)) return n;
            return "?";
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            if (_t0 < 0f)
            {
                _t0 = Time.time;
                _stepStart = 0f;
            }
            // ігровий час (WaitForSeconds у гіді теж залежить від нього)
            float t = Time.time - _t0;
            var guide = MuseumGuide.Instance;
            var reg = MuseumRegistry.Instance;
            var panel = ExhibitInfoPanel.Instance;

            if (_whisperTask != null && _whisperTask.IsCompleted && _whisperTime < 0f) _whisperTime = t - _whisperStart;

            switch (_step)
            {
                case 0 when t > 0.5f:
                    Check(reg && reg.Count >= 5, $"Реєстр містить ≥5 експонатів (={reg?.Count})");
                    Check(guide != null, "Гід присутній у сцені");
                    Check(panel != null, "Інформаційна панель присутня");
                    Check(Camera.main != null, "Головна камера (XR Origin) знайдена");
                    if (guide) Check(guide.agent && guide.agent.enabled && guide.agent.isOnNavMesh, "NavMeshAgent гіда стоїть на навігаційній сітці");
                    var ctrl = guide ? guide.animator.runtimeAnimatorController : null;
                    Check(ctrl && ctrl.animationClips.Length >= 3, $"Animator містить ≥3 анімацій (={ctrl?.animationClips.Length})");
                    if (reg)
                    {
                        foreach (var e in reg.exhibits)
                            Check(e.data && e.interactable && e.highlight && e.guidePoint && e.infoPanelAnchor, $"Експонат налаштовано: {e.data?.title}");
                        Log.Add("INFO  Статистика:\n" + reg.BuildStatisticsText(false));
                    }
                    Next(t);
                    break;

                case 1 when t > 2.6f:
                    Check(guide.State == GuideState.Greeting && AnimState(guide) == "Wave", $"Гід вітається помахом руки (стан={guide.State}, анімація={AnimState(guide)})");
                    _target = reg.FindByQuery("меч");
                    Check(_target != null, "Пошук експоната за ключовим словом «меч»");
                    _target.Select();
                    Next(t);
                    break;

                case 2 when t - _stepStart > 1.0f:
                    Check(panel.IsVisible && panel.Current == _target, "Після вибору відкривається інформаційна панель");
                    Check(guide.State == GuideState.Moving, $"Гід летить до експоната (стан={guide.State}, анімація={AnimState(guide)})");
                    Next(t);
                    break;

                case 3:
                {
                    float d = Flat(guide.transform.position - _target.guidePoint.position);
                    if (guide.State == GuideState.Pointing || guide.State == GuideState.Talking || t - _stepStart > 25f)
                    {
                        Check(d < 0.6f, $"Гід долетів до експоната (відстань {d:0.00} м за {t - _stepStart:0.0} с)");
                        Check(guide.State == GuideState.Pointing || guide.State == GuideState.Talking, $"Гід вказує/розповідає (стан={guide.State})");
                        Next(t);
                    }
                    break;
                }

                case 4 when t - _stepStart > 3.5f:
                    Check(guide.State == GuideState.Talking, $"Гід розповідає про експонат (стан={guide.State}, анімація={AnimState(guide)})");
                    Check(guide.bubble && guide.bubble.text.text.Length > 20, "Репліка гіда відображається");
                    SnapShot("smoke_presenting", guide.transform.position + guide.transform.forward * 2.2f + Vector3.up * 0.2f, guide.transform.position);
                    guide.ShowConfused();
                    Next(t);
                    break;

                case 5 when t - _stepStart > 0.6f:
                    Check(guide.State == GuideState.Confused && AnimState(guide) == "Confused", $"Реакція на нерозпізнаний запит (стан={guide.State}, анімація={AnimState(guide)})");
                    guide.SetListening(true);
                    Next(t);
                    break;

                case 6 when t - _stepStart > 0.8f:
                    Check(guide.State == GuideState.Listening && AnimState(guide) == "Listen", $"Режим слухання (стан={guide.State}, анімація={AnimState(guide)})");
                    guide.StopAll();
                    _target.Deselect();
                    Next(t);
                    break;

                case 7 when t - _stepStart > 0.8f:
                    Check(!panel.IsVisible, "Панель закривається після скасування вибору");
                    Check(guide.State == GuideState.Idle, $"Скасування дії повертає гіда в Idle (стан={guide.State})");
                    // перевіряємо досяжність усіх експонатів для гіда
                    foreach (var e in reg.exhibits)
                    {
                        var path = new NavMeshPath();
                        NavMesh.SamplePosition(e.guidePoint.position, out var hit, 3f, NavMesh.AllAreas);
                        bool ok = guide.agent.CalculatePath(hit.position, path) && path.status == NavMeshPathStatus.PathComplete;
                        Check(ok, $"Шлях гіда до «{e.data.title}» існує");
                    }
                    Next(t);
                    break;

                // ---------------- голосові команди (Whisper + парсер)
                case 8:
                {
                    var voice = Voice.VoiceCommandController.Instance;
                    if (!voice)
                    {
                        Check(false, "VoiceCommandController присутній у сцені");
                        Finish();
                        break;
                    }
                    if (voice.whisper.IsLoading && t - _stepStart < 20f) break; // чекаємо на модель
                    Check(voice.whisper && voice.microphone, "Голосовий контролер має WhisperManager і MicrophoneRecord");
                    Check(voice.whisper.language == "uk", $"Мова розпізнавання — українська (={voice.whisper.language})");
                    bool modelFile = File.Exists(Voice.WhisperSpeechRecognizer.ModelFullPath(voice.whisper));
                    if (modelFile)
                    {
                        Check(voice.whisper.IsLoaded, $"Модель Whisper завантажено ({voice.whisper.ModelPath})");
                        // прогін моделі на 1.5 с тиші: перевіряє, що нативна бібліотека й модель працюють
                        if (voice.whisper.IsLoaded)
                        {
                            _whisperStart = t;
                            _whisperTask = voice.whisper.GetTextAsync(new float[24000], 16000, 1);
                        }
                    }
                    else Log.Add("INFO  Модель Whisper не завантажено — розпізнавання з мікрофона пропущено");
                    voice.Submit("Покажи Мону Лізу");
                    Next(t);
                    break;
                }

                case 9 when t - _stepStart > 1.0f:
                {
                    var voice = Voice.VoiceCommandController.Instance;
                    var mona = reg.FindById("mona_lisa");
                    Check(voice.LastCommand.intent == Voice.VoiceIntent.ShowExhibit, $"«Покажи Мону Лізу» → {voice.LastCommand}");
                    Check(Exhibit.Current == mona && panel.IsVisible && panel.Current == mona, "Голосова команда відкриває панель «Мони Лізи»");
                    Check(guide.PresentedExhibit == mona && guide.State == GuideState.Moving, $"Гід летить до «Мони Лізи» (стан={guide.State})");
                    voice.Submit("Стоп!");
                    Next(t);
                    break;
                }

                case 10 when t - _stepStart > 0.5f:
                {
                    var voice = Voice.VoiceCommandController.Instance;
                    Check(guide.State == GuideState.Idle, $"«Стоп!» зупиняє гіда (стан={guide.State})");
                    voice.Submit("Наступний експонат");
                    Next(t);
                    break;
                }

                case 11 when t - _stepStart > 0.5f:
                {
                    var voice = Voice.VoiceCommandController.Instance;
                    int iMona = reg.exhibits.IndexOf(reg.FindById("mona_lisa"));
                    var expected = reg.exhibits[(iMona + 1) % reg.Count];
                    Check(Exhibit.Current == expected, $"«Наступний експонат» → «{Exhibit.Current?.data.title}»");
                    voice.Submit("Закрий панель");
                    Next(t);
                    break;
                }

                case 12 when t - _stepStart > 0.6f:
                {
                    var voice = Voice.VoiceCommandController.Instance;
                    Check(!panel.IsVisible && Exhibit.Current == null, "«Закрий панель» закриває інформаційну панель");
                    voice.Submit("Банановий суп");
                    Next(t);
                    break;
                }

                case 13 when t - _stepStart > 0.6f:
                    Check(guide.State == GuideState.Confused, $"Незрозуміла фраза → гід перепитує (стан={guide.State})");
                    // кнопка «Перейти» на панелі експоната
                    _target = reg.FindById("starry_night");
                    _target.Select();
                    Check(panel.teleportButton && panel.teleportButton.interactable, "На панелі є активна кнопка «Перейти»");
                    if (panel.teleportButton) panel.teleportButton.onClick.Invoke();
                    Next(t);
                    break;

                case 14 when t - _stepStart > 0.8f:
                {
                    var cam = Camera.main.transform;
                    float d = Flat(cam.position - _target.viewPoint.position);
                    Vector3 toExhibit = _target.FocusPosition - cam.position;
                    toExhibit.y = 0f;
                    var fwd = cam.forward;
                    fwd.y = 0f;
                    float angle = Vector3.Angle(fwd, toExhibit);
                    Check(d < 0.3f, $"Кнопка «Перейти» переміщує користувача до точки огляду (відстань {d:0.00} м)");
                    Check(angle < 15f, $"Після переміщення користувач дивиться на експонат (кут {angle:0} °)");
                    Check(panel.IsVisible && Flat(panel.transform.position - cam.position) < 2f, "Панель лишається перед користувачем після переміщення");
                    SnapShot("smoke_teleport", cam.position, _target.FocusPosition);
                    SnapShot("smoke_teleport_panel", cam.position, panel.transform.position);
                    _target.Deselect();
                    Voice.VoiceCommandController.Instance.Submit("Перейди до щита");
                    Next(t);
                    break;
                }

                case 15 when t - _stepStart > 0.8f:
                {
                    var shield = reg.FindById("knight_shield");
                    float d = Flat(Camera.main.transform.position - shield.viewPoint.position);
                    Check(Exhibit.Current == shield && d < 0.3f, $"«Перейди до щита» → користувач біля щита (відстань {d:0.00} м)");
                    Next(t);
                    break;
                }

                case 16:
                    if (_whisperTask != null && !_whisperTask.IsCompleted && t - _stepStart < 30f) break;
                    if (_whisperTask != null)
                    {
                        bool done = _whisperTask.IsCompleted && !_whisperTask.IsFaulted && _whisperTask.Result != null;
                        string heard = done ? _whisperTask.Result.Result?.Trim() : null;
                        Check(done, $"Whisper обробляє 1,5 с аудіо за {_whisperTime:0.0} с (сирий результат на тиші: «{heard}»)");
                        if (done)
                        {
                            var voice = Voice.VoiceCommandController.Instance;
                            Check(string.IsNullOrEmpty(heard) || Voice.WhisperSpeechRecognizer.IsHallucination(heard, voice.whisper.initialPrompt),
                                "Результат на тиші відфільтровано як галюцинацію");
                        }
                    }
                    Finish();
                    break;
            }

            if (t > 140f && _step < 17)
            {
                Check(false, $"Тайм-аут на кроці {_step}");
                Finish();
            }
        }

        static void Next(float t)
        {
            _step++;
            _stepStart = t;
        }

        static float Flat(Vector3 v)
        {
            v.y = 0f;
            return v.magnitude;
        }

        static void SnapShot(string name, Vector3 pos, Vector3 look)
        {
            var go = new GameObject("SmokeCam");
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 60f;
            go.transform.position = pos;
            go.transform.LookAt(look);
            var tex = MuseumPreviewRenderer.Render(cam, 1280, 720);
            Directory.CreateDirectory(MuseumPreviewRenderer.ScreenshotDir);
            File.WriteAllBytes(Path.Combine(MuseumPreviewRenderer.ScreenshotDir, name + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Object.Destroy(go);
        }

        static void Finish()
        {
            _step = 99;
            EditorApplication.update -= Tick;
            SessionState.SetBool(ActiveKey, false);
            bool batch = SessionState.GetBool(BatchKey, false);
            string report = "[MuseumSmokeTest] Результат: " + (_fails == 0 ? "УСПІХ" : $"ПОМИЛОК: {_fails}") + "\n" + string.Join("\n", Log);
            if (_fails == 0) Debug.Log(report);
            else Debug.LogError(report);
            File.WriteAllText(Path.Combine(MuseumPreviewRenderer.ScreenshotDir, "..", "smoke_test_report.txt"), report);
            if (batch) EditorApplication.Exit(_fails == 0 ? 0 : 1);
            else EditorApplication.ExitPlaymode();
        }
    }
}
