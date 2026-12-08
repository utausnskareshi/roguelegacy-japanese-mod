using System;
using System.Collections.Generic;

namespace RogueLegacyJa.Core.Xnb
{
    /// <summary>
    /// 非圧縮・Color 形式の Texture2D を 1 枚だけ持つ XNB（スプライトシート）を表す。
    ///
    /// 元ファイルのバイト列をそのまま保持し、ピクセル部分だけを差し替えて書き戻す。
    /// ヘッダーや型リーダー一覧には手を触れないため、変更していない部分は元ファイルと完全に一致する。
    /// インスタンスは不変で、ピクセルを書き換えるメソッドは新しいインスタンスを返す。
    /// </summary>
    public sealed class XnbTexture
    {
        private const string TextureReaderPrefix = "Microsoft.Xna.Framework.Content.Texture2DReader";

        private readonly byte[] fileBytes;
        private readonly int pixelOffset;

        /// <summary>解析済みのファイル内容から作る（外部からは Parse を使う）。</summary>
        private XnbTexture(byte[] fileBytes, int pixelOffset, int width, int height)
        {
            this.fileBytes = fileBytes;
            this.pixelOffset = pixelOffset;
            Width = width;
            Height = height;
        }

        /// <summary>テクスチャの幅（ピクセル）。</summary>
        public int Width { get; }

        /// <summary>テクスチャの高さ（ピクセル）。</summary>
        public int Height { get; }

        /// <summary>
        /// XNB のバイト列を解析する。Color 形式・ミップマップ 1 枚の Texture2D 以外は例外にする。
        /// </summary>
        /// <param name="data">ファイル全体（このインスタンスが保持するため、呼び出し後に書き換えないこと）。</param>
        /// <param name="displayName">エラーメッセージに出すファイル名。</param>
        public static XnbTexture Parse(byte[] data, string displayName)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            XnbFormat.ValidateHeader(data, displayName);
            int position = XnbFormat.SkipReaderTable(data, out string rootReader);
            if (!rootReader.StartsWith(TextureReaderPrefix, StringComparison.Ordinal))
            {
                throw new PatchException(displayName + " はテクスチャの XNB ではありません。");
            }

            XnbFormat.Read7BitEncodedInt(data, ref position); // ルートオブジェクトの型リーダー番号
            if (position + 20 > data.Length)
            {
                throw new PatchException(displayName + " のテクスチャ情報を読み取れませんでした。");
            }

            int format = BitConverter.ToInt32(data, position);
            int width = (int)BitConverter.ToUInt32(data, position + 4);
            int height = (int)BitConverter.ToUInt32(data, position + 8);
            int mipCount = (int)BitConverter.ToUInt32(data, position + 12);
            int dataSize = (int)BitConverter.ToUInt32(data, position + 16);
            position += 20;

            if (format != XnbFormat.SurfaceFormatColor || mipCount != 1)
            {
                throw new PatchException(displayName + " は想定していないテクスチャ形式です（形式=" + format + "、ミップマップ数=" + mipCount + "）。");
            }

            // 壊れたファイルの大きな値で掛け算・足し算が桁あふれして検査をすり抜けないよう、long と引き算で比べる
            if (width <= 0 || height <= 0 || dataSize != (long)width * height * 4 || dataSize > data.Length - position)
            {
                throw new PatchException(displayName + " のテクスチャサイズ情報が不正です。");
            }

            return new XnbTexture(data, position, width, height);
        }

        /// <summary>
        /// 指定範囲のピクセル（RGBA・乗算済みアルファ）を取り出す。
        /// </summary>
        public byte[] ReadRegion(PixelRect region)
        {
            EnsureInside(region);
            var result = new byte[region.Width * region.Height * 4];
            for (int row = 0; row < region.Height; row++)
            {
                Buffer.BlockCopy(
                    fileBytes,
                    pixelOffset + (((region.Y + row) * Width) + region.X) * 4,
                    result,
                    row * region.Width * 4,
                    region.Width * 4);
            }

            return result;
        }

