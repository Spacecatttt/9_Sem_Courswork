
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace VirtualMuseum
{
    public enum GuideState
    {
        Idle,
        Greeting,
        Moving,
        Pointing,
        Talking,
        Listening,
        Confused
    }

    [RequireComponent(typeof(NavMeshAgent))]
    public class MuseumGuide : MonoBehaviour
    {
        public static MuseumGuide Instance { get; private set; }

        static readonly int TalkingId = Animator.StringToHash("Talking");
        static readonly int ListeningId = Animator.StringToHash("Listening");
        static readonly int FlyingId = Animator.StringToHash("Flying");
        static readonly int WaveId = Animator.StringToHash("Wave");
        static readonly int PointId = Animator.StringToHash("Point");
        static readonly int ConfusedId = Animator.StringToHash("Confused");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [Header("Компоненти")]
        public Animator animator;
        public NavMeshAgent agent;
        public AudioSource voice;
        public AudioSource hoverHum;
        public GuideSpeechBubble bubble;
        public XRSimpleInteractable interactable;
        public Renderer[] lightRenderers;
        public Light lensLight;

        [Header("Звуки")]
        public AudioClip greetClip;
        public AudioClip pointClip;
        public AudioClip listenClip;
        public AudioClip helpClip;
        public AudioClip confusedClip;
        public AudioClip[] chirpClips;

        [Header("Поведінка")]
        public Transform homePoint;
        public bool greetOnStart = true;
        public float greetDelay = 1.5f;
        public bool presentOnExhibitSelected = true;

        [Tooltip("Кут, на який гід відвертається від експоната, щоб вказати на нього правою рукою")]
        public float pointYawOffset = 32f;

        public float turnSpeed = 4f;
        public float arriveTimeout = 15f;

        [Tooltip("Радіус гіда для перевірки перешкод у запасному режимі руху, м")]
        public float obstacleRadius = 0.45f;

        [Header("Репліки")]
        [TextArea(2, 6)]
        public string greetingText =
            "Вітаю у віртуальному музеї! Я — Робо-гід. Виберіть будь-який експонат променем контролера, і я про нього розповім.";

        [TextArea(2, 6)]
        public string helpText =
            "Наведіть промінь на експонат і натисніть курок, щоб дізнатися про нього більше. Ліворуч — Зала мистецтва, праворуч — Лицарська зала.";

        [TextArea(1, 3)]
        public string listeningText = "Слухаю вас…";

        [TextArea(1, 3)]
        public string confusedText = "Вибачте, я не зрозумів запит. Спробуйте сформулювати інакше.";

        [Header("Кольори індикатора")]
        public Color idleColor = new Color(0.25f, 0.8f, 1f);
        public Color talkColor = new Color(0.55f, 0.9f, 1f);
        public Color listenColor = new Color(0.3f, 1f, 0.45f);
        public Color pointColor = new Color(1f, 0.95f, 0.75f);
        public Color confusedColor = new Color(1f, 0.6f, 0.12f);
        [Header("Яскравість індикатора")]
        [Range(0f, 3f)]
        public float emissionIntensity = 0.8f;

        [Header("Освітлення лінзи")]
        [Range(0f, 3f)]
        public float lensLightIntensity = 2.2f;

        public GuideState State { get; private set; } = GuideState.Idle;
        public Exhibit PresentedExhibit { get; private set; }

        public event Action<GuideState> StateChanged;

        Coroutine _routine;
        Camera _cam;
        Vector3? _lookTarget;
        float _lookYawOffset;
        Color _lightColor;
        float _lightFlicker;
        MaterialPropertyBlock _mpb;
        bool _useAgent;

        // Контроль поточної голосової репліки
        string _activeSpeechText;
        bool _speechInProgress;

        void Awake()
        {
            Instance = this;

            if (!agent)
                agent = GetComponent<NavMeshAgent>();

            _mpb = new MaterialPropertyBlock();
            _lightColor = idleColor;
        }

        void OnEnable()
        {
            Exhibit.AnySelected += OnExhibitSelected;

            if (interactable)
            {
                interactable.selectEntered.AddListener(OnGuideSelected);
                interactable.hoverEntered.AddListener(OnGuideHovered);
            }
        }

        void OnDisable()
        {
            Exhibit.AnySelected -= OnExhibitSelected;

            if (interactable)
            {
                interactable.selectEntered.RemoveListener(OnGuideSelected);
                interactable.hoverEntered.RemoveListener(OnGuideHovered);
            }

            StopRoutine();
        }

        void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        void Start()
        {
            if (agent && agent.isActiveAndEnabled && !agent.isOnNavMesh &&
                NavMesh.SamplePosition(transform.position, out var hit, 3f, NavMesh.AllAreas))
            {
                agent.Warp(hit.position);
            }

            _useAgent = agent && agent.isActiveAndEnabled && agent.isOnNavMesh;

            if (agent)
            {
                agent.updateRotation = false;

                if (!_useAgent)
                    agent.enabled = false;
            }

            if (greetOnStart)
            {
                RunSpeech(
                    greetingText,
                    GreetRoutine(greetingText, greetDelay, greetClip)
                );
            }
        }

        // ------------------------------------------------------------------
        // Public API
        // ------------------------------------------------------------------

        public void Greet()
        {
            RunSpeech(
                greetingText,
                GreetRoutine(greetingText, 0f, greetClip)
            );
        }

        public void ShowHelp()
        {
            RunSpeech(
                helpText,
                SpeechRoutine(helpText, true, helpClip)
            );
        }

        public void Say(string text, AudioClip customClip = null)
        {
            if (string.IsNullOrEmpty(text))
                return;

            RunSpeech(
                text,
                SpeechRoutine(text, true, customClip)
            );
        }

        public void PresentExhibit(Exhibit exhibit)
        {
            if (!exhibit)
                return;

            Run(PresentRoutine(exhibit, true));
        }

        public void Narrate(Exhibit exhibit)
        {
            if (!exhibit)
                return;

            bool near = exhibit.guidePoint &&
                HorizontalDistance(transform.position, exhibit.guidePoint.position) < 1.2f;

            if (near)
            {
                var d = exhibit.data;

                string text = string.IsNullOrEmpty(d.guideNarration)
                    ? d.shortDescription
                    : d.guideNarration;

                RunSpeech(text, NarrateRoutine(exhibit));
            }
            else
            {
                PresentExhibit(exhibit);
            }
        }

        public void SetListening(bool listening)
        {
            if (listening)
            {
                StopRoutine();
                ResetAnimatorFlags();
                StopMoving();

                animator.SetBool(ListeningId, true);

                LookAtUser();
                Play(listenClip, 0.8f);

                if (bubble)
                    bubble.Show(listeningText, -1f);

                SetState(GuideState.Listening);
            }
            else if (State == GuideState.Listening)
            {
                animator.SetBool(ListeningId, false);

                if (bubble)
                    bubble.Hide();

                SetState(GuideState.Idle);
            }
        }

        public void ShowConfused(string message = null)
        {
            Run(ConfusedRoutine(
                string.IsNullOrEmpty(message) ? confusedText : message
            ));
        }

        public void GoHome()
        {
            Run(GoHomeRoutine());
        }

        public void StopAll()
        {
            StopRoutine();
            ResetAnimatorFlags();
            StopMoving();

            if (bubble)
                bubble.Hide();

            PresentedExhibit = null;
            SetState(GuideState.Idle);
        }

        public void PointAtNearest()
        {
            var reg = MuseumRegistry.Instance;

            Exhibit best = null;
            float bestD = float.MaxValue;

            if (reg)
            {
                foreach (var e in reg.exhibits)
                {
                    if (!e)
                        continue;

                    float d = Vector3.Distance(e.FocusPosition, transform.position);

                    if (d < bestD)
                    {
                        bestD = d;
                        best = e;
                    }
                }
            }

            Run(PointRoutine(
                best ? best.FocusPosition : transform.position + transform.forward * 3f,
                best
            ));
        }

        // ------------------------------------------------------------------
        // Event handlers
        // ------------------------------------------------------------------

        void OnExhibitSelected(Exhibit exhibit)
        {
            if (!presentOnExhibitSelected || State == GuideState.Listening)
                return;

            if (exhibit == PresentedExhibit && State != GuideState.Idle)
                return;

            PresentExhibit(exhibit);
        }

        void OnGuideSelected(SelectEnterEventArgs args)
        {
            FeedbackAudio.Select(transform.position);
            ShowHelp();
        }

        void OnGuideHovered(HoverEnterEventArgs args)
        {
            FeedbackAudio.Hover(transform.position);

            _lightFlicker = 1f;

            if (State == GuideState.Idle)
                LookAtUser();
        }

        // ------------------------------------------------------------------
        // Routines
        // ------------------------------------------------------------------

        IEnumerator GreetRoutine(string text, float delay, AudioClip clip)
        {
            if (delay > 0f)
                yield return new WaitForSeconds(delay);

            ResetAnimatorFlags();
            LookAtUser();

            SetState(GuideState.Greeting);
            animator.SetTrigger(WaveId);

            float clipLength = clip ? clip.length : 3f;

            PlayVoice(clip, 0.9f);

            if (bubble)
                bubble.Show(text, clipLength);

            yield return new WaitForSeconds(Mathf.Min(1.2f, clipLength * 0.4f));

            animator.SetBool(TalkingId, true);
            SetState(GuideState.Talking);

            yield return new WaitForSeconds(Mathf.Max(0.5f, clipLength - 1.2f));

            animator.SetBool(TalkingId, false);
            SetState(GuideState.Idle);

            FinishSpeech();
            _routine = null;
        }

        IEnumerator SpeechRoutine(string text, bool lookAtUser, AudioClip clip)
        {
            ResetAnimatorFlags();

            if (lookAtUser)
                LookAtUser();

            float clipLength = clip
                ? clip.length
                : Mathf.Max(2f, text.Length / 25f);

            animator.SetBool(TalkingId, true);
            SetState(GuideState.Talking);

            if (clip)
                PlayVoice(clip, 1f);

            if (bubble)
                bubble.Show(text, clipLength);

            yield return new WaitForSeconds(clipLength);

            animator.SetBool(TalkingId, false);
            SetState(GuideState.Idle);

            FinishSpeech();
            _routine = null;
        }

        IEnumerator PresentRoutine(Exhibit exhibit, bool narrate)
        {
            PresentedExhibit = exhibit;

            ResetAnimatorFlags();

            if (bubble)
                bubble.Hide();

            Vector3 target = exhibit.guidePoint
                ? exhibit.guidePoint.position
                : exhibit.FocusPosition;

            yield return MoveTo(target);

            yield return PointRoutineInner(exhibit.FocusPosition, exhibit);

            if (narrate)
                yield return NarrateRoutineInner(exhibit);

            _routine = null;
        }

        IEnumerator NarrateRoutine(Exhibit exhibit)
        {
            PresentedExhibit = exhibit;

            yield return NarrateRoutineInner(exhibit);

            _routine = null;
        }

        IEnumerator NarrateRoutineInner(Exhibit exhibit)
        {
            var d = exhibit.data;

            string text = string.IsNullOrEmpty(d.guideNarration)
                ? d.shortDescription
                : d.guideNarration;

            // Реєструємо поточну репліку, щоб повторний виклик
            // тієї самої репліки не запускав її знову.
            _activeSpeechText = text;
            _speechInProgress = true;

            LookAtUser();

            float clipLength = d.narrationClip
                ? d.narrationClip.length
                : Mathf.Max(3f, text.Length / 25f);

            animator.SetBool(TalkingId, true);
            SetState(GuideState.Talking);

            if (d.narrationClip)
                PlayVoice(d.narrationClip, 1f);

            if (bubble)
                bubble.Show(text, clipLength);

            yield return new WaitForSeconds(clipLength);

            animator.SetBool(TalkingId, false);
            SetState(GuideState.Idle);

            FinishSpeech();
        }

        IEnumerator PointRoutine(Vector3 focus, Exhibit exhibit)
        {
            yield return PointRoutineInner(focus, exhibit);

            yield return new WaitForSeconds(0.3f);

            LookAtUser();
            SetState(GuideState.Idle);

            _routine = null;
        }

        IEnumerator PointRoutineInner(Vector3 focus, Exhibit exhibit)
        {
            SetState(GuideState.Pointing);

            LookAt(focus, -pointYawOffset);

            yield return WaitForFacing(0.8f);

            animator.SetTrigger(PointId);
            Play(pointClip, 0.8f);

            if (bubble && exhibit && exhibit.data)
            {
                bubble.Show($"Погляньте: «{exhibit.data.title}».", 1.2f);
            }

            yield return new WaitForSeconds(1.9f);
        }

        IEnumerator ConfusedRoutine(string message)
        {
            ResetAnimatorFlags();
            LookAtUser();

            SetState(GuideState.Confused);
            animator.SetTrigger(ConfusedId);

            Play(confusedClip, 0.9f);

            if (bubble)
                bubble.Show(message, 2.5f);

            yield return new WaitForSeconds(2.7f);

            SetState(GuideState.Idle);
            _routine = null;
        }

        IEnumerator GoHomeRoutine()
        {
            ResetAnimatorFlags();

            PresentedExhibit = null;

            if (homePoint)
                yield return MoveTo(homePoint.position);

            LookAtUser();
            SetState(GuideState.Idle);

            _routine = null;
        }

        IEnumerator MoveTo(Vector3 destination)
        {
            SetState(GuideState.Moving);
            _lookTarget = null;

            float start = Time.time;

            if (EnsureAgent())
            {
                Vector3 floor = destination;

                if (NavMesh.SamplePosition(destination, out var hit, 3f, NavMesh.AllAreas))
                    floor = hit.position;

                agent.isStopped = false;
                agent.SetDestination(floor);

                while (Time.time - start < arriveTimeout)
                {
                    if (!agent.pathPending &&
                        agent.remainingDistance <= agent.stoppingDistance + 0.05f)
                    {
                        break;
                    }

                    yield return null;
                }

                StopMoving();
            }
            else
            {
                // Запасний режим (агент недоступний): летимо по кутах шляху NavMesh,
                // а якщо сітки немає - по прямій, але зупиняємось перед стіною.
                var waypoints = new System.Collections.Generic.List<Vector3>();
                var path = new NavMeshPath();
                if (NavMesh.SamplePosition(transform.position, out var fromHit, 3f, NavMesh.AllAreas) &&
                    NavMesh.SamplePosition(destination, out var toHit, 3f, NavMesh.AllAreas) &&
                    NavMesh.CalculatePath(fromHit.position, toHit.position, NavMesh.AllAreas, path) &&
                    path.status != NavMeshPathStatus.PathInvalid)
                {
                    for (int i = 1; i < path.corners.Length; i++) waypoints.Add(path.corners[i]);
                }
                else
                {
                    waypoints.Add(destination);
                }

                animator.SetBool(FlyingId, true);

                foreach (var wp in waypoints)
                {
                    Vector3 target = new Vector3(wp.x, transform.position.y, wp.z);

                    while (
                        Time.time - start < arriveTimeout &&
                        HorizontalDistance(transform.position, target) > 0.05f
                    )
                    {
                        Vector3 dir = target - transform.position;
                        dir.y = 0f;
                        float step = 1.3f * Time.deltaTime;

                        if (Physics.SphereCast(transform.position, obstacleRadius, dir.normalized, out var wall,
                                step + obstacleRadius, ~0, QueryTriggerInteraction.Ignore) &&
                            !wall.collider.transform.IsChildOf(transform))
                        {
                            break; // попереду перешкода - далі не летимо
                        }

                        transform.position = Vector3.MoveTowards(transform.position, target, step);

                        if (dir.sqrMagnitude > 1e-4f)
                        {
                            transform.rotation = Quaternion.Slerp(
                                transform.rotation,
                                Quaternion.LookRotation(dir),
                                Time.deltaTime * turnSpeed
                            );
                        }

                        yield return null;
                    }
                }

                animator.SetBool(FlyingId, false);
            }
        }

        /// <summary>
        /// Гарантує, що NavMeshAgent стоїть на навігаційній сітці (сітка могла завантажитися пізніше за гіда).
        /// </summary>
        bool EnsureAgent()
        {
            if (!agent) return false;
            if (_useAgent && agent.enabled && agent.isOnNavMesh) return true;

            if (!agent.enabled) agent.enabled = true;
            if (!agent.isOnNavMesh &&
                NavMesh.SamplePosition(transform.position, out var hit, 3f, NavMesh.AllAreas))
            {
                agent.Warp(hit.position);
            }

            _useAgent = agent.isOnNavMesh;
            if (_useAgent) agent.updateRotation = false;
            else agent.enabled = false;
            return _useAgent;
        }

        IEnumerator WaitForFacing(float maxTime)
        {
            float t = 0f;

            while (t < maxTime && FacingError() > 6f)
            {
                t += Time.deltaTime;
                yield return null;
            }
        }

        // ------------------------------------------------------------------
        // Update
        // ------------------------------------------------------------------

        void Update()
        {
            bool moving = false;

            if (_useAgent && agent.enabled)
            {
                moving = agent.hasPath && agent.velocity.sqrMagnitude > 0.02f;

                animator.SetBool(
                    FlyingId,
                    moving || (agent.hasPath && agent.pathPending)
                );
            }

            if (moving)
            {
                Vector3 v = agent.velocity;
                v.y = 0f;

                if (v.sqrMagnitude > 1e-4f)
                {
                    transform.rotation = Quaternion.Slerp(
                        transform.rotation,
                        Quaternion.LookRotation(v.normalized),
                        Time.deltaTime * turnSpeed
                    );
                }
            }
            else if (State != GuideState.Moving)
            {
                Vector3? look = _lookTarget;

                if (!look.HasValue)
                    look = UserPosition();

                if (look.HasValue)
                {
                    Vector3 dir = look.Value - transform.position;
                    dir.y = 0f;

                    if (dir.sqrMagnitude > 1e-3f)
                    {
                        Quaternion q =
                            Quaternion.LookRotation(dir.normalized) *
                            Quaternion.Euler(0f, _lookYawOffset, 0f);

                        transform.rotation = Quaternion.Slerp(
                            transform.rotation,
                            q,
                            Time.deltaTime * turnSpeed
                        );
                    }
                }
            }

            UpdateLight();

            if (hoverHum)
            {
                hoverHum.pitch = Mathf.Lerp(
                    hoverHum.pitch,
                    moving ? 1.25f : 1f,
                    Time.deltaTime * 2f
                );
            }
        }

        void UpdateLight()
        {
            Color target;

            switch (State)
            {
                case GuideState.Talking:
                case GuideState.Greeting:
                    target = talkColor;
                    break;

                case GuideState.Listening:
                    target = listenColor;
                    break;

                case GuideState.Pointing:
                    target = pointColor;
                    break;

                case GuideState.Confused:
                    target = confusedColor;
                    break;

                default:
                    target = idleColor;
                    break;
            }

            _lightColor = Color.Lerp(
                _lightColor,
                target,
                Time.deltaTime * 6f
            );

            _lightFlicker = Mathf.MoveTowards(
                _lightFlicker,
                0f,
                Time.deltaTime * 4f
            );

            float pulse;

            if (State == GuideState.Listening)
                pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * 6f);
            else if (State == GuideState.Confused)
                pulse = 0.7f + 0.3f * Mathf.Abs(Mathf.Sin(Time.time * 9f));
            else
                pulse = 0.85f + 0.15f * Mathf.Sin(Time.time * 2f);

            float pulseIntensity = pulse + _lightFlicker * 0.8f;

            float intensity = emissionIntensity * pulseIntensity;
            float lightIntensity = lensLightIntensity * pulseIntensity;

            lensLight.intensity = 0.35f * lightIntensity;

            if (lightRenderers != null)
            {
                foreach (var r in lightRenderers)
                {
                    if (!r)
                        continue;

                    r.GetPropertyBlock(_mpb);
                    _mpb.SetColor(EmissionColorId, _lightColor * intensity);
                    r.SetPropertyBlock(_mpb);
                }
            }

            if (lensLight)
            {
                lensLight.color = _lightColor;
                lensLight.intensity = 0.35f * intensity;
            }
        }

        // ------------------------------------------------------------------
        // Speech and coroutine control
        // ------------------------------------------------------------------

        void RunSpeech(string text, IEnumerator routine)
        {
            // Якщо вже звучить ця сама фраза — ігноруємо повторний виклик.
            if (_speechInProgress &&
                string.Equals(_activeSpeechText, text, StringComparison.Ordinal))
            {
                return;
            }

            // Інша репліка перериває попередню.
            StopRoutine();

            _activeSpeechText = text;
            _speechInProgress = true;

            _routine = StartCoroutine(routine);
        }

        void FinishSpeech()
        {
            _activeSpeechText = null;
            _speechInProgress = false;
        }

        void Run(IEnumerator routine)
        {
            StopRoutine();
            _routine = StartCoroutine(routine);
        }

        void StopRoutine()
        {
            if (_routine != null)
                StopCoroutine(_routine);

            _routine = null;

            // Зупиняємо поточний аудіозапис/ефект на AudioSource.
            if (voice)
                voice.Stop();

            FinishSpeech();
        }

        void StopMoving()
        {
            if (_useAgent && agent.enabled && agent.isOnNavMesh)
            {
                agent.isStopped = true;
                agent.ResetPath();
            }

            animator.SetBool(FlyingId, false);
        }

        void ResetAnimatorFlags()
        {
            if (!animator)
                return;

            animator.SetBool(TalkingId, false);
            animator.SetBool(ListeningId, false);

            animator.ResetTrigger(WaveId);
            animator.ResetTrigger(PointId);
            animator.ResetTrigger(ConfusedId);
        }

        void SetState(GuideState s)
        {
            if (State == s)
                return;

            State = s;
            StateChanged?.Invoke(s);
        }

        // ------------------------------------------------------------------
        // Look control
        // ------------------------------------------------------------------

        void LookAtUser()
        {
            _lookTarget = null;
            _lookYawOffset = 0f;
        }

        void LookAt(Vector3 point, float yawOffset)
        {
            _lookTarget = point;
            _lookYawOffset = yawOffset;
        }

        float FacingError()
        {
            if (!_lookTarget.HasValue)
                return 0f;

            Vector3 dir = _lookTarget.Value - transform.position;
            dir.y = 0f;

            if (dir.sqrMagnitude < 1e-3f)
                return 0f;

            Quaternion q =
                Quaternion.LookRotation(dir.normalized) *
                Quaternion.Euler(0f, _lookYawOffset, 0f);

            return Quaternion.Angle(transform.rotation, q);
        }

        Vector3? UserPosition()
        {
            if (!_cam)
                _cam = Camera.main;

            return _cam
                ? _cam.transform.position
                : (Vector3?)null;
        }

        // ------------------------------------------------------------------
        // Audio
        // ------------------------------------------------------------------

        // Голосові репліки: перед запуском зупиняємо попередній звук.
        void PlayVoice(AudioClip clip, float volume = 1f)
        {
            if (!clip || !voice)
                return;

            voice.Stop();
            voice.pitch = 1f;
            voice.PlayOneShot(clip, volume);
        }

        // Короткі звукові ефекти: залишаємо окремим методом.
        void Play(AudioClip clip, float volume, float pitch = 1f)
        {
            if (!clip || !voice)
                return;

            voice.pitch = pitch;
            voice.PlayOneShot(clip, volume);
        }

        static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;

            return Vector3.Distance(a, b);
        }
    }
}
