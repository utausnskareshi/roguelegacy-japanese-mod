using System;

namespace RogueLegacyJa.Core.Xnb
{
    /// <summary>
    /// 白一色の文字（乗算済みアルファ）のアトラス画像を DXT3（BC2）形式へ圧縮する。
    ///
    /// ゲーム同梱の中国語フォントと同じ方式（XNA のフォント圧縮と同じ方式）で、
    /// 4×4 ピクセルのブロックごとに
    ///   ・アルファ: 各ピクセル 4 ビット（16 段階）
    ///   ・色: 端点を白 (0xFFFF) と黒 (0x0000) に固定し、各ピクセルは 4 段階（0, 85, 170, 255）から選ぶ
    /// を記録する。非圧縮（1 ピクセル 4 バイト）に比べてサイズが 1/4 になる。
    /// 入力は変更しない純粋関数。
    /// </summary>
    public static class Dxt3Encoder
    {
        /// <summary>白の RGB565 表現。</summary>
        private const ushort White565 = 0xFFFF;

        /// <summary>黒の RGB565 表現。</summary>
        private const ushort Black565 = 0x0000;

        /// <summary>
        /// 乗算済みアルファの RGBA ピクセル列を DXT3 のブロック列に変換する。
        /// </summary>
        /// <param name="premultipliedRgba">幅×高さ×4 バイトのピクセル列（白い文字のみを想定）。</param>
        /// <param name="width">幅（4 の倍数）。</param>
        /// <param name="height">高さ（4 の倍数）。</param>
        /// <returns>幅×高さ バイトの DXT3 データ。</returns>
        public static byte[] EncodeMonochrome(byte[] premultipliedRgba, int width, int height)
        {
            if (premultipliedRgba == null)
            {
                throw new ArgumentNullException(nameof(premultipliedRgba));
            }

            if (width <= 0 || height <= 0 || width % 4 != 0 || height % 4 != 0)
            {
                throw new ArgumentException("DXT3 に変換する画像の幅と高さは 4 の倍数でなければなりません（" + width + "x" + height + "）。");
            }

            if (premultipliedRgba.Length != width * height * 4)
            {
                throw new ArgumentException("ピクセル列の長さが画像の大きさと一致しません。", nameof(premultipliedRgba));
            }

            var output = new byte[width * height]; // 16 ピクセル (64 バイト) → 16 バイト
            int outputOffset = 0;
            for (int blockY = 0; blockY < height; blockY += 4)
            {
                for (int blockX = 0; blockX < width; blockX += 4)
                {
                    EncodeBlock(premultipliedRgba, width, blockX, blockY, output, outputOffset);
                    outputOffset += 16;
                }
            }

            return output;
        }

        /// <summary>4×4 ピクセルを 1 ブロック（16 バイト）に変換して書き込む。</summary>
        private static void EncodeBlock(byte[] rgba, int width, int blockX, int blockY, byte[] output, int offset)
        {
            ulong alphaBits = 0;
            uint colorIndices = 0;
            bool hasInk = false;

            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 4; x++)
                {
                    int pixel = (((blockY + y) * width) + blockX + x) * 4;
                    int alpha = rgba[pixel + 3];
                    int alpha4 = ((alpha * 15) + 127) / 255; // 0〜15 に四捨五入
                    int shift = (y * 4) + x;
                    alphaBits |= (ulong)alpha4 << (shift * 4);
                    colorIndices |= (uint)ColorIndexFor(alpha4 * 17) << (shift * 2);
                    hasInk |= alpha4 != 0;
                }
            }

            if (!hasInk)
            {
                // 完全に透明なブロックはすべて 0 にする（元フォントと同じ表現）
                return;
            }

            for (int i = 0; i < 8; i++)
            {
                output[offset + i] = (byte)(alphaBits >> (i * 8));
            }

            output[offset + 8] = (byte)(White565 & 0xFF);
            output[offset + 9] = (byte)(White565 >> 8);
            output[offset + 10] = (byte)(Black565 & 0xFF);
            output[offset + 11] = (byte)(Black565 >> 8);
            for (int i = 0; i < 4; i++)
            {
                output[offset + 12 + i] = (byte)(colorIndices >> (i * 8));
            }
        }

        /// <summary>
        /// 乗算済みの明るさ（0〜255）に最も近い色の番号を返す。
        /// 端点が白・黒のとき、番号 0 = 255、1 = 0、2 = 170、3 = 85 を表す。
        /// </summary>
        internal static int ColorIndexFor(int premultipliedValue)
        {
            if (premultipliedValue >= 213)
            {
                return 0;
            }

            if (premultipliedValue >= 128)
            {
                return 2;
            }

            return premultipliedValue >= 43 ? 3 : 1;
        }
    }
}
