using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RogueLegacyJa.Core.Xnb
{
    /// <summary>フォントのアトラス画像をどの形式で XNB に格納するか。</summary>
    public enum FontTextureFormat
    {
        /// <summary>非圧縮（1 ピクセル 4 バイト）。最も高画質だがサイズが大きい。</summary>
        Color,

        /// <summary>DXT3 圧縮（1 ピクセル 1 バイト）。ゲーム同梱の中国語フォントと同じ形式。</summary>
        Dxt3,
    }

    /// <summary>
    /// <see cref="FontAtlas"/> から、XNA 4.0 / FNA が読み込める SpriteFont の XNB を生成する。
    /// XNB 自体は非圧縮で、同じ入力からは常に同じバイト列になる（副作用なし）。
    /// </summary>
    public static class SpriteFontXnbWriter
    {
        private const string GraphicsAssembly = "Microsoft.Xna.Framework.Graphics, Version=4.0.0.0, Culture=neutral, PublicKeyToken=842cf8be1de50553";
        private const string FrameworkAssembly = "Microsoft.Xna.Framework, Version=4.0.0.0, Culture=neutral, PublicKeyToken=842cf8be1de50553";
        private const string CoreLibAssembly = "mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";

        /// <summary>
        /// SpriteFont の読み込みに必要な型リーダー名（XNA 4.0 が出力する順序どおり）。
        /// 以降のデータでは「この一覧での位置 + 1」を型リーダー番号として書き込む。
        /// </summary>
        private static readonly string[] ReaderNames =
        {
            "Microsoft.Xna.Framework.Content.SpriteFontReader, " + GraphicsAssembly,
            "Microsoft.Xna.Framework.Content.Texture2DReader, " + GraphicsAssembly,
            "Microsoft.Xna.Framework.Content.ListReader`1[[Microsoft.Xna.Framework.Rectangle, " + FrameworkAssembly + "]]",
            "Microsoft.Xna.Framework.Content.RectangleReader",
            "Microsoft.Xna.Framework.Content.ListReader`1[[System.Char, " + CoreLibAssembly + "]]",
            "Microsoft.Xna.Framework.Content.CharReader",
            "Microsoft.Xna.Framework.Content.ListReader`1[[Microsoft.Xna.Framework.Vector3, " + FrameworkAssembly + "]]",
            "Microsoft.Xna.Framework.Content.Vector3Reader",
        };

        private const int SpriteFontReaderId = 1;
        private const int Texture2DReaderId = 2;
        private const int RectangleListReaderId = 3;
        private const int CharListReaderId = 5;
        private const int Vector3ListReaderId = 7;

        /// <summary>
        /// SpriteFont の XNB ファイルのバイト列を生成する。
        /// </summary>
        /// <param name="atlas">フォントの元データ。</param>
        /// <param name="textureFormat">アトラス画像の格納形式。</param>
        /// <exception cref="PatchException">文字の重複や範囲外の絵など、フォントとして不正な場合。</exception>
        public static byte[] Write(FontAtlas atlas, FontTextureFormat textureFormat)
        {
            if (atlas == null)
            {
                throw new ArgumentNullException(nameof(atlas));
            }

            // XNA の SpriteFont は文字コード順に並べる決まりのため、ここで並べ替える
            List<FontGlyph> glyphs = atlas.Glyphs.OrderBy(g => g.Character).ToList();
            Validate(atlas, glyphs);

            int surfaceFormat;
            byte[] textureData;
            switch (textureFormat)
            {
                case FontTextureFormat.Color:
                    surfaceFormat = XnbFormat.SurfaceFormatColor;
                    textureData = atlas.PremultipliedRgba;
                    break;
                case FontTextureFormat.Dxt3:
                    surfaceFormat = XnbFormat.SurfaceFormatDxt3;
                    textureData = Dxt3Encoder.EncodeMonochrome(atlas.PremultipliedRgba, atlas.TextureWidth, atlas.TextureHeight);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(textureFormat), textureFormat, "未対応のテクスチャ形式です。");
            }

            using (var stream = new MemoryStream(textureData.Length + (glyphs.Count * 48) + 2048))
            using (var writer = new BinaryWriter(stream, new UTF8Encoding(false)))
            {
                // --- ヘッダー（ファイルサイズは最後に書き戻す） ---
                writer.Write(XnbFormat.Magic);
                writer.Write(XnbFormat.PlatformWindows);
                writer.Write(XnbFormat.Version);
                writer.Write((byte)0);
                writer.Write(0u);

                // --- 型リーダー一覧 ---
                XnbFormat.Write7BitEncodedInt(writer, ReaderNames.Length);
                foreach (string name in ReaderNames)
                {
                    writer.Write(name); // 長さ(7 ビット可変長) + UTF-8
                    writer.Write(0);    // リーダーのバージョン
                }

                XnbFormat.Write7BitEncodedInt(writer, 0); // 共有リソースなし

                // --- ルートオブジェクト: SpriteFont ---
                XnbFormat.Write7BitEncodedInt(writer, SpriteFontReaderId);

                // テクスチャ
                XnbFormat.Write7BitEncodedInt(writer, Texture2DReaderId);
                writer.Write(surfaceFormat);
                writer.Write((uint)atlas.TextureWidth);
                writer.Write((uint)atlas.TextureHeight);
                writer.Write(1u); // ミップマップ数
                writer.Write((uint)textureData.Length);
                writer.Write(textureData);

                // 絵の位置
                XnbFormat.Write7BitEncodedInt(writer, RectangleListReaderId);
                writer.Write((uint)glyphs.Count);
                foreach (FontGlyph glyph in glyphs)
                {
                    WriteRectangle(writer, glyph.Source.X, glyph.Source.Y, glyph.Source.Width, glyph.Source.Height);
                }

                // 切り出し情報（X, Y が描画オフセット、高さが行の高さとして使われる）
                XnbFormat.Write7BitEncodedInt(writer, RectangleListReaderId);
                writer.Write((uint)glyphs.Count);
                foreach (FontGlyph glyph in glyphs)
                {
                    WriteRectangle(writer, glyph.OffsetX, glyph.OffsetY, glyph.Source.Width, atlas.CellHeight);
                }

                // 文字の一覧
                XnbFormat.Write7BitEncodedInt(writer, CharListReaderId);
                writer.Write((uint)glyphs.Count);
                foreach (FontGlyph glyph in glyphs)
                {
                    writer.Write(glyph.Character); // UTF-8 で 1〜3 バイト
                }

                writer.Write(atlas.LineSpacing);
                writer.Write(0f); // 文字間の追加スペース

                // 文字送り（左余白, 幅, 右余白）
                XnbFormat.Write7BitEncodedInt(writer, Vector3ListReaderId);
                writer.Write((uint)glyphs.Count);
                foreach (FontGlyph glyph in glyphs)
                {
                    writer.Write(glyph.LeftBearing);
                    writer.Write(glyph.Width);
                    writer.Write(glyph.RightBearing);
                }

                // 既定の文字
                writer.Write(atlas.DefaultCharacter.HasValue);
                if (atlas.DefaultCharacter.HasValue)
                {
                    writer.Write(atlas.DefaultCharacter.Value);
                }

                writer.Flush();
                byte[] result = stream.ToArray();
                byte[] size = BitConverter.GetBytes((uint)result.Length);
                Buffer.BlockCopy(size, 0, result, 6, 4);
                return result;
            }
        }

        /// <summary>矩形を XNB の形式（X・Y・幅・高さの順の 32 ビット整数）で書く。</summary>
        private static void WriteRectangle(BinaryWriter writer, int x, int y, int width, int height)
        {
            writer.Write(x);
            writer.Write(y);
            writer.Write(width);
            writer.Write(height);
        }

        /// <summary>ゲーム実行時に例外や無限ループを起こすフォントにならないよう、事前に検証する。</summary>
        private static void Validate(FontAtlas atlas, List<FontGlyph> glyphs)
        {
            if (glyphs.Count == 0)
            {
                throw new PatchException("フォントに文字が 1 つも含まれていません。");
            }

            for (int i = 0; i < glyphs.Count; i++)
            {
                FontGlyph glyph = glyphs[i];
                if (char.IsSurrogate(glyph.Character))
                {
                    throw new PatchException("フォントにサロゲート文字 (U+" + ((int)glyph.Character).ToString("X4") + ") は収録できません。");
                }

                if (i > 0 && glyphs[i - 1].Character == glyph.Character)
                {
                    throw new PatchException("フォントに同じ文字 (U+" + ((int)glyph.Character).ToString("X4") + ") が重複しています。");
                }

                PixelRect source = glyph.Source;
                if (source.X < 0 || source.Y < 0 || source.Width < 0 || source.Height < 0 ||
                    source.Right > atlas.TextureWidth || source.Bottom > atlas.TextureHeight)
                {
                    throw new PatchException("文字 U+" + ((int)glyph.Character).ToString("X4") + " の絵がアトラス画像の外にはみ出しています。");
                }
            }

            // ゲームは「0」の幅で文字の大きさを決め、スペースの幅でキーアイコン用の空白を作る。
            // どちらかが欠けたり幅が 0 以下だったりすると、ゼロ除算や無限ループになる。
            RequirePositiveAdvance(glyphs, '0');
            RequirePositiveAdvance(glyphs, ' ');

            if (atlas.DefaultCharacter.HasValue && !glyphs.Any(g => g.Character == atlas.DefaultCharacter.Value))
            {
                throw new PatchException("既定の文字 (U+" + ((int)atlas.DefaultCharacter.Value).ToString("X4") + ") がフォントに収録されていません。");
            }
        }

        /// <summary>指定した文字が、幅（送り量）が正の字形としてフォントに含まれていることを確かめる。なければ PatchException。</summary>
        private static void RequirePositiveAdvance(List<FontGlyph> glyphs, char character)
        {
            FontGlyph? glyph = glyphs.FirstOrDefault(g => g.Character == character);
            if (glyph == null || glyph.Advance <= 0f)
            {
                throw new PatchException("フォントには幅のある文字 U+" + ((int)character).ToString("X4") + " が必要です。");
            }
        }
    }
}
