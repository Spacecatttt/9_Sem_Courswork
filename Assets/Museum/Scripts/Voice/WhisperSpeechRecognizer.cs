using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Whisper;
using Whisper.Utils;

namespace VirtualMuseum.Voice
{
    /// <summary>Інтерфейс розпізнавача мовлення (одна фраза за сеанс).</summary>
    public interface ISpeechRecognizer : IDisposable
    {
        bool IsAvailable { get; }
        bool IsListening { get; }
        /// <summary>Причина недоступності (для користувача), якщо IsAvailable == false.</summary>
        string UnavailableReason { get; }

        /// <summary>Остаточний результат: варіанти фрази від найімовірнішого.</summary>
        event Action<IList<string>> Recognized;
        /// <summary>Проміжний стан («говоріть», «розпізнаю…»).</summary>
        event Action<string> Progress;
        /// <summary>Помилка або тиша; текст для користувача.</summary>
        event Action<string> Failed;

        void StartListening();
        void StopListening();
        void Cancel();
    }

    /// <summary>
    /// Офлайн-розпізнавання української мови моделлю Whisper (пакет whisper.unity, whisper.cpp).
    /// Запис мікрофона з автоматичною зупинкою після паузи (VAD), потім транскрипція фрази.
    /// Модель лежить у StreamingAssets/Whisper (меню Virtual Museum → Download Whisper Model).
    /// </summary>
    public sealed class WhisperSpeechRecognizer : ISpeechRecognizer
    {
        readonly WhisperManager _whisper;
        readonly MicrophoneRecord _mic;
        bool _listening;
        bool _heardSpeech;
        int _session;

        public WhisperSpeechRecognizer(WhisperManager whisper, MicrophoneRecord mic)
        {
            _whisper = whisper;
            _mic = mic;
            _mic.OnVadChanged += OnVadChanged;
            _mic.OnRecordStop += OnRecordStop;
        }

        public static string ModelFullPath(WhisperManager whisper) =>
            whisper.IsModelPathInStreamingAssets
                ? Path.Combine(Application.streamingAssetsPath, whisper.ModelPath)
                : whisper.ModelPath;

        public bool IsAvailable => UnavailableReason == null;

        public string UnavailableReason
        {
            get
            {
                if (Microphone.devices.Length == 0) return "Мікрофон не знайдено.";
                if (!_whisper.IsLoaded && !_whisper.IsLoading)
                    return File.Exists(ModelFullPath(_whisper))
                        ? "Не вдалося завантажити модель розпізнавання мовлення."
                        : "Модель розпізнавання мовлення не встановлено (меню Virtual Museum → Download Whisper Model).";
                return null;
            }
        }

        public bool IsListening => _listening;

        public event Action<IList<string>> Recognized;
        public event Action<string> Progress;
        public event Action<string> Failed;

        public void StartListening()
        {
            if (_listening) return;
            _listening = true;
            _heardSpeech = false;
            _session++;
            _mic.StartRecord();
            Progress?.Invoke(_whisper.IsLoading ? "Модель ще завантажується… говоріть" : "Говоріть…");
        }

        /// <summary>Завершити запис достроково та розпізнати сказане.</summary>
        public void StopListening()
        {
            if (_listening && _mic.IsRecording) _mic.StopRecord();
        }

        public void Cancel()
        {
            _listening = false;
            _session++;
            if (_mic && _mic.IsRecording) _mic.StopRecord();
        }

        public void Dispose()
        {
            Cancel();
            if (_mic)
            {
                _mic.OnVadChanged -= OnVadChanged;
                _mic.OnRecordStop -= OnRecordStop;
            }
        }

        void OnVadChanged(bool speech)
        {
            if (!_listening || !speech) return;
            _heardSpeech = true;
            Progress?.Invoke("Слухаю…");
        }

        async void OnRecordStop(AudioChunk audio)
        {
            if (!_listening) return;
            int session = _session;
            if (!_heardSpeech || audio.Data == null || audio.Length < 0.3f)
            {
                _listening = false;
                Failed?.Invoke("Я нічого не почув. Спробуйте ще раз.");
                return;
            }

            Progress?.Invoke("Розпізнаю…");
            WhisperResult result = null;
            try
            {
                result = await _whisper.GetTextAsync(audio.Data, audio.Frequency, audio.Channels);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            if (session != _session) return; // скасовано, поки йшло розпізнавання
            _listening = false;

            string text = result?.Result?.Trim();
            if (string.IsNullOrEmpty(text) || IsHallucination(text, _whisper.initialPrompt))
            {
                Failed?.Invoke(result == null ? "Помилка розпізнавання мовлення." : "Я нічого не почув. Спробуйте ще раз.");
                return;
            }
            Recognized?.Invoke(new[] { text });
        }

        /// <summary>
        /// Типові «галюцинації» Whisper на тиші або шумі, зокрема дослівне повторення підказки (initialPrompt).
        /// </summary>
        public static bool IsHallucination(string text, string prompt)
        {
            string t = VoiceCommandParser.Normalize(text);
            string p = VoiceCommandParser.Normalize(prompt);
            return t.Length == 0 ||
                   (p.Length > 0 && t.Length >= 12 && p.Contains(t)) ||
                   t.StartsWith("дякую за перегляд") ||
                   t.StartsWith("субтитр") ||
                   t.Contains("продовження слідує") ||
                   t.Contains("підписуйтесь");
        }
    }
}
