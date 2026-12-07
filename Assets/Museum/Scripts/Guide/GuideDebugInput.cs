using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace VirtualMuseum
{
    /// <summary>
    /// Клавіатурні скорочення для перевірки анімацій гіда без VR-шолома (у редакторі/на ПК).
    /// 1 — привітання, 2 — розмова, 3 — слухання, 4 — вказівка, 5 — нерозуміння,
    /// 6 — наступний експонат, 7 — додому, 0 — скасувати.
    /// </summary>
    public class GuideDebugInput : MonoBehaviour
    {
        public MuseumGuide guide;
        public GuideControlPanel panel;

#if ENABLE_INPUT_SYSTEM
        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            var voice = Voice.VoiceCommandController.Instance;
            if (voice && voice.IsTextInputOpen) return;
            var g = guide ? guide : MuseumGuide.Instance;
            if (!g) return;

            if (kb.digit1Key.wasPressedThisFrame) g.Greet();
            if (kb.digit2Key.wasPressedThisFrame) g.Say(panel ? panel.talkDemoText : "Тестова репліка гіда.", panel ? panel.talkClip : null);
            if (kb.digit3Key.wasPressedThisFrame) g.SetListening(g.State != GuideState.Listening);
            if (kb.digit4Key.wasPressedThisFrame) g.PointAtNearest();
            if (kb.digit5Key.wasPressedThisFrame) g.ShowConfused();
            if (kb.digit6Key.wasPressedThisFrame && panel && panel.tourButton) panel.tourButton.onClick.Invoke();
            if (kb.digit7Key.wasPressedThisFrame) g.GoHome();
            if (kb.digit0Key.wasPressedThisFrame) g.StopAll();
        }
#endif
    }
}
