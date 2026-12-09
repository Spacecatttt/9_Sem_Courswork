using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using VirtualMuseum.Voice;

namespace VirtualMuseum.EditorTests
{
    /// <summary>
    /// Перевірка розбору голосових команд на реальних даних експонатів (без Play Mode і мікрофона).
    /// Запуск: меню Virtual Museum → Test Voice Command Parser,
    /// або batch -executeMethod VirtualMuseum.EditorTests.VoiceCommandParserTest.RunBatch
    /// </summary>
    public static class VoiceCommandParserTest
    {
        static readonly (string phrase, VoiceIntent intent, string exhibit)[] Cases =
        {
            // експонати (у різних відмінках, як їх видає Whisper)
            ("Покажи Мону Лізу.", VoiceIntent.ShowExhibit, "mona_lisa"),
            ("Розкажи про Джоконду", VoiceIntent.ShowExhibit, "mona_lisa"),
            ("Де Зоряна ніч?", VoiceIntent.ShowExhibit, "starry_night"),
            ("Покажи зоряну ніч ван Гога", VoiceIntent.ShowExhibit, "starry_night"),
            ("Розкажи про Дев’ятий вал", VoiceIntent.ShowExhibit, "ninth_wave"),
            ("Айвазовський", VoiceIntent.ShowExhibit, "ninth_wave"),
            ("Хочу побачити Велику хвилю", VoiceIntent.ShowExhibit, "great_wave"),
            ("Дівчина з перловою сережкою", VoiceIntent.ShowExhibit, "pearl_earring"),
            ("Покажи місячну ніч на Дніпрі", VoiceIntent.ShowExhibit, "moonlit_dnieper"),
            ("Куінджі", VoiceIntent.ShowExhibit, "moonlit_dnieper"),
            ("Покажи голову Давида", VoiceIntent.ShowExhibit, "david_head"),
            ("Розкажи про скульптуру", VoiceIntent.ShowExhibit, "david_head"),
            ("Покажи лицарський меч", VoiceIntent.ShowExhibit, "knight_sword"),
            ("Що це за меча?", VoiceIntent.ShowExhibit, "knight_sword"),
            ("Де спис?", VoiceIntent.ShowExhibit, "knight_spear"),
            ("Розкажи про щит", VoiceIntent.ShowExhibit, "knight_shield"),
            ("Покажи обладунок", VoiceIntent.ShowExhibit, "knight_armor"),
            // переміщення користувача
            ("Перейди до Мони Лізи", VoiceIntent.TeleportToExhibit, "mona_lisa"),
            ("Перемісти мене до меча", VoiceIntent.TeleportToExhibit, "knight_sword"),
            ("Веди мене до Зоряної ночі", VoiceIntent.TeleportToExhibit, "starry_night"),
            ("Телепортуй до обладунку", VoiceIntent.TeleportToExhibit, "knight_armor"),
            ("Хочу підійти ближче", VoiceIntent.TeleportToExhibit, null),
            // навігація
            ("Далі.", VoiceIntent.NextExhibit, null),
            ("Наступний експонат", VoiceIntent.NextExhibit, null),
            ("Попередній", VoiceIntent.PreviousExhibit, null),
            ("Назад", VoiceIntent.PreviousExhibit, null),
            ("Повернись додому", VoiceIntent.GoHome, null),
            ("Лети на місце", VoiceIntent.GoHome, null),
            // керування гідом і панеллю
            ("Стоп!", VoiceIntent.Stop, null),
            ("Зупинись, будь ласка", VoiceIntent.Stop, null),
            ("Привіт!", VoiceIntent.Greet, null),
            ("Добрий день", VoiceIntent.Greet, null),
            ("Допомога", VoiceIntent.Help, null),
            ("Що ти вмієш?", VoiceIntent.Help, null),
            ("Що це?", VoiceIntent.CurrentExhibit, null),
            ("Розкажи", VoiceIntent.CurrentExhibit, null),
            ("Повтори, будь ласка", VoiceIntent.Repeat, null),
            ("Ще раз", VoiceIntent.Repeat, null),
            ("Детальніше", VoiceIntent.MoreDetails, null),
            ("Закрий панель", VoiceIntent.ClosePanel, null),
            // статистика
            ("Скільки експонатів у музеї?", VoiceIntent.Statistics, null),
            ("Скільки скульптур?", VoiceIntent.Statistics, null),
            ("Покажи найдавніший експонат", VoiceIntent.Oldest, null),
            ("Який експонат наймолодший?", VoiceIntent.Newest, null),
            // нерозпізнане
            ("Цікавало б дізнатися", VoiceIntent.None, null),
            ("Валізу забув", VoiceIntent.None, null),
        };

        [MenuItem("Virtual Museum/Test Voice Command Parser", priority = 31)]
        public static void RunMenu()
        {
            int fails = Run(out string report);
            Debug.Log(report);
            EditorUtility.DisplayDialog("Voice Command Parser", fails == 0 ? "Усі перевірки пройдено." : $"Невдалих перевірок: {fails}\nДеталі — у Console.", "OK");
        }

        public static void RunBatch()
        {
            int fails = Run(out string report);
            Debug.Log(report);
            EditorApplication.Exit(fails == 0 ? 0 : 1);
        }

        static int Run(out string report)
        {
            var data = AssetDatabase.FindAssets("t:ExhibitData")
                .Select(g => AssetDatabase.LoadAssetAtPath<ExhibitData>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(d => d)
                .ToList();
            var sb = new StringBuilder($"[VoiceParserTest] Експонатів: {data.Count}\n");
            int fails = 0;
            foreach (var (phrase, intent, exhibit) in Cases)
            {
                var cmd = VoiceCommandParser.Parse(phrase, data);
                string got = cmd.exhibit ? cmd.exhibit.id : null;
                bool ok = cmd.intent == intent && got == exhibit;
                if (!ok) fails++;
                sb.AppendLine($"{(ok ? "PASS" : "FAIL")}  «{phrase}» → {cmd}" + (ok ? "" : $"   (очікувалось {intent} {exhibit})"));
            }
            // вибір найкращого з кількох варіантів розпізнавання
            var best = VoiceCommandParser.ParseBest(new List<string> { "бла бла", "покажи щит" }, data);
            bool bestOk = best.intent == VoiceIntent.ShowExhibit && best.exhibit && best.exhibit.id == "knight_shield";
            if (!bestOk) fails++;
            sb.AppendLine($"{(bestOk ? "PASS" : "FAIL")}  ParseBest → {best}");
            sb.AppendLine(fails == 0 ? "[VoiceParserTest] OK" : $"[VoiceParserTest] FAILED: {fails}");
            report = sb.ToString();
            return fails;
        }
    }
}
