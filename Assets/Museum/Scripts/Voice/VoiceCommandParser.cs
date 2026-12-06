using System.Collections.Generic;
using System.Text;

namespace VirtualMuseum.Voice
{
    public enum VoiceIntent
    {
        None,
        Stop,
        Greet,
        Help,
        Statistics,
        Oldest,
        Newest,
        ShowExhibit,
        TeleportToExhibit,
        CurrentExhibit,
        NextExhibit,
        PreviousExhibit,
        Repeat,
        MoreDetails,
        ClosePanel,
        GoHome
    }

    /// <summary>Результат розбору фрази: намір та (за потреби) експонат.</summary>
    public struct VoiceCommand
    {
        public VoiceIntent intent;
        public ExhibitData exhibit;
        public string phrase;

        public bool IsValid => intent != VoiceIntent.None;

        public override string ToString() =>
            exhibit ? $"{intent} ({exhibit.id})" : intent.ToString();
    }

    /// <summary>
    /// Розбір розпізнаного українського тексту у команду гіда.
    /// Не залежить від сцени та платформи — використовується голосовим контролером і тестами.
    /// </summary>
    public static class VoiceCommandParser
    {
        // Порядок перевірки важливий: «стоп» найсильніший, запити статистики — до пошуку експоната
        // («скільки скульптур» не повинно запускати розповідь про Давида).
        static readonly (VoiceIntent intent, string[] keys)[] PreExhibit =
        {
            (VoiceIntent.Stop, new[] { "стоп", "стій", "зупинись", "зупинися", "зупини", "припини", "досить", "скасуй", "скасувати", "замовкни", "тихо", "відміна" }),
            (VoiceIntent.Statistics, new[] { "статистик", "скільки", "кількість" }),
            (VoiceIntent.Oldest, new[] { "найдавніш", "найстаріш", "найдревніш" }),
            (VoiceIntent.Newest, new[] { "наймолодш", "найновіш", "найсучасніш", "найпізніш" }),
            (VoiceIntent.Help, new[] { "допомог", "допоможи", "що ти вмієш", "що вмієш", "які команди", "команди", "як користуватися", "підказк" }),
        };

        // «Перейди до меча» — переміщення користувача; без назви — до вибраного експоната
        static readonly string[] TeleportKeys =
        {
            "перейди", "перейти", "переміс", "переміщ", "телепорт", "веди мене", "відведи мене", "проведи мене",
            "хочу підійти", "підійти до", "хочу ближче", "ближче до"
        };

        static readonly (VoiceIntent intent, string[] keys)[] PostExhibit =
        {
            (VoiceIntent.NextExhibit, new[] { "наступн", "далі", "екскурс", "продовж" }),
            (VoiceIntent.GoHome, new[] { "додому", "до дому", "повернись", "повернися", "на місце", "на базу", "у лобі", "в лобі", "до входу" }),
            (VoiceIntent.PreviousExhibit, new[] { "попередн", "назад" }),
            (VoiceIntent.Repeat, new[] { "повтор", "ще раз" }),
            (VoiceIntent.MoreDetails, new[] { "детальн", "докладн", "подробиц", "більше" }),
            (VoiceIntent.ClosePanel, new[] { "закрий", "закрити", "сховай", "прибери" }),
            (VoiceIntent.CurrentExhibit, new[] { "що це", "що тут", "про це", "про цей", "про цю", "цей експонат", "розкажи", "розповідай", "опиши" }),
            (VoiceIntent.Greet, new[] { "привіт", "вітаю", "добрий день", "доброго дня", "добрий вечір", "добридень", "здрастуй", "здоров" }),
        };

        /// <summary>Розібрати одну фразу.</summary>
        public static VoiceCommand Parse(string phrase, IEnumerable<ExhibitData> exhibits)
        {
            var cmd = new VoiceCommand { phrase = phrase };
            string text = Normalize(phrase);
            if (text.Length == 0) return cmd;

            foreach (var (intent, keys) in PreExhibit)
                if (ContainsAny(text, keys)) { cmd.intent = intent; return cmd; }

            var exhibit = FindExhibit(text, exhibits);
            if (ContainsAny(text, TeleportKeys))
            {
                cmd.intent = VoiceIntent.TeleportToExhibit;
                cmd.exhibit = exhibit; // null — поточний експонат
                return cmd;
            }
            if (exhibit)
            {
                cmd.intent = VoiceIntent.ShowExhibit;
                cmd.exhibit = exhibit;
                return cmd;
            }

            foreach (var (intent, keys) in PostExhibit)
                if (ContainsAny(text, keys)) { cmd.intent = intent; return cmd; }

            return cmd;
        }

