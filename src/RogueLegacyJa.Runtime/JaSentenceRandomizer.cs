using System;
using System.Globalization;

namespace RogueLegacyJa.Runtime
{
    /// <summary>
    /// 特性「失読症」の文字の入れ替えを、日本語向けに行う。
    ///
    /// ゲーム本体の <c>TextObj.RandomizeSentence(bool)</c> は、正規表現 <c>\b[\w']*\b</c> で取り出した「単語」ごとに、
    /// 先頭と末尾を残して中の文字を入れ替える（4 文字以上の単語だけ。randomizeNumbers が false なら、
    /// 数字だけの単語は入れ替えない）。英語は単語が空白で区切られるため「読みにくいが読める」程度に崩れる。
    /// しかし日本語には空白がないため、句読点から句読点までが 1 単語になり、
    /// 「獲得ゴールドを60」の数字や「本当にRogue」の英字まで仮名と混ざって入れ替わってしまう
    /// （数字を残すというゲーム側の指定も効かなくなる）。
    ///
    /// このクラスはその代わりに呼び出され、「同じ文字種（漢字・ひらがな・カタカナ・英字など・数字）が続く範囲」を
    /// 1 単語として、原作と同じ規則で入れ替える。単語にならない文字（句読点・空白・改行・記号）は動かさない。
    /// ゲームのアセンブリは参照せず、入れ替え以外の副作用はない（乱数の状態だけが進む）。
    /// </summary>
    public static class JaSentenceRandomizer
    {
        /// <summary>原作と同じく、この文字数以上の単語だけを入れ替える（3 文字以下は先頭と末尾しかないか、1 文字しか動かせない）。</summary>
        private const int MinimumShuffledLength = 4;

        /// <summary>入れ替えに使う乱数。ゲームは 1 つのスレッドから呼ぶが、念のため lock して使う。</summary>
        private static readonly Random SharedRandom = new Random();

        /// <summary>単語を区切るための文字の種類。</summary>
        private enum CharKind
        {
            /// <summary>単語にならない文字（句読点・空白・改行・記号・サロゲート）。動かさない。</summary>
            None,

            /// <summary>漢字（々・〆を含む）。</summary>
            Kanji,

            /// <summary>ひらがな。</summary>
            Hiragana,

            /// <summary>カタカナ（半角カタカナを含む）。</summary>
            Katakana,

            /// <summary>数字（全角数字を含む）。</summary>
            Digit,

            /// <summary>上記以外の単語の文字（英字など）。</summary>
            OtherLetter,
        }

        /// <summary>
        /// 文字列の単語ごとに、先頭と末尾を残して中の文字を入れ替えた結果を返す（ゲームから呼ばれる入口）。
        /// </summary>
        /// <param name="text">入れ替える文字列。</param>
        /// <param name="randomizeNumbers">false なら数字だけの単語は入れ替えない（ゲーム本体と同じ意味）。</param>
        /// <returns>
        /// 入れ替えた文字列。何も変わらなかった場合は <paramref name="text"/> と同じインスタンスを返す
        /// （呼び出し側は、変わったときだけ文字列を設定し直す）。null なら空文字列。
        /// </returns>
        public static string Randomize(string? text, bool randomizeNumbers)
        {
            return Randomize(text, randomizeNumbers, NextSharedIndex);
        }

        /// <summary>
        /// <see cref="Randomize(string, bool)"/> の本体。乱数を差し替えられるようにしてある（単体テスト用）。
        /// </summary>
        /// <param name="text">入れ替える文字列。</param>
        /// <param name="randomizeNumbers">false なら数字だけの単語は入れ替えない。</param>
        /// <param name="nextIndex">0 以上・引数未満の整数を返す関数（Fisher–Yates の入れ替え先を選ぶ）。</param>
        internal static string Randomize(string? text, bool randomizeNumbers, Func<int, int> nextIndex)
        {
            if (nextIndex == null)
            {
                throw new ArgumentNullException(nameof(nextIndex));
            }

            if (string.IsNullOrEmpty(text))
            {
                return text ?? string.Empty;
            }

            char[] chars = text!.ToCharArray();
            int start = 0;
            while (start < chars.Length)
            {
                CharKind kind = Classify(chars[start]);
                if (kind == CharKind.None)
                {
                    start++;
                    continue;
                }

                // 同じ種類の文字が続く範囲 [start, end) を 1 単語とする
                int end = start + 1;
                while (end < chars.Length && ContinuesWord(chars, end, kind))
                {
                    end++;
                }

                bool keepNumber = kind == CharKind.Digit && !randomizeNumbers;
                if (end - start >= MinimumShuffledLength && !keepNumber && !ContainsNonSpacingMark(chars, start, end))
                {
                    ShuffleInner(chars, start + 1, end - 1, nextIndex);
                }

                start = end;
            }

            string result = new string(chars);
            return string.Equals(result, text, StringComparison.Ordinal) ? text : result;
        }

