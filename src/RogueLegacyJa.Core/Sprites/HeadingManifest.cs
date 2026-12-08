using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RogueLegacyJa.Core.Sprites
{
    /// <summary>
    /// 日本語の見出し画像 1 枚分の情報。不変。
    ///
    /// 見出し画像には 2 種類ある。
    ///   ・完成画像: 配布物の PNG をそのままスプライトにする（文字だけの見出しなど）。
    ///   ・プレート: 配布物の PNG は「文字だけの層」。利用者のゲームファイルにある各言語版から
    ///     文字のない背景を復元し、その上に文字の層を重ねてスプライトにする。
    /// </summary>
    public sealed class HeadingEntry
    {
        /// <summary>見出しの情報を指定して作成する。</summary>
        public HeadingEntry(string spriteName, string sheetName, string imageFileName, string? plateReference, IReadOnlyList<string> plateVariants)
        {
            SpriteName = spriteName ?? throw new ArgumentNullException(nameof(spriteName));
            SheetName = sheetName ?? throw new ArgumentNullException(nameof(sheetName));
            ImageFileName = imageFileName ?? throw new ArgumentNullException(nameof(imageFileName));
            PlateReference = plateReference;
            PlateVariants = plateVariants ?? throw new ArgumentNullException(nameof(plateVariants));
        }

        /// <summary>置き換えるスプライト名（中国語版の枠。例: OptionsScreenTitle_Sprite_ZH）。</summary>
        public string SpriteName { get; }

        /// <summary>スプライトシート名（拡張子なし。例: languageSpritesheet）。</summary>
        public string SheetName { get; }

        /// <summary>配布物に含まれる PNG のファイル名。</summary>
        public string ImageFileName { get; }

        /// <summary>プレートの場合、背景の位置と大きさの基準にするスプライト名。完成画像なら null。</summary>
        public string? PlateReference { get; }

        /// <summary>プレートの場合、背景の復元に使うほかの言語版のスプライト名。</summary>
        public IReadOnlyList<string> PlateVariants { get; }

        /// <summary>プレート（背景の復元が必要な見出し）かどうか。</summary>
        public bool IsPlate => PlateReference != null;
    }

    /// <summary>
    /// 見出し画像の一覧ファイル（タブ区切り、UTF-8）を読み込む。
    ///
    /// 書式（# で始まる行と空行は無視）:
    /// <code>
    /// スプライト名	シート名	PNG ファイル名
    /// スプライト名	シート名	PNG ファイル名	基準のスプライト名	ほかの言語版のスプライト名（カンマ区切り）
    /// </code>
    /// </summary>
    public static class HeadingManifest
    {
        /// <summary>一覧ファイルを読み込む。</summary>
        public static IReadOnlyList<HeadingEntry> Load(string path)
        {
            if (!File.Exists(path))
            {
                throw new PatchException("見出し画像の一覧ファイルが見つかりません: " + path);
            }

            return Parse(File.ReadAllLines(path, Encoding.UTF8), path);
        }

        /// <summary>一覧のテキストを解析する（ファイルに依存しない純粋関数）。</summary>
        public static IReadOnlyList<HeadingEntry> Parse(IEnumerable<string> lines, string displayName)
        {
            var entries = new List<HeadingEntry>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            int lineNumber = 0;
            foreach (string rawLine in lines)
            {
                lineNumber++;
                string line = rawLine.TrimEnd('\r');
                if (lineNumber == 1)
                {
                    line = line.TrimStart('﻿');
                }

                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                string[] columns = line.Split('\t');
                if (columns.Length != 3 && columns.Length != 5)
                {
                    throw new PatchException(displayName + " の " + lineNumber + " 行目: 列の数が正しくありません（3 列または 5 列）。");
                }

                if (columns.Any(c => c.Trim().Length == 0))
                {
                    throw new PatchException(displayName + " の " + lineNumber + " 行目: 空の列があります。");
                }

                string spriteName = columns[0].Trim();
                if (!names.Add(spriteName))
                {
                    throw new PatchException(displayName + " の " + lineNumber + " 行目: スプライト " + spriteName + " が重複しています。");
                }

                string imageFileName = columns[2].Trim();
                if (imageFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                {
                    throw new PatchException(displayName + " の " + lineNumber + " 行目: ファイル名が不正です: " + imageFileName);
                }

                if (columns.Length == 3)
                {
                    entries.Add(new HeadingEntry(spriteName, columns[1].Trim(), imageFileName, null, Array.Empty<string>()));
                }
                else
                {
                    string[] variants = columns[4].Split(',').Select(v => v.Trim()).Where(v => v.Length > 0).ToArray();
                    entries.Add(new HeadingEntry(spriteName, columns[1].Trim(), imageFileName, columns[3].Trim(), variants));
                }
            }

            return entries;
        }
    }
}