        /// <summary>
        /// 指定範囲を与えられたピクセル（RGBA・乗算済みアルファ）で置き換えた、新しいインスタンスを返す。
        /// </summary>
        /// <param name="region">書き込む範囲。</param>
        /// <param name="pixels">範囲と同じ大きさのピクセル列（幅×高さ×4 バイト）。</param>
        public XnbTexture WithRegion(PixelRect region, byte[] pixels)
        {
            if (pixels == null)
            {
                throw new ArgumentNullException(nameof(pixels));
            }

            EnsureInside(region);
            if (pixels.Length != region.Width * region.Height * 4)
            {
                throw new ArgumentException("ピクセル列の長さが範囲の大きさと一致しません。", nameof(pixels));
            }

            var copy = (byte[])fileBytes.Clone();
            for (int row = 0; row < region.Height; row++)
            {
                Buffer.BlockCopy(
                    pixels,
                    row * region.Width * 4,
                    copy,
                    pixelOffset + (((region.Y + row) * Width) + region.X) * 4,
                    region.Width * 4);
            }

            return new XnbTexture(copy, pixelOffset, Width, Height);
        }

        /// <summary>指定範囲を完全な透明で塗りつぶした、新しいインスタンスを返す。</summary>
        public XnbTexture WithClearedRegion(PixelRect region)
        {
            return WithRegion(region, new byte[region.Width * region.Height * 4]);
        }

        /// <summary>
        /// 複数の範囲をまとめて置き換えた、新しいインスタンスを返す（大きなテクスチャの複製を 1 回で済ませる）。
        /// 範囲が重なる場合は、後に指定したものが優先される。
        /// </summary>
        /// <param name="regions">書き込む範囲と、その大きさのピクセル列（RGBA・乗算済みアルファ）の組。</param>
        public XnbTexture WithRegions(IEnumerable<KeyValuePair<PixelRect, byte[]>> regions)
        {
            if (regions == null)
            {
                throw new ArgumentNullException(nameof(regions));
            }

            var copy = (byte[])fileBytes.Clone();
            foreach (KeyValuePair<PixelRect, byte[]> pair in regions)
            {
                PixelRect region = pair.Key;
                byte[] pixels = pair.Value ?? throw new ArgumentException("ピクセル列が指定されていません。", nameof(regions));
                EnsureInside(region);
                if (pixels.Length != region.Width * region.Height * 4)
                {
                    throw new ArgumentException("ピクセル列の長さが範囲 " + region + " の大きさと一致しません。", nameof(regions));
                }

                for (int row = 0; row < region.Height; row++)
                {
                    Buffer.BlockCopy(
                        pixels,
                        row * region.Width * 4,
                        copy,
                        pixelOffset + (((region.Y + row) * Width) + region.X) * 4,
                        region.Width * 4);
                }
            }

            return new XnbTexture(copy, pixelOffset, Width, Height);
        }

        /// <summary>指定範囲が完全に透明（全バイト 0）かどうかを返す。空き領域の確認に使う。</summary>
        public bool IsRegionTransparent(PixelRect region)
        {
            EnsureInside(region);
            for (int row = 0; row < region.Height; row++)
            {
                int start = pixelOffset + (((region.Y + row) * Width) + region.X) * 4;
                int end = start + (region.Width * 4);
                for (int i = start; i < end; i++)
                {
                    if (fileBytes[i] != 0)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>XNB ファイル全体のバイト列（コピー）を返す。</summary>
        public byte[] ToFileBytes()
        {
            return (byte[])fileBytes.Clone();
        }

        /// <summary>範囲が空でなく、テクスチャの内側に収まっていることを確かめる。はみ出していれば ArgumentOutOfRangeException。</summary>
        private void EnsureInside(PixelRect region)
        {
            if (region.X < 0 || region.Y < 0 || region.Width <= 0 || region.Height <= 0 ||
                region.X + region.Width > Width || region.Y + region.Height > Height)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(region),
                    "範囲 " + region + " がテクスチャ (" + Width + "x" + Height + ") の外にはみ出しています。");
            }
        }
    }
}
