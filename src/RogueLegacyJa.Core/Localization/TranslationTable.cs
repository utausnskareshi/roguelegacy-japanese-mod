using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RogueLegacyJa.Core.Localization
{
    /// <summary>
    /// 翻訳テーブル（文字列 ID → 日本語訳）。不変。
    ///
    /// ファイルはタブ区切りの UTF-8 テキストで、1 行が「ID タブ 訳文」。
    /// 訳文中の改行はゲームのリソースと同じく、バックスラッシュと n の 2 文字（\n）で表す。
    /// 空行と # で始まる行は無視する。
    /// </summary>
    public sealed class TranslationTable
    {
        private readonly Dictionary<string, string> entries;

        /// <summary>検証済みの対応表から作る（外部からは Parse・Merge・LoadDirectory を使う）。</summary>
        private TranslationTable(Dictionary<string, string> entries)
        {
            this.entries = entries;
        }

        /// <summary>収録されている文字列 ID と訳文。</summary>
        public IReadOnlyDictionary<string, string> Entries => entries;

        /// <summary>収録件数。</summary>
        public int Count => entries.Count;

        /// <summary>
        /// 翻訳ファイルを読み込む。
        /// </summary>
        /// <exception cref="PatchException">ファイルがない、または書式が不正な場合。</exception>
        public static TranslationTable Load(string path)
        {
            if (!File.Exists(path))
            {
                throw new PatchException("翻訳ファイルが見つかりません: " + path);
            }

            return Parse(File.ReadAllLines(path, Encoding.UTF8), Path.GetFileName(path));
        }

        /// <summary>
        /// フォルダー直下のすべての翻訳ファイル（*.tsv）を読み込み、1 つの翻訳テーブルにまとめる。
        /// 訳文はグループごと（UI、説明文、台詞など）にファイルを分けて管理しているため、
        /// パッチ適用時はこのメソッドで一括して読み込む。
        /// </summary>
        /// <param name="directory">翻訳ファイルを置いたフォルダー。</param>
        /// <exception cref="PatchException">フォルダーや翻訳ファイルがない、書式が不正、またはファイル間で ID が重複している場合。</exception>
        public static TranslationTable LoadDirectory(string directory)
        {
            if (!Directory.Exists(directory))
            {
                throw new PatchException("翻訳フォルダーが見つかりません: " + directory);
            }

            IReadOnlyList<string> paths = GetTranslationFiles(directory);
            if (paths.Count == 0)
            {
                throw new PatchException("翻訳フォルダーに翻訳ファイル（*.tsv）がありません: " + directory);
            }

            return Merge(paths.Select(path => new KeyValuePair<string, TranslationTable>(Path.GetFileName(path), Load(path))));
        }

        /// <summary>
        /// フォルダー直下の翻訳ファイル（拡張子がちょうど .tsv のもの）を、ファイル名順に返す。
        /// Windows の検索パターン "*.tsv" は 8.3 形式の短い名前とも照合されるため、エディターのバックアップ（ui.tsv~）や
        /// ui.tsvx のようなファイルにも一致してしまう。それらを読み込むと ID の重複で失敗するので、拡張子を比べ直して除く。
        /// 読み込み順を環境に依存させないため、ファイル名順に並べる（重複時のエラーメッセージも安定する）。
        /// </summary>
        /// <param name="directory">翻訳ファイルを置いたフォルダー（存在すること）。</param>
        public static IReadOnlyList<string> GetTranslationFiles(string directory)
        {
            return Directory.GetFiles(directory, "*.tsv", SearchOption.TopDirectoryOnly)
                .Where(path => string.Equals(Path.GetExtension(path), ".tsv", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        /// <summary>
        /// 複数の翻訳テーブルを 1 つにまとめる（純粋関数）。
        /// 同じ ID が複数のテーブルにあると、どちらの訳文を使うべきか決められないため例外とする。
        /// </summary>
        /// <param name="namedTables">エラーメッセージ用の名前（ファイル名など）と翻訳テーブルの組。</param>
        /// <exception cref="PatchException">テーブルが 1 つもない、または ID が重複している場合。</exception>
        public static TranslationTable Merge(IEnumerable<KeyValuePair<string, TranslationTable>> namedTables)
        {
            if (namedTables == null)
            {
                throw new ArgumentNullException(nameof(namedTables));
            }

            var merged = new Dictionary<string, string>(StringComparer.Ordinal);
            // ID ごとに、最初に定義していたテーブルの名前を覚えておき、重複時に両方の名前を示す
            var origins = new Dictionary<string, string>(StringComparer.Ordinal);
            int tableCount = 0;
            foreach (KeyValuePair<string, TranslationTable> named in namedTables)
            {
                tableCount++;
                foreach (KeyValuePair<string, string> entry in named.Value.entries)
                {
                    string? firstOrigin;
                    if (origins.TryGetValue(entry.Key, out firstOrigin))
                    {
                        throw new PatchException(
                            "ID「" + entry.Key + "」が " + firstOrigin + " と " + named.Key + " の両方に定義されています。");
                    }

                    origins.Add(entry.Key, named.Key);
                    merged.Add(entry.Key, entry.Value);
                }
            }

            if (tableCount == 0)
            {
                throw new PatchException("まとめる翻訳テーブルがありません。");
            }

            return new TranslationTable(merged);
        }

        /// <summary>
        /// 翻訳ファイルの内容を解析する（ファイルに依存しない純粋関数）。
        /// </summary>
        /// <param name="lines">ファイルの各行。</param>
        /// <param name="displayName">エラーメッセージに出すファイル名。</param>
        public static TranslationTable Parse(IEnumerable<string> lines, string displayName)
        {
            if (lines == null)
            {
                throw new ArgumentNullException(nameof(lines));
            }

            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            int lineNumber = 0;
            foreach (string rawLine in lines)
            {
                lineNumber++;
                // 先頭行の BOM と行末の CR を取り除く
                string line = (lineNumber == 1 ? rawLine.TrimStart('﻿') : rawLine).TrimEnd('\r');
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                int tab = line.IndexOf('\t');
                if (tab <= 0)
                {
                    throw new PatchException(displayName + " の " + lineNumber + " 行目が不正です: 「ID タブ 訳文」の形式になっていません。");
                }

                string id = line.Substring(0, tab);
                string text = line.Substring(tab + 1);
                if (result.ContainsKey(id))
                {
                    throw new PatchException(displayName + " の " + lineNumber + " 行目が不正です: ID「" + id + "」が重複しています。");
                }

                result.Add(id, text);
            }

            if (result.Count == 0)
            {
                throw new PatchException(displayName + " に翻訳が 1 件も含まれていません。");
            }

            return new TranslationTable(result);
        }

        /// <summary>
        /// 訳文で使われているすべての文字（重複なし）を返す。フォントに収録する文字の決定に使う。
        /// 改行を表す 2 文字（\n）は文字として数えない。
        /// </summary>
        public ISet<char> CollectCharacters()
        {
            var characters = new HashSet<char>();
            foreach (string text in entries.Values)
            {
                foreach (char c in text.Replace("\\n", "\n"))
                {
                    if (c != '\n' && c != '\r')
                    {
                        characters.Add(c);
                    }
                }
            }

            return characters;
        }

        /// <summary>
        /// 訳文の書式を検査し、問題点の一覧を返す（問題がなければ空）。
        /// ゲーム側で例外や表示崩れの原因になる記述を、パッチ適用前に見つけるためのもの。
        /// </summary>
        public IReadOnlyList<string> Validate()
        {
            var problems = new List<string>();
            foreach (KeyValuePair<string, string> entry in entries.OrderBy(e => e.Key, StringComparer.Ordinal))
            {
                string text = entry.Value;

                // キーアイコンの指定は必ず [ と ] が対になっていなければならない（ゲームが例外を投げる）
                int depth = 0;
                foreach (char c in text)
                {
                    if (c == '[')
                    {
                        depth++;
                    }
                    else if (c == ']')
                    {
                        depth--;
                    }

                    if (depth < 0 || depth > 1)
                    {
                        break;
                    }
                }

                if (depth != 0)
                {
                    problems.Add(entry.Key + ": [ と ] の対応が取れていません。");
                }

                // 書式指定 {0} などの波括弧が閉じていないと string.Format が例外を投げる
                if (!HasBalancedFormatBraces(text))
                {
                    problems.Add(entry.Key + ": { と } の対応が取れていません。");
                }

                if (text.IndexOf('\t') >= 0)
                {
                    problems.Add(entry.Key + ": 訳文にタブ文字が含まれています。");
                }

                foreach (char c in text)
                {
                    if (char.IsSurrogate(c))
                    {
                        problems.Add(entry.Key + ": フォントに収録できない文字（サロゲートペア）が含まれています。");
                        break;
                    }
                }
            }

            return problems;
        }

        /// <summary>波括弧が「{数字}」の形で正しく閉じているかどうか。</summary>
        private static bool HasBalancedFormatBraces(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '{')
                {
                    int close = text.IndexOf('}', i + 1);
                    if (close < 0)
                    {
                        return false;
                    }

                    string inner = text.Substring(i + 1, close - i - 1);
                    if (inner.Length == 0 || !inner.All(char.IsDigit))
                    {
                        return false;
                    }

                    i = close;
                }
                else if (text[i] == '}')
                {
                    return false;
                }
            }

            return true;
        }
    }
}
