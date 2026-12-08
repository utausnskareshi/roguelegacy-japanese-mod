using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using RogueLegacyJa.Core.Xnb;

namespace RogueLegacyJa.Core.Imaging
{
    /// <summary>
    /// ゲームのテクスチャと同じ「RGBA・乗算済みアルファ」のピクセル列を持つ画像。
    ///
    /// 不変として扱う: ピクセル列は外部から書き換えないこと。
    /// 画像を加工するメソッドは、すべて新しいインスタンスを返す。
    /// </summary>
    public sealed class RgbaImage
    {
        /// <summary>
        /// ピクセル列から画像を作る。配列は複製せずに保持するため、呼び出し後に書き換えないこと。
        /// </summary>
        /// <param name="width">幅（ピクセル、1 以上）。</param>
        /// <param name="height">高さ（ピクセル、1 以上）。</param>
        /// <param name="premultipliedRgba">幅×高さ×4 バイトのピクセル列（RGBA・乗算済みアルファ）。</param>
        public RgbaImage(int width, int height, byte[] premultipliedRgba)
        {
            if (premultipliedRgba == null)
            {
                throw new ArgumentNullException(nameof(premultipliedRgba));
            }

            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "画像の幅と高さは 1 以上でなければなりません（" + width + "x" + height + "）。");
            }

            if (premultipliedRgba.Length != width * height * 4)
            {
                throw new ArgumentException("ピクセル列の長さが画像の大きさと一致しません。", nameof(premultipliedRgba));
            }

            Width = width;
            Height = height;
            PremultipliedRgba = premultipliedRgba;
        }

        /// <summary>幅（ピクセル）。</summary>
        public int Width { get; }

        /// <summary>高さ（ピクセル）。</summary>
        public int Height { get; }

        /// <summary>ピクセル列（RGBA・乗算済みアルファ、幅×高さ×4 バイト）。書き換えないこと。</summary>
        public byte[] PremultipliedRgba { get; }

        /// <summary>完全に透明な画像を作る。</summary>
        public static RgbaImage CreateTransparent(int width, int height)
        {
            return new RgbaImage(width, height, new byte[width * height * 4]);
        }

        /// <summary>
        /// PNG ファイルを読み込む。
        /// </summary>
        /// <param name="path">PNG ファイルのパス。</param>
        /// <exception cref="PatchException">ファイルがない、または画像として読み込めない場合。</exception>
        public static RgbaImage LoadPng(string path)
        {
            if (!File.Exists(path))
            {
                throw new PatchException("画像ファイルが見つかりません: " + path);
            }

            try
            {
                using (var bitmap = new Bitmap(path))
                {
                    return FromBitmap(bitmap);
                }
            }
            catch (ArgumentException ex)
            {
                // GDI+ は壊れた画像に対して ArgumentException を投げる
                throw new PatchException("画像ファイルを読み込めませんでした（ファイルが壊れている可能性があります）: " + path, ex);
            }
            catch (ExternalException ex)
            {
                throw new PatchException("画像ファイルを読み込めませんでした: " + path, ex);
            }
            catch (Exception ex) when (ex is OverflowException || ex is OutOfMemoryException)
            {
                // GDI+ は、ヘッダーの幅・高さが壊れて異常に大きい画像などに対して「桁あふれ」や「メモリ不足」の例外を投げる
                // （どちらも読み込めない画像であることに変わりはないため、ほかの読み込み失敗と同じく理由を添えて伝える）
                throw new PatchException("画像ファイルを読み込めませんでした（ファイルが壊れている可能性があります）: " + path, ex);
            }
        }

        /// <summary>指定位置のピクセル（RGBA の 4 バイトを 1 つの整数にまとめたもの）を返す。</summary>
        internal uint GetPixel(int x, int y)
        {
            return BitConverter.ToUInt32(PremultipliedRgba, ((y * Width) + x) * 4);
        }

        /// <summary>
        /// 指定範囲を切り出した、新しい画像を返す。
        /// </summary>
        public RgbaImage Crop(PixelRect region)
        {
            if (region.X < 0 || region.Y < 0 || region.Width <= 0 || region.Height <= 0 ||
                region.Right > Width || region.Bottom > Height)
            {
                throw new ArgumentOutOfRangeException(nameof(region), "範囲 " + region + " が画像 (" + Width + "x" + Height + ") の外にはみ出しています。");
            }

            var pixels = new byte[region.Width * region.Height * 4];
            for (int row = 0; row < region.Height; row++)
            {
                Buffer.BlockCopy(PremultipliedRgba, (((region.Y + row) * Width) + region.X) * 4, pixels, row * region.Width * 4, region.Width * 4);
            }

            return new RgbaImage(region.Width, region.Height, pixels);
        }

        /// <summary>
        /// この画像の上に別の画像を重ねた（乗算済みアルファの「上に描く」合成）、新しい画像を返す。
        /// はみ出した部分は切り捨てる。
        /// </summary>
        /// <param name="top">上に重ねる画像。</param>
        /// <param name="x">重ねる位置の左端。</param>
        /// <param name="y">重ねる位置の上端。</param>
        public RgbaImage DrawOver(RgbaImage top, int x, int y)
        {
            if (top == null)
            {
                throw new ArgumentNullException(nameof(top));
            }

            var result = (byte[])PremultipliedRgba.Clone();
            int startX = Math.Max(0, x);
            int startY = Math.Max(0, y);
            int endX = Math.Min(Width, x + top.Width);
            int endY = Math.Min(Height, y + top.Height);
            for (int py = startY; py < endY; py++)
            {
                for (int px = startX; px < endX; px++)
                {
                    int target = ((py * Width) + px) * 4;
                    int source = (((py - y) * top.Width) + (px - x)) * 4;
                    int inverseAlpha = 255 - top.PremultipliedRgba[source + 3];
                    for (int channel = 0; channel < 4; channel++)
                    {
                        // 乗算済みアルファの合成: 結果 = 上 + 下 × (1 - 上のアルファ)
                        int value = top.PremultipliedRgba[source + channel] + (((result[target + channel] * inverseAlpha) + 127) / 255);
                        result[target + channel] = (byte)Math.Min(255, value);
                    }
                }
            }

            return new RgbaImage(Width, Height, result);
        }

        /// <summary>GDI+ のビットマップ（通常のアルファ）を乗算済みアルファの RGBA に変換する。</summary>
        private static RgbaImage FromBitmap(Bitmap bitmap)
        {
            int width = bitmap.Width;
            int height = bitmap.Height;
            var bounds = new Rectangle(0, 0, width, height);
            BitmapData data = bitmap.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var bgra = new byte[width * 4];
                var rgba = new byte[width * height * 4];
                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), bgra, 0, bgra.Length);
                    int rowStart = y * width * 4;
                    for (int x = 0; x < width; x++)
                    {
                        int source = x * 4;
                        int target = rowStart + source;
                        int alpha = bgra[source + 3];
                        rgba[target] = Premultiply(bgra[source + 2], alpha);
                        rgba[target + 1] = Premultiply(bgra[source + 1], alpha);
                        rgba[target + 2] = Premultiply(bgra[source], alpha);
                        rgba[target + 3] = (byte)alpha;
                    }
                }

                return new RgbaImage(width, height, rgba);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }

        /// <summary>色成分にアルファを掛ける（四捨五入）。</summary>
        private static byte Premultiply(int color, int alpha)
        {
            return (byte)(((color * alpha) + 127) / 255);
        }
    }
}
