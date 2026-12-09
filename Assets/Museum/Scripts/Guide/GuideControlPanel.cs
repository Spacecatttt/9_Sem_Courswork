using UnityEngine;
using UnityEngine.UI;

namespace VirtualMuseum
{
    /// <summary>
    /// Пульт керування гідом (World Space UI): кнопки для демонстрації станів і анімацій помічника.
    /// </summary>
    public class GuideControlPanel : MonoBehaviour
    {
        public MuseumGuide guide;
        public Button greetButton;
        public Button talkButton;
        public AudioClip talkClip;
        public Button listenButton;
        public Button pointButton;
        public Button confusedButton;
        public Button tourButton;
        public Button homeButton;
        public Button stopButton;
        public Button voiceButton;

        [TextArea(2, 5)]
        public string talkDemoText = "Наш музей має дві зали: Залу мистецтва з живописом і скульптурою та Лицарську залу зі зброєю й обладунками.";

        int _tourIndex = -1;

        void Awake()
        {
            Bind(greetButton, () => G.Greet());
            Bind(talkButton, () => G.Say(talkDemoText, talkClip));
            Bind(listenButton, () => G.SetListening(G.State != GuideState.Listening));
            Bind(pointButton, () => G.PointAtNearest());
            Bind(confusedButton, () => G.ShowConfused());
            Bind(tourButton, NextExhibit);
            Bind(homeButton, () => G.GoHome());
            Bind(stopButton, () => G.StopAll());
            if (voiceButton)
                voiceButton.onClick.AddListener(() =>
                {
                    var voice = Voice.VoiceCommandController.Instance;
                    if (voice) voice.ToggleListening();
                });
        }

        MuseumGuide G => guide ? guide : MuseumGuide.Instance;

        void Bind(Button b, UnityEngine.Events.UnityAction action)
        {
            if (!b) return;
            b.onClick.AddListener(() =>
            {
                FeedbackAudio.Button(b.transform.position);
                if (G) action();
            });
        }

        void NextExhibit()
        {
            var reg = MuseumRegistry.Instance;
            if (!reg || reg.Count == 0) return;
            _tourIndex = (_tourIndex + 1) % reg.Count;
            reg.exhibits[_tourIndex].Select();
        }
    }
}
