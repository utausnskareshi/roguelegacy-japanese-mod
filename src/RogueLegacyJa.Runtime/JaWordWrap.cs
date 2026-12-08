using System;
using System.Collections.Generic;
using System.Text;

namespace RogueLegacyJa.Runtime
{
    /// <summary>
    /// 日本語向けの「禁則処理つき折り返し」。
    ///
    /// ゲーム本体の折り返し処理は、中国語モードでは 1 文字ずつ機械的に改行するため、
    /// 句読点や閉じ括弧が行頭に来たり、英単語・数値が途中で切れたりする。
    /// このクラスはその代わりに呼び出され、改行位置だけを決める（文字の追加・削除は
    /// 「改行直後の半角スペース 1 個を捨てる」場合を除き行わない）。
    ///
    /// ゲームのアセンブリを参照しないよう、文字列の幅は呼び出し側から渡される
    /// 計測関数（<c>Func&lt;string, float&gt;</c>）で求める。副作用のない純粋関数として実装している。
    /// </summary>
    public static class JaWordWrap
    {
        /// <summary>行頭に置いてはいけない文字（句読点・閉じ括弧・長音・小書き仮名など）。</summary>
        private const string NoLineStartChars =
            "、。，．・：；？！゛゜ヽヾゝゞ々ー）］｝〕〉》」』】〙〗〟’”»‐–〜～…‥％‰" +
            "ぁぃぅぇぉっゃゅょゎゕゖァィゥェォッャュョヮヵヶ" +
            ",.!?:;)]}%";

        /// <summary>行末に置いてはいけない文字（開き括弧など）。</summary>
        private const string NoLineEndChars = "（［｛〔〈《「『【〘〖〝‘“«([{";

        /// <summary>分割してはいけない連続記号（同じ文字が続く場合にまとめる）。</summary>
        private const string InseparableRunChars = "…‥—―";

        /// <summary>
        /// この折り返し処理で扱うべき文字列かどうかを判定する。
        /// 中国語スロット（＝日本語）で設定された文字列、または全角文字を含む文字列を対象にし、
        /// それ以外（英語など他言語の文字列）はゲーム本来の処理に任せる。
        /// </summary>
        /// <param name="isLogographic">ゲーム側が「表語文字の言語」と判定しているか。</param>
        /// <param name="text">判定する文字列（null 可）。</param>
        public static bool ShouldHandle(bool isLogographic, string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            return isLogographic || ContainsWideCharacter(text!);
        }

        /// <summary>
        /// 文字列を最大幅に収まるよう折り返した結果を返す。
        /// </summary>
        /// <param name="text">折り返す文字列。既存の改行（\n）は段落の区切りとして維持する。</param>
        /// <param name="measure">文字列の幅（拡大率を掛ける前）を返す計測関数。</param>
        /// <param name="scale">計測結果に掛ける拡大率。</param>
        /// <param name="maxWidth">1 行の最大幅（拡大率を掛けた後の単位）。</param>
        /// <returns>改行を挿入した文字列。入力が null または空ならそのまま返す。</returns>
        public static string Wrap(string? text, Func<string, float> measure, float scale, int maxWidth)
        {
            if (measure == null)
            {
                throw new ArgumentNullException(nameof(measure));
            }

            if (string.IsNullOrEmpty(text))
            {
                return text ?? string.Empty;
            }

            // 幅の判定を 1 か所にまとめる（ゲーム本体と同じ「超えたら改行」の比較）
            Func<string, bool> fits = candidate => measure(candidate) * scale <= maxWidth;

            string[] paragraphs = text!.Split('\n');
            var builder = new StringBuilder(text.Length + 8);
            for (int i = 0; i < paragraphs.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append('\n');
                }

                AppendWrappedParagraph(builder, paragraphs[i], fits);
            }

            return builder.ToString();
        }

