using System;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

namespace VirtualMuseum
{
    /// <summary>
    /// Переміщення користувача до експоната: у точку огляду (Exhibit.viewPoint) обличчям до експоната.
    /// Використовує TeleportationProvider з XR Interaction Toolkit (з усіма ефектами телепорту),
    /// а якщо його немає — переносить XR Origin напряму.
    /// </summary>
    public static class UserTeleport
    {
        /// <summary>Викликається після запиту на переміщення (для оновлення UI).</summary>
        public static event Action<Exhibit> Teleported;

        static TeleportationProvider _provider;
        static XROrigin _origin;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Teleported = null;
            _provider = null;
            _origin = null;
        }

        /// <summary>Чи можна перейти до експоната (є точка огляду).</summary>
        public static bool CanTeleportTo(Exhibit exhibit) => exhibit && exhibit.viewPoint;

        public static bool ToExhibit(Exhibit exhibit)
        {
            if (!CanTeleportTo(exhibit)) return false;

            Vector3 pos = exhibit.viewPoint.position;
            Vector3 look = exhibit.FocusPosition - pos;
            look.y = 0f;
            Quaternion rot = look.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(look.normalized, Vector3.up) : exhibit.viewPoint.rotation;

            if (!_provider) _provider = UnityEngine.Object.FindAnyObjectByType<TeleportationProvider>();
            bool queued = _provider && _provider.isActiveAndEnabled && _provider.QueueTeleportRequest(new TeleportRequest
            {
                destinationPosition = pos,
                destinationRotation = rot,
                matchOrientation = MatchOrientation.TargetUpAndForward,
                requestTime = Time.time
            });

            if (!queued && !MoveOriginDirectly(pos, rot)) return false;

            FeedbackAudio.ReturnHome(pos);
            Teleported?.Invoke(exhibit);
            return true;
        }

        static bool MoveOriginDirectly(Vector3 pos, Quaternion rot)
        {
            if (!_origin) _origin = UnityEngine.Object.FindAnyObjectByType<XROrigin>();
            if (!_origin || !_origin.Camera) return false;
            _origin.MatchOriginUpCameraForward(Vector3.up, rot * Vector3.forward);
            Vector3 cam = _origin.Camera.transform.position;
            Vector3 offset = pos - new Vector3(cam.x, _origin.transform.position.y, cam.z);
            _origin.transform.position += offset;
            return true;
        }
    }
}
