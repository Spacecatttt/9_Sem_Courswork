using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace VirtualMuseum.EditorTools
{
    /// <summary>
    /// Завантаження моделі Whisper для офлайн-розпізнавання української мови у StreamingAssets/Whisper.
    /// Модель (~180 МБ) не зберігається в git — після клонування виконайте меню
    /// Virtual Museum → Download Whisper Model (або batch -executeMethod ...WhisperModelDownloader.DownloadBatch).
    /// </summary>
    public static class WhisperModelDownloader
    {
        public const string ModelFileName = "ggml-small-q5_1.bin";
        public const string ModelRelativePath = "Whisper/" + ModelFileName;
        const string Url = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/" + ModelFileName;

        public static string ModelFullPath => Path.Combine(Application.streamingAssetsPath, ModelRelativePath);

        [MenuItem("Virtual Museum/Download Whisper Model", priority = 20)]
        public static void DownloadMenu()
        {
            if (File.Exists(ModelFullPath) &&
                !EditorUtility.DisplayDialog("Whisper", "Модель уже завантажено:\n" + ModelFullPath + "\n\nЗавантажити заново?", "Так", "Ні"))
                return;
            bool ok = Download(true);
            EditorUtility.DisplayDialog("Whisper", ok ? "Модель завантажено:\n" + ModelFullPath : "Не вдалося завантажити модель. Деталі — у Console.", "OK");
        }

        public static void DownloadBatch()
        {
            bool ok = File.Exists(ModelFullPath) || Download(false);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Download(bool showProgress)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ModelFullPath));
            string tmp = ModelFullPath + ".part";
            try
            {
                using (var req = new UnityWebRequest(Url, UnityWebRequest.kHttpVerbGET))
                {
                    req.downloadHandler = new DownloadHandlerFile(tmp) { removeFileOnAbort = true };
                    var op = req.SendWebRequest();
                    while (!op.isDone)
                    {
                        if (showProgress && EditorUtility.DisplayCancelableProgressBar("Whisper",
                                $"Завантаження {ModelFileName}… {req.downloadedBytes / (1024 * 1024)} МБ", req.downloadProgress))
                        {
                            req.Abort();
                            Debug.LogWarning("[Whisper] Завантаження скасовано");
                            return false;
                        }
                        System.Threading.Thread.Sleep(100);
                    }
                    if (req.result != UnityWebRequest.Result.Success)
                    {
                        Debug.LogError($"[Whisper] Помилка завантаження {Url}: {req.error}");
                        return false;
                    }
                }
                if (File.Exists(ModelFullPath)) File.Delete(ModelFullPath);
                File.Move(tmp, ModelFullPath);
                AssetDatabase.Refresh();
                Debug.Log($"[Whisper] Модель збережено: {ModelFullPath} ({new FileInfo(ModelFullPath).Length / (1024 * 1024)} МБ)");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return false;
            }
            finally
            {
                if (showProgress) EditorUtility.ClearProgressBar();
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }
    }
}
