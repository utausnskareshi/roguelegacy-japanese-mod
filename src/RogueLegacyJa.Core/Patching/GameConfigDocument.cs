using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RogueLegacyJa.Core.Patching
{
    /// <summary>
    /// ゲームの設定ファイル（%APPDATA%\Rogue Legacy\GameConfig.ini）の内容。不変。
    ///
    /// ゲームは 1 行ずつ「キー=値」として読み、キーは最初の「=」より前の文字列と完全一致で比較する
    /// （前後の空白も含めて比較し、同じキーが複数あれば後の行が有効）。セクション見出し（[Language] など）は読み飛ばす。
    /// 読み込み前に既定値を設定してから上書きするため、一部のキーしかないファイルでも正しく読める。
    ///
    /// このクラスは言語の設定（Language=...）だけを扱い、ほかの行は改行コードや BOM の有無も含めて元のまま保つ。
    /// </summary>
    public sealed class GameConfigDocument
    {
        /// <summary>言語設定のキー。</summary>
        public const string LanguageKey = "Language";

        /// <summary>
        /// 日本語化後に日本語で表示される言語（ゲーム内部では中国語（簡体字）のスロット）の設定値。
        /// ゲームは列挙型の名前で保存する。
        /// </summary>
        public const string JapaneseSlotLanguage = "Chinese_Simp";

        private const string DefaultNewLine = "\r\n";

        private static readonly byte[] Utf8Bom = { 0xEF, 0xBB, 0xBF };

        /// <summary>解析済みの内容から作る（外部からは Parse・Empty を使う）。</summary>
        private GameConfigDocument(IReadOnlyList<string> lines, string newLine, bool hasBom)
        {
            Lines = lines;
            NewLine = newLine;
            HasBom = hasBom;
        }

        /// <summary>空の設定ファイル（ファイルがない場合の内容）。</summary>
        public static GameConfigDocument Empty { get; } = new GameConfigDocument(new[] { string.Empty }, DefaultNewLine, false);

        /// <summary>
        /// 各行。ファイルが改行で終わる場合、最後の要素は空文字列になる（書き戻すと同じ内容に戻るようにするため）。
        /// </summary>
        public IReadOnlyList<string> Lines { get; }

        /// <summary>改行コード（\r\n または \n）。</summary>
        public string NewLine { get; }

        /// <summary>先頭に UTF-8 の BOM があったかどうか。</summary>
        public bool HasBom { get; }

        /// <summary>有効な言語の設定値（最後の Language 行の値）。Language 行がなければ null。</summary>
        public string? Language
        {
            get
            {
                string? value = null;
                foreach (string line in Lines)
                {
                    if (TryGetValue(line, LanguageKey, out string found))
                    {
                        value = found;
                    }
                }

                return value;
            }
        }

        /// <summary>空行しかない（実質的に何も設定していない）かどうか。</summary>
        public bool IsBlank => Lines.All(line => line.Trim().Length == 0);

        /// <summary>
        /// ファイルの内容を解析する。
        /// </summary>
        /// <exception cref="PatchException">UTF-8 として読めない場合。</exception>
        public static GameConfigDocument Parse(byte[] content)
        {
            if (content == null)
            {
                throw new ArgumentNullException(nameof(content));
            }

            bool hasBom = content.Length >= 3 && content[0] == Utf8Bom[0] && content[1] == Utf8Bom[1] && content[2] == Utf8Bom[2];
            string text;
            try
            {
                // 不正なバイト列を黙って置き換えると書き戻しで内容が変わるため、例外にする
                text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content, hasBom ? 3 : 0, content.Length - (hasBom ? 3 : 0));
            }
            catch (DecoderFallbackException ex)
            {
                throw new PatchException("ゲームの設定ファイルを文字列として読み取れません。", ex);
            }

            string newLine = text.Contains("\r\n") || !text.Contains("\n") ? DefaultNewLine : "\n";
            string[] lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            return new GameConfigDocument(lines, newLine, hasBom);
        }

        /// <summary>ファイルに書き戻すバイト列を返す。</summary>
        public byte[] ToBytes()
        {
            byte[] body = new UTF8Encoding(false).GetBytes(string.Join(NewLine, Lines));
            return HasBom ? Utf8Bom.Concat(body).ToArray() : body;
        }

        /// <summary>
        /// 言語の設定値を変えた新しい内容を返す。
        /// Language 行があればすべての Language 行の値を置き換え、なければ末尾に追加する。
        /// </summary>
        /// <param name="language">設定値。元に戻すときは元の値をそのまま渡すため、空文字列も受け付ける。</param>
        public GameConfigDocument WithLanguage(string language)
        {
            if (language == null)
            {
                throw new ArgumentNullException(nameof(language));
            }

            if (language.IndexOfAny(new[] { '\r', '\n' }) >= 0)
            {
                throw new ArgumentException("言語の設定値に改行は含められません。", nameof(language));
            }

            string newLine = LanguageKey + "=" + language;
            if (Lines.Any(line => TryGetValue(line, LanguageKey, out _)))
            {
                return new GameConfigDocument(
                    Lines.Select(line => TryGetValue(line, LanguageKey, out _) ? newLine : line).ToList(),
                    NewLine,
                    HasBom);
            }

            // ファイルが改行で終わっている（最後の要素が空）なら、その手前に入れて末尾の改行を保つ
            var lines = Lines.ToList();
            if (lines.Count > 0 && lines[lines.Count - 1].Length == 0)
            {
                lines.Insert(lines.Count - 1, newLine);
            }
            else
            {
                lines.Add(newLine);
                lines.Add(string.Empty);
            }

            return new GameConfigDocument(lines, NewLine, HasBom);
        }

        /// <summary>Language 行をすべて取り除いた新しい内容を返す（ゲームは既定の言語で起動する）。</summary>
        public GameConfigDocument WithoutLanguage()
        {
            List<string> lines = Lines.Where(line => !TryGetValue(line, LanguageKey, out _)).ToList();
            return new GameConfigDocument(lines.Count == 0 ? new List<string> { string.Empty } : lines, NewLine, HasBom);
        }

        /// <summary>現在のユーザーの設定ファイルのパス（ゲームと同じ求め方）。</summary>
        public static string GetDefaultPath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Rogue Legacy",
                "GameConfig.ini");
        }

        /// <summary>行が指定したキーの設定なら、その値を返す（ゲームと同じく最初の「=」で分け、キーは完全一致）。</summary>
        private static bool TryGetValue(string line, string key, out string value)
        {
            int separator = line.IndexOf('=');
            if (separator >= 0 && string.Equals(line.Substring(0, separator), key, StringComparison.Ordinal))
            {
                value = line.Substring(separator + 1);
                return true;
            }

            value = string.Empty;
            return false;
        }
    }
}
