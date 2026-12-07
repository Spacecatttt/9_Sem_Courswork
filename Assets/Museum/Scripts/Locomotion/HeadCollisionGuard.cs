using Unity.XR.CoreUtils;
using UnityEngine;

namespace VirtualMuseum
{
    /// <summary>
    /// Не дає користувачу пройти головою (камерою) крізь стіни та інші статичні об'єкти.
    /// У VR (і в XR Interaction Simulator) камера рухається незалежно від колайдера XR Origin,
    /// тому при фізичному кроці або русі голови вона може «зайти» в стіну. Компонент щокадру
    /// перевіряє перетин голови з колайдерами й зсуває весь XR Origin назад по горизонталі.
    /// Додається автоматично до XR Origin під час завантаження сцени.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    [DisallowMultipleComponent]
    public class HeadCollisionGuard : MonoBehaviour
    {
        [Tooltip("Радіус «голови», м")]
        public float headRadius = 0.2f;

        [Tooltip("Шари, з якими стикається голова")]
        public LayerMask collisionMask = ~0;

        [Tooltip("Стрибок голови, більший за цей (м за кадр), вважається телепортацією і не перевіряється")]
        public float teleportThreshold = 1.0f;

        XROrigin _origin;
        Transform _head;
        SphereCollider _probe;
        Vector3 _lastHead;
        bool _hasLast;
        readonly Collider[] _overlaps = new Collider[16];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoAttach()
        {
            foreach (var origin in FindObjectsByType<XROrigin>(FindObjectsInactive.Exclude))
                if (!origin.GetComponent<HeadCollisionGuard>())
                    origin.gameObject.AddComponent<HeadCollisionGuard>();
        }

        void Awake()
        {
            _origin = GetComponent<XROrigin>();
            var probeGo = new GameObject("HeadCollisionProbe") { hideFlags = HideFlags.HideAndDontSave };
            probeGo.layer = LayerMask.NameToLayer("Ignore Raycast");
            _probe = probeGo.AddComponent<SphereCollider>();
            _probe.isTrigger = true;
            _probe.radius = headRadius;
            // тригер без Rigidbody не генерує подій - лише форма для ComputePenetration
        }

        void OnDestroy()
        {
            if (_probe) Destroy(_probe.gameObject);
        }

        void LateUpdate()
        {
            if (!_head)
            {
                if (_origin && _origin.Camera) _head = _origin.Camera.transform;
                if (!_head) return;
            }

            Vector3 head = _head.position;
            Vector3 push = Vector3.zero;

            // 1) захист від «просочування»: швидкий рух голови крізь тонку стіну за один кадр
            if (_hasLast)
            {
                Vector3 delta = head - _lastHead;
                delta.y = 0f;
                float len = delta.magnitude;
                if (len > teleportThreshold)
                {
                    _hasLast = false; // телепортація - не блокуємо
                }
                else if (len > 0.001f &&
                         Physics.SphereCast(_lastHead, headRadius * 0.5f, delta / len, out var hit, len,
                             collisionMask, QueryTriggerInteraction.Ignore) &&
                         IsBlocking(hit.collider))
                {
                    Vector3 allowed = _lastHead + delta / len * Mathf.Max(0f, hit.distance - 0.02f);
                    push += new Vector3(allowed.x - head.x, 0f, allowed.z - head.z);
                }
            }

            // 2) виштовхування з колайдерів, у які голова вже увійшла
            Vector3 probePos = head + push;
            _probe.radius = headRadius;
            _probe.transform.position = probePos;
            int count = Physics.OverlapSphereNonAlloc(probePos, headRadius, _overlaps, collisionMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var col = _overlaps[i];
                if (!IsBlocking(col)) continue;
                if (Physics.ComputePenetration(_probe, probePos, Quaternion.identity,
                        col, col.transform.position, col.transform.rotation, out var dir, out var dist))
                {
                    Vector3 p = dir * dist;
                    p.y = 0f; // лише по горизонталі - присідати/нахилятися можна
                    probePos += p;
                    push += p;
                }
            }

            if (push.sqrMagnitude > 1e-8f)
                _origin.transform.position += push;

            _lastHead = _head.position;
            _hasLast = true;
        }

        bool IsBlocking(Collider c)
        {
            if (!c || c.isTrigger || c == _probe) return false;
            if (c.transform.IsChildOf(transform)) return false;        // власні колайдери XR Origin (руки, CharacterController)
            if (c.attachedRigidbody) return false;                      // експонати, які можна взяти в руки
            if (c.GetComponentInParent<MuseumGuide>()) return false;    // робот-гід
            return true;
        }
    }
}