        /// <summary>Розібрати кілька варіантів розпізнавання (від найімовірнішого) і взяти перший зрозумілий.</summary>
        public static VoiceCommand ParseBest(IList<string> alternatives, IEnumerable<ExhibitData> exhibits)
        {
            var list = exhibits as ICollection<ExhibitData> ?? new List<ExhibitData>(exhibits);
            var first = new VoiceCommand { phrase = alternatives != null && alternatives.Count > 0 ? alternatives[0] : "" };
            if (alternatives == null) return first;
            foreach (var alt in alternatives)
            {
                var cmd = Parse(alt, list);
                if (cmd.IsValid) return cmd;
            }
            return first;
        }

        /// <summary>Експонат, чия назва/автор/ключове слово найдовше збігається з фразою.</summary>
        public static ExhibitData FindExhibit(string normalizedText, IEnumerable<ExhibitData> exhibits)
        {
            if (exhibits == null) return null;
            ExhibitData best = null;
            int bestLen = 0;
            foreach (var d in exhibits)
            {
                if (!d) continue;
                int len = Max(MatchLength(normalizedText, d.title), MatchLength(normalizedText, d.author));
                if (d.keywords != null)
                    foreach (var k in d.keywords)
                        len = Max(len, MatchLength(normalizedText, k));
                if (len > bestLen)
                {
                    bestLen = len;
                    best = d;
                }
            }
            return best;
        }

        static int Max(int a, int b) => a > b ? a : b;

        /// <summary>
        /// Довжина збігу назви/ключового слова з фразою (0 — немає). Порівняння послівне з урахуванням
        /// українських закінчень: «мону лізу» ≈ «мона ліза», «мечем» ≈ «меч», «зоряну ніч» ≈ «зоряна ніч».
        /// </summary>
        static int MatchLength(string text, string candidate)
        {
            if (string.IsNullOrEmpty(candidate)) return 0;
            string c = Normalize(candidate);
            if (c.Length < 3) return 0;
            var tw = text.Split(' ');
            var cw = c.Split(' ');
            for (int i = 0; i + cw.Length <= tw.Length; i++)
            {
                bool all = true;
                for (int j = 0; j < cw.Length && all; j++)
                    all = WordMatches(tw[i + j], cw[j]);
                if (all) return c.Length;
            }
            return 0;
        }

        static bool WordMatches(string word, string key)
        {
            if (word == key) return true;
            if (word.StartsWith(key, System.StringComparison.Ordinal))
                return word.Length - key.Length <= (key.Length > 3 ? 3 : 2); // «меч» → «мечем», але не «вал» → «валізу», «лицар» → «лицарський»
            if (key.Length < 4 || word.Length < 4 || System.Math.Abs(word.Length - key.Length) > 2) return false;
            int common = 0;
            while (common < word.Length && common < key.Length && word[common] == key[common]) common++;
            return common >= key.Length - 2 && common >= 3; // різні закінчення: «ліза»/«лізу», «голова»/«голову»
        }

        static bool ContainsAny(string text, string[] keys)
        {
            foreach (var k in keys)
                if (ContainsWordPrefix(text, k)) return true;
            return false;
        }

        /// <summary>
        /// Пошук ключа, що починається з початку слова. Короткі ключі (≤ 3 символи) мають збігатися зі словом повністю,
        /// щоб «hi» не спрацьовувало всередині інших слів, а «вал» — у «цікавало».
        /// </summary>
        static bool ContainsWordPrefix(string text, string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            int idx = 0;
            while ((idx = text.IndexOf(key, idx, System.StringComparison.Ordinal)) >= 0)
            {
                bool startOk = idx == 0 || text[idx - 1] == ' ';
                int end = idx + key.Length;
                bool endOk = key.Length > 3 || end == text.Length || text[end] == ' ';
                if (startOk && endOk) return true;
                idx++;
            }
            return false;
        }

        /// <summary>Нижній регістр, уніфіковані апострофи, без пунктуації, одинарні пробіли.</summary>
        public static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            bool space = true;
            foreach (char ch in s.ToLowerInvariant())
            {
                char c = ch;
                if (c == '’' || c == 'ʼ' || c == '`' || c == '´' || c == '‘') c = '\'';
                if (c == 'ё') c = 'е';
                if (char.IsLetterOrDigit(c) || c == '\'')
                {
                    sb.Append(c);
                    space = false;
                }
                else if (!space)
                {
                    sb.Append(' ');
                    space = true;
                }
            }
            return sb.ToString().TrimEnd();
        }
    }
}
