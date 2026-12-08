using System;
using System.Collections.Generic;
using System.Linq;
using RogueLegacyJa.Core.Xnb;

namespace RogueLegacyJa.Core.Sprites
{
    /// <summary>
    /// スプライトシートの空き領域から、新しいスプライトを置く場所を探す。
    ///
    /// 「XML に定義された範囲」と「透明でない画素」の両方を使用中とみなし、
    /// 周囲に余白（テクスチャの補間で隣の絵がにじまないための隙間）を確保できる場所だけを返す。
    /// 探索は上の行から順に、左から右へ行う（結果は常に同じ）。
    /// </summary>
    internal sealed class SpaceAllocator
    {
        private readonly int width;
        private readonly int height;
        private readonly int padding;

        /// <summary>使用中の画素数の累積和（(幅+1)×(高さ+1)）。任意の矩形内の使用中画素数を O(1) で求める。</summary>
        private readonly int[] integral;

        /// <summary>このインスタンスで割り当て済み、または予約済みの範囲（余白を含む）。</summary>
        private readonly List<PixelRect> reserved = new List<PixelRect>();

        /// <summary>
        /// 空き領域の探索器を作る。
        /// </summary>
        /// <param name="width">テクスチャの幅。</param>
        /// <param name="height">テクスチャの高さ。</param>
        /// <param name="premultipliedRgba">テクスチャ全体のピクセル列（アルファが 0 でない画素を使用中とみなす）。</param>
        /// <param name="usedRegions">XML に定義された、使用中の範囲。</param>
        /// <param name="padding">割り当てる範囲の周囲に確保する余白（ピクセル）。</param>
        public SpaceAllocator(int width, int height, byte[] premultipliedRgba, IEnumerable<PixelRect> usedRegions, int padding)
        {
            if (premultipliedRgba == null)
            {
                throw new ArgumentNullException(nameof(premultipliedRgba));
            }

            if (premultipliedRgba.Length != width * height * 4)
            {
                throw new ArgumentException("ピクセル列の長さがテクスチャの大きさと一致しません。", nameof(premultipliedRgba));
            }

            this.width = width;
            this.height = height;
            this.padding = padding;

            var occupied = new bool[width * height];
            for (int i = 0; i < occupied.Length; i++)
            {
                occupied[i] = premultipliedRgba[(i * 4) + 3] != 0;
            }

            foreach (PixelRect region in usedRegions)
            {
                for (int y = Math.Max(0, region.Y); y < Math.Min(height, region.Bottom); y++)
                {
                    for (int x = Math.Max(0, region.X); x < Math.Min(width, region.Right); x++)
                    {
                        occupied[(y * width) + x] = true;
                    }
                }
            }

            int stride = width + 1;
            integral = new int[stride * (height + 1)];
            for (int y = 0; y < height; y++)
            {
                int rowSum = 0;
                for (int x = 0; x < width; x++)
                {
                    rowSum += occupied[(y * width) + x] ? 1 : 0;
                    integral[((y + 1) * stride) + x + 1] = integral[(y * stride) + x + 1] + rowSum;
                }
            }
        }

        /// <summary>指定範囲を予約し、以降の割り当てで使わないようにする。</summary>
        public void Reserve(PixelRect region)
        {
            reserved.Add(region);
        }

        /// <summary>
        /// 指定の大きさの空き範囲を探して割り当てる。
        /// </summary>
        /// <returns>割り当てた範囲（余白を含まない）。空きがなければ null。</returns>
        public PixelRect? TryAllocate(int spriteWidth, int spriteHeight)
        {
            int outerWidth = spriteWidth + (padding * 2);
            int outerHeight = spriteHeight + (padding * 2);
            for (int y = 0; y + outerHeight <= height; y++)
            {
                for (int x = 0; x + outerWidth <= width; x++)
                {
                    if (CountOccupied(x, y, outerWidth, outerHeight) != 0)
                    {
                        continue;
                    }

                    var outer = new PixelRect(x, y, outerWidth, outerHeight);
                    if (reserved.Any(r => r.Intersects(outer)))
                    {
                        continue;
                    }

                    reserved.Add(outer);
                    return new PixelRect(x + padding, y + padding, spriteWidth, spriteHeight);
                }
            }

            return null;
        }

        /// <summary>領域内の使用済みの画素数を、累積和の表（integral）から定数時間で求める。</summary>
        private int CountOccupied(int x, int y, int regionWidth, int regionHeight)
        {
            int stride = width + 1;
            int top = y * stride;
            int bottom = (y + regionHeight) * stride;
            return integral[bottom + x + regionWidth] - integral[top + x + regionWidth] - integral[bottom + x] + integral[top + x];
        }
    }
}
