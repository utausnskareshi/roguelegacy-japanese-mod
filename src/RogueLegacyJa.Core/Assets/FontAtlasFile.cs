using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RogueLegacyJa.Core.Imaging;
using RogueLegacyJa.Core.Xnb;

namespace RogueLegacyJa.Core.Assets
{
    /// <summary>
    /// 配布物に含まれるフォント素材（アトラス画像の PNG と、文字情報のタブ区切りテキスト）を読み込む。
    ///
    /// 文字情報ファイルの書式:
    /// <code>
    /// # で始まる行はコメント
    /// @lineSpacing	60          ← 設定行（@名前 タブ 値）
    /// @cellHeight	65
    /// @defaultChar	25A1        ← 省略可
    /// 0041	10	20	25	30	0	16	0	25	0   ← 文字コード(16進), x, y, 幅, 高さ, オフセットX, オフセットY, 左余白, 幅送り, 右余白
    /// </code>
    /// </summary>
    public static class FontAtlasFile
    {
        private const int GlyphColumnCount = 10;

        /// <summary>
        /// フォント素材を読み込んで <see cref="FontAtlas"/> を作る。
        /// </summary>
        /// <param name="pngPath">アトラス画像（白色＋アルファ）の PNG。</param>
        /// <param name="metricsPath">文字情報のタブ区切りテキスト（UTF-8）。</param>
        public static FontAtlas Load(string pngPath, string metricsPath)
        {
            if (!File.Exists(metricsPath))
            {
                throw new PatchException("フォントの文字情報ファイルが見つかりません: " + metricsPath);
            }

            RgbaImage image = RgbaImage.LoadPng(pngPath);
            return Parse(File.ReadAllLines(metricsPath, Encoding.UTF8), image.Width, image.Height, image.PremultipliedRgba, metricsPath);
        }

        /// <summary>
        /// 文字情報のテキストを解析して <see cref="FontAtlas"/> を作る（ファイルに依存しない純粋関数）。
        /// </summary>
        internal static FontAtlas Parse(IEnumerable<string> lines, int textureWidth, int textureHeight, byte[] premultipliedRgba, string displayName)
        {
            int? lineSpacing = null;
            int? cellHeight = null;
            char? defaultCharacter = null;
            var glyphs = new List<FontGlyph>();
            int lineNumber = 0;

            foreach (string rawLine in lines)
            {
                lineNumber++;
                string line = rawLine.TrimEnd('\r');
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                string[] columns = line.Split('\t');
                if (line[0] == '@')
                {
                    if (columns.Length < 2)
                    {
                        throw Malformed(displayName, lineNumber, "設定行に値がありません");
                    }

                    switch (columns[0])
                    {
                        case "@lineSpacing":
                            lineSpacing = ParseInt(columns[1], displayName, lineNumber);
                            break;
                        case "@cellHeight":
                            cellHeight = ParseInt(columns[1], displayName, lineNumber);
                            break;
                        case "@defaultChar":
                            defaultCharacter = ParseCodePoint(columns[1], displayName, lineNumber);
                            break;
                        default:
                            // 将来の拡張用の設定行は読み飛ばす
                            break;
                    }

                    continue;
                }

                if (columns.Length != GlyphColumnCount)
                {
                    throw Malformed(displayName, lineNumber, "列数が " + GlyphColumnCount + " ではありません");
                }

                glyphs.Add(new FontGlyph(
                    ParseCodePoint(columns[0], displayName, lineNumber),
                    new PixelRect(
                        ParseInt(columns[1], displayName, lineNumber),
                        ParseInt(columns[2], displayName, lineNumber),
                        ParseInt(columns[3], displayName, lineNumber),
                        ParseInt(columns[4], displayName, lineNumber)),
                    ParseInt(columns[5], displayName, lineNumber),
                    ParseInt(columns[6], displayName, lineNumber),
                    ParseFloat(columns[7], displayName, lineNumber),
                    ParseFloat(columns[8], displayName, lineNumber),
                    ParseFloat(columns[9], displayName, lineNumber)));
            }

            if (!lineSpacing.HasValue || !cellHeight.HasValue)
            {
                throw new PatchException(displayName + " に @lineSpacing または @cellHeight の設定がありません。");
            }

            return new FontAtlas(textureWidth, textureHeight, premultipliedRgba, glyphs, lineSpacing.Value, cellHeight.Value, defaultCharacter);
        }

        /// <summary>整数の欄を読む。読めなければ行番号付きの PatchException。</summary>
        private static int ParseInt(string text, string displayName, int lineNumber)
        {
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            {
                throw Malformed(displayName, lineNumber, "整数として読めない値「" + text + "」があります");
            }

            return value;
        }

        /// <summary>小数の欄を読む。読めなければ行番号付きの PatchException。</summary>
        private static float ParseFloat(string text, string displayName, int lineNumber)
        {
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
            {
                throw Malformed(displayName, lineNumber, "数値として読めない値「" + text + "」があります");
            }

            return value;
        }

        /// <summary>16 進数の文字コード（U+0001〜U+FFFF）の欄を読む。読めなければ行番号付きの PatchException。</summary>
        private static char ParseCodePoint(string text, string displayName, int lineNumber)
        {
            if (!int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int value) || value <= 0 || value > 0xFFFF)
            {
                throw Malformed(displayName, lineNumber, "文字コードとして読めない値「" + text + "」があります");
            }

            return (char)value;
        }

        /// <summary>ファイル名と行番号を含む「不正な行」の例外を作る。</summary>
        private static PatchException Malformed(string displayName, int lineNumber, string reason)
        {
            return new PatchException(displayName + " の " + lineNumber + " 行目が不正です: " + reason + "。");
        }
    }
}
