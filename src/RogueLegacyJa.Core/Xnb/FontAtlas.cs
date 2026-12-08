using System;
using System.Collections.Generic;

namespace RogueLegacyJa.Core.Xnb
{
    /// <summary>
    /// ビットマップフォントの 1 文字ぶんの情報。
    /// XNA / FNA の SpriteFont は、1 文字を「左の余白 → 絵の幅 → 右の余白」の 3 つの値で送る。
    /// </summary>
    public sealed class FontGlyph
    {
        /// <summary>全項目を指定して作成する。</summary>
        public FontGlyph(char character, PixelRect source, int offsetX, int offsetY, float leftBearing, float width, float rightBearing)
        {
            Character = character;
            Source = source;
            OffsetX = offsetX;
            OffsetY = offsetY;
            LeftBearing = leftBearing;
            Width = width;
            RightBearing = rightBearing;
        }

        /// <summary>対象の文字（基本多言語面のみ）。</summary>
        public char Character { get; }

        /// <summary>アトラス画像内の絵の位置と大きさ。</summary>
        public PixelRect Source { get; }

        /// <summary>描画位置の X 方向の追加オフセット（通常 0。左にはみ出す文字では負になる）。</summary>
        public int OffsetX { get; }

        /// <summary>行の上端から絵の上端までの距離。</summary>
        public int OffsetY { get; }

        /// <summary>絵の左側の余白（文字送りの一部）。</summary>
        public float LeftBearing { get; }

        /// <summary>絵の幅ぶんの文字送り。</summary>
        public float Width { get; }

        /// <summary>絵の右側の余白（文字送りの一部。負の値も可）。</summary>
        public float RightBearing { get; }

        /// <summary>この文字の文字送り（次の文字までの距離）。</summary>
        public float Advance => LeftBearing + Width + RightBearing;
    }

    /// <summary>
    /// SpriteFont の元になるデータ一式（アトラス画像と文字情報）。不変。
    /// </summary>
    public sealed class FontAtlas
    {
        /// <summary>全項目を指定して作成する。</summary>
        /// <param name="textureWidth">アトラス画像の幅。</param>
        /// <param name="textureHeight">アトラス画像の高さ。</param>
        /// <param name="premultipliedRgba">アトラス画像（RGBA・乗算済みアルファ、幅×高さ×4 バイト）。</param>
        /// <param name="glyphs">文字情報の一覧。</param>
        /// <param name="lineSpacing">行送り。</param>
        /// <param name="cellHeight">1 行の高さとして申告する値（全文字共通）。</param>
        /// <param name="defaultCharacter">収録されていない文字の代わりに表示する文字。</param>
        public FontAtlas(
            int textureWidth,
            int textureHeight,
            byte[] premultipliedRgba,
            IReadOnlyList<FontGlyph> glyphs,
            int lineSpacing,
            int cellHeight,
            char? defaultCharacter)
        {
            if (premultipliedRgba == null)
            {
                throw new ArgumentNullException(nameof(premultipliedRgba));
            }

            if (glyphs == null)
            {
                throw new ArgumentNullException(nameof(glyphs));
            }

            if (textureWidth <= 0 || textureHeight <= 0 || premultipliedRgba.Length != textureWidth * textureHeight * 4)
            {
                throw new ArgumentException("アトラス画像の大きさとピクセル列の長さが一致しません。");
            }

            TextureWidth = textureWidth;
            TextureHeight = textureHeight;
            PremultipliedRgba = premultipliedRgba;
            Glyphs = glyphs;
            LineSpacing = lineSpacing;
            CellHeight = cellHeight;
            DefaultCharacter = defaultCharacter;
        }

        /// <summary>アトラス画像の幅。</summary>
        public int TextureWidth { get; }

        /// <summary>アトラス画像の高さ。</summary>
        public int TextureHeight { get; }

        /// <summary>アトラス画像（RGBA・乗算済みアルファ）。</summary>
        public byte[] PremultipliedRgba { get; }

        /// <summary>文字情報の一覧。</summary>
        public IReadOnlyList<FontGlyph> Glyphs { get; }

        /// <summary>行送り。</summary>
        public int LineSpacing { get; }

        /// <summary>1 行の高さとして申告する値。</summary>
        public int CellHeight { get; }

        /// <summary>収録されていない文字の代わりに表示する文字（なければ null）。</summary>
        public char? DefaultCharacter { get; }
    }
}