        /// <summary>
        /// 1 段落（改行を含まない文字列）を「途中で改行してはいけないまとまり」の列に分割する。
        /// 返されたまとまりの境界でのみ改行できる。
        /// </summary>
        internal static List<string> SplitIntoUnits(string paragraph)
        {
            var units = new List<string>();
            if (string.IsNullOrEmpty(paragraph))
            {
                return units;
            }

            var current = new StringBuilder();
            for (int i = 0; i < paragraph.Length; i++)
            {
                char c = paragraph[i];
                if (current.Length > 0 && CanBreakBetween(paragraph[i - 1], c))
                {
                    units.Add(current.ToString());
                    current.Length = 0;
                }

                current.Append(c);
            }

            units.Add(current.ToString());
            return units;
        }

        /// <summary>段落 1 つぶんを折り返して <paramref name="builder"/> に追記する。</summary>
        private static void AppendWrappedParagraph(StringBuilder builder, string paragraph, Func<string, bool> fits)
        {
            string line = string.Empty;
            foreach (string unit in SplitIntoUnits(paragraph))
            {
                string candidate = line + unit;
                if (line.Length == 0 || fits(candidate))
                {
                    line = candidate;
                }
                else
                {
                    // 現在の行を確定して次の行へ。行頭に来る半角スペース 1 個は捨てる。
                    builder.Append(line).Append('\n');
                    line = unit == " " ? string.Empty : unit;
                }

                // まとまり単体で最大幅を超える場合は、はみ出さないよう文字単位で強制的に分割する
                if (line.Length > 1 && line == unit && !fits(line))
                {
                    line = AppendForcedSplit(builder, line, fits);
                }
            }

            builder.Append(line);
        }

        /// <summary>
        /// 最大幅に収まらないまとまりを文字単位で分割し、確定した行を追記する。
        /// 戻り値は最後の（まだ確定していない）行。
        /// </summary>
        private static string AppendForcedSplit(StringBuilder builder, string unit, Func<string, bool> fits)
        {
            string line = string.Empty;
            foreach (char c in unit)
            {
                string candidate = line + c;
                if (line.Length == 0 || fits(candidate))
                {
                    line = candidate;
                }
                else
                {
                    builder.Append(line).Append('\n');
                    line = c.ToString();
                }
            }

            return line;
        }

        /// <summary>直前の文字 <paramref name="previous"/> と次の文字 <paramref name="next"/> の間で改行してよいか。</summary>
        private static bool CanBreakBetween(char previous, char next)
        {
            // 半角スペースの連続はキーアイコン用の空白として使われるため、まとまりとして扱う
            if (previous == ' ' && next == ' ')
            {
                return false;
            }

            // スペースの前後は改行可（英文の単語区切り）
            if (previous == ' ' || next == ' ')
            {
                return true;
            }

            // 行頭禁則：次の文字が行頭に来てはいけない
            if (NoLineStartChars.IndexOf(next) >= 0)
            {
                return false;
            }

            // 行末禁則：直前の文字が行末に来てはいけない
            if (NoLineEndChars.IndexOf(previous) >= 0)
            {
                return false;
            }

            // 半角の英数字・記号の並び（英単語、数値、"+10%" など）は途中で切らない
            if (IsAsciiVisible(previous) && IsAsciiVisible(next))
            {
                return false;
            }

            // 「……」「――」のような同じ記号の連続は分割しない
            if (previous == next && InseparableRunChars.IndexOf(next) >= 0)
            {
                return false;
            }

            return true;
        }

        /// <summary>空白以外の半角 ASCII 文字かどうか。</summary>
        private static bool IsAsciiVisible(char c)
        {
            return c > ' ' && c < (char)0x7F;
        }

        /// <summary>全角文字（仮名・漢字・全角記号など、U+2E80 以降）を含むかどうか。</summary>
        private static bool ContainsWideCharacter(string text)
        {
            foreach (char c in text)
            {
                if (c >= (char)0x2E80)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