        /// <summary>
        /// 位置 <paramref name="index"/> の文字が、種類 <paramref name="kind"/> の単語の続きかどうか。
        /// </summary>
        private static bool ContinuesWord(char[] chars, int index, CharKind kind)
        {
            char c = chars[index];

            // 結合文字（濁点の結合形など）は直前の文字と切り離せないため、どの単語にも続ける
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                return true;
            }

            // 長音記号・繰り返し記号（ー・々・ゝ など）は、漢字・ひらがな・カタカナの単語に続ける
            // （「そーーっくり」の「ー」はひらがなの単語、「カーーーーラクリ」の「ー」はカタカナの単語の一部）
            if (IsJoiner(c) && (kind == CharKind.Kanji || kind == CharKind.Hiragana || kind == CharKind.Katakana))
            {
                return true;
            }

            // 英字の間のアポストロフィ（don't など）は、原作の [\w'] と同じく単語の一部とする
            if (c == '\'' && kind == CharKind.OtherLetter)
            {
                return index + 1 < chars.Length && Classify(chars[index + 1]) == CharKind.OtherLetter;
            }

            return Classify(c) == kind;
        }

        /// <summary>
        /// 文字の種類を判定する。単語になる文字は、原作の正規表現の <c>\w</c> と同じ
        /// （文字 L・結合文字 Mn・10 進数字 Nd・連結用句読点 Pc）。
        /// </summary>
        private static CharKind Classify(char c)
        {
            // サロゲートペアは途中で入れ替えると文字が壊れるため、単語として扱わない（動かさない）
            if (char.IsSurrogate(c))
            {
                return CharKind.None;
            }

            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);
            switch (category)
            {
                case UnicodeCategory.DecimalDigitNumber:
                    return CharKind.Digit;
                case UnicodeCategory.UppercaseLetter:
                case UnicodeCategory.LowercaseLetter:
                case UnicodeCategory.TitlecaseLetter:
                case UnicodeCategory.ModifierLetter:
                case UnicodeCategory.OtherLetter:
                case UnicodeCategory.NonSpacingMark:
                case UnicodeCategory.ConnectorPunctuation:
                    break;
                default:
                    return CharKind.None;
            }

            if (c >= '぀' && c <= 'ゟ')
            {
                return CharKind.Hiragana;
            }

            if ((c >= '゠' && c <= 'ヿ') || (c >= 'ㇰ' && c <= 'ㇿ') || (c >= 'ｦ' && c <= 'ﾟ'))
            {
                return CharKind.Katakana;
            }

            if ((c >= '㐀' && c <= '䶿') || (c >= '一' && c <= '鿿') || (c >= '豈' && c <= '﫿')
                || c == '々' || c == '〆')
            {
                return CharKind.Kanji;
            }

            return CharKind.OtherLetter;
        }

        /// <summary>直前の文字の単語に続ける記号（長音記号・繰り返し記号）かどうか。</summary>
        private static bool IsJoiner(char c)
        {
            switch (c)
            {
                case 'ー': // ー（長音記号）
                case 'ｰ': // ｰ（半角の長音記号）
                case '々': // 々
                case 'ゝ': // ゝ
                case 'ゞ': // ゞ
                case 'ヽ': // ヽ
                case 'ヾ': // ヾ
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>範囲 [start, end) に結合文字があるか（あれば、その単語は入れ替えない）。</summary>
        private static bool ContainsNonSpacingMark(char[] chars, int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(chars[i]) == UnicodeCategory.NonSpacingMark)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 範囲 [start, end) の文字を Fisher–Yates 法で入れ替える（単語の先頭と末尾を除いた部分に使う）。
        /// </summary>
        private static void ShuffleInner(char[] chars, int start, int end, Func<int, int> nextIndex)
        {
            for (int i = end - 1; i > start; i--)
            {
                int count = i - start + 1;
                int offset = nextIndex(count);
                if (offset < 0 || offset >= count)
                {
                    throw new InvalidOperationException(
                        "入れ替え先の選択が範囲外です（0 以上 " + count + " 未満のはずが " + offset + "）。");
                }

                int j = start + offset;
                char temporary = chars[i];
                chars[i] = chars[j];
                chars[j] = temporary;
            }
        }

        /// <summary>共有の乱数で、0 以上 <paramref name="count"/> 未満の整数を返す。</summary>
        private static int NextSharedIndex(int count)
        {
            lock (SharedRandom)
            {
                return SharedRandom.Next(count);
            }
        }
    }
}
