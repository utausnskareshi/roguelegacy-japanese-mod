using System;
using System.Collections.Generic;

namespace RogueLegacyJa.Core.Imaging
{
    /// <summary>
    /// 文字入りの「プレート画像」（木札に見出しが書かれたもの）の各言語版から、文字のない背景を復元する。
    ///
    /// 考え方:
    ///   プレートの絵は全言語で共通で、上に描かれた文字だけが言語ごとに違う。
    ///   1. 各ピクセルで多数決を取り、おおよその背景を求める。
    ///   2. 各言語版について背景と大きく違う画素（＝文字とその影）を求め、少し膨らませて除外する。
    ///   3. 除外されなかった画素だけで、もう一度多数決を取る。
    ///   4. どの言語版でも文字に覆われていた画素は、周囲の画素から滑らかに補間する。
    ///
    /// 利用者の PC 上で、利用者のゲームファイルから日本語版の見出し画像を作るために使う
    /// （ゲームの画像そのものは配布物に含めない）。入力は変更しない純粋関数。
    /// </summary>
    public static class PlateReconstructor
    {
        /// <summary>位置合わせで試すずれ幅（±ピクセル）。</summary>
        private const int SearchRange = 4;

        /// <summary>多数決で「同じ値」とみなす、各チャンネルの差の上限。</summary>
        private const int ChannelTolerance = 3;

        /// <summary>おおよその背景と比べて「文字」とみなす、各チャンネルの差の下限。</summary>
        private const int TextDifferenceThreshold = 6;

        /// <summary>文字の範囲を膨らませる幅（影やにじみを含めるため）。</summary>
        private const int TextMaskRadius = 3;

        /// <summary>最初の多数決で採用に必要な票数。</summary>
        private const int RoughMinimumVotes = 3;

        /// <summary>穴埋めの平滑化を繰り返す回数。</summary>
        private const int FillIterations = 500;

        /// <summary>
        /// 文字のないプレート背景を復元する。
        /// </summary>
        /// <param name="reference">基準とする言語版（出力はこの画像と同じ大きさ・位置になる）。</param>
        /// <param name="others">ほかの言語版（同じプレートの絵に別の文字が描かれたもの）。</param>
        /// <exception cref="PatchException">言語版が少なすぎて復元できない場合。</exception>
        public static RgbaImage Reconstruct(RgbaImage reference, IReadOnlyList<RgbaImage> others)
        {
            if (reference == null)
            {
                throw new ArgumentNullException(nameof(reference));
            }

            if (others == null)
            {
                throw new ArgumentNullException(nameof(others));
            }

            if (others.Count + 1 < RoughMinimumVotes + 1)
            {
                throw new PatchException("見出し画像の背景を復元するには、少なくとも " + (RoughMinimumVotes + 1) + " 種類の言語版が必要です。");
            }

            var variants = new List<AlignedImage> { new AlignedImage(reference, 0, 0) };
            foreach (RgbaImage other in others)
            {
                variants.Add(Align(reference, other));
            }

            int width = reference.Width;
            int height = reference.Height;

            // 1) おおよその背景
            uint?[] rough = Vote(variants, width, height, null, RoughMinimumVotes);

            // 2) 各言語版の文字の範囲
            var masks = new List<bool[]>(variants.Count);
            foreach (AlignedImage variant in variants)
            {
                masks.Add(Dilate(FindText(variant, rough, width, height), width, height, TextMaskRadius));
            }

            // 3) 文字の範囲を除いた多数決（1 票でも採用）
            uint?[] clean = Vote(variants, width, height, masks, 1);

            // 4) 残った穴を補間する
            return new RgbaImage(width, height, FillHoles(clean, width, height));
        }

        /// <summary>基準画像に最もよく一致する位置へ、もう一方の画像をずらす量を求める。</summary>
        private static AlignedImage Align(RgbaImage reference, RgbaImage other)
        {
            // ずれなし (0, 0) を最初に評価し、同点ならそれを優先する
            int bestCount = CountMatches(reference, other, 0, 0);
            int bestX = 0;
            int bestY = 0;
            for (int dy = -SearchRange; dy <= SearchRange; dy++)
            {
                for (int dx = -SearchRange; dx <= SearchRange; dx++)
                {
                    int count = CountMatches(reference, other, dx, dy);
                    if (count > bestCount)
                    {
                        bestCount = count;
                        bestX = dx;
                        bestY = dy;
                    }
                }
            }

            return new AlignedImage(other, bestX, bestY);
        }

        /// <summary>基準画像の不透明な画素のうち、ずらした画像と完全に一致する画素の数（2 画素おきに数える）。</summary>
        private static int CountMatches(RgbaImage reference, RgbaImage other, int dx, int dy)
        {
            var aligned = new AlignedImage(other, dx, dy);
            int count = 0;
            for (int y = 0; y < reference.Height; y += 2)
            {
                for (int x = 0; x < reference.Width; x += 2)
                {
                    uint value = reference.GetPixel(x, y);
                    if ((value >> 24) != 0 && aligned.TryGetPixel(x, y, out uint sample) && sample == value)
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        /// <summary>
        /// 各画素で、近い値どうしの票が最も多い値を選ぶ。票数が足りない画素は null。
        /// </summary>
        /// <param name="masks">言語版ごとの除外範囲（null なら除外しない）。</param>
        private static uint?[] Vote(List<AlignedImage> variants, int width, int height, List<bool[]>? masks, int minimumVotes)
        {
            var result = new uint?[width * height];
            var samples = new uint[variants.Count];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = (y * width) + x;
                    int sampleCount = 0;
                    for (int k = 0; k < variants.Count; k++)
                    {
                        if ((masks == null || !masks[k][index]) && variants[k].TryGetPixel(x, y, out uint sample))
                        {
                            samples[sampleCount++] = sample;
                        }
                    }

                    uint best = 0;
                    int bestVotes = 0;
                    for (int i = 0; i < sampleCount; i++)
                    {
                        int votes = 0;
                        for (int j = 0; j < sampleCount; j++)
                        {
                            if (IsClose(samples[i], samples[j], ChannelTolerance))
                            {
                                votes++;
                            }
                        }

                        if (votes > bestVotes)
                        {
                            best = samples[i];
                            bestVotes = votes;
                        }
                    }

                    if (bestVotes >= minimumVotes)
                    {
                        result[index] = best;
                    }
                }
            }

            return result;
        }

        /// <summary>おおよその背景と大きく違う画素（文字やその影）を求める。</summary>
        private static bool[] FindText(AlignedImage variant, uint?[] rough, int width, int height)
        {
            var text = new bool[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = (y * width) + x;
                    uint? background = rough[index];
                    text[index] = !variant.TryGetPixel(x, y, out uint sample) ||
                                  background == null ||
                                  !IsClose(sample, background.Value, TextDifferenceThreshold);
                }
            }

            return text;
        }

        /// <summary>真の画素の範囲を、上下左右に radius 画素ずつ膨らませる。</summary>
        private static bool[] Dilate(bool[] source, int width, int height, int radius)
        {
            var horizontal = new bool[source.Length];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (!source[(y * width) + x])
                    {
                        continue;
                    }

                    for (int xx = Math.Max(0, x - radius); xx <= Math.Min(width - 1, x + radius); xx++)
                    {
                        horizontal[(y * width) + xx] = true;
                    }
                }
            }

            var result = new bool[source.Length];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (!horizontal[(y * width) + x])
                    {
                        continue;
                    }

                    for (int yy = Math.Max(0, y - radius); yy <= Math.Min(height - 1, y + radius); yy++)
                    {
                        result[(yy * width) + x] = true;
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// 値のない画素（穴）を補間して、ピクセル列を作る。
        /// まず同じ行の左右の画素から直線補間し、その後、上下左右の平均で何度もならして継ぎ目をなくす。
        /// </summary>
        private static byte[] FillHoles(uint?[] pixels, int width, int height)
        {
            var values = new float[width * height * 4];
            var isHole = new bool[width * height];
            var holes = new List<int>();
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].HasValue)
                {
                    uint value = pixels[i].GetValueOrDefault();
                    for (int channel = 0; channel < 4; channel++)
                    {
                        values[(i * 4) + channel] = (value >> (channel * 8)) & 0xFF;
                    }
                }
                else
                {
                    isHole[i] = true;
                    holes.Add(i);
                }
            }

            InitializeHolesByRow(values, isHole, width, height);

            // ガウス・ザイデル法で、穴の画素を上下左右の平均に近づける（ラプラス方程式の近似解）
            for (int iteration = 0; iteration < FillIterations; iteration++)
            {
                foreach (int index in holes)
                {
                    int x = index % width;
                    int y = index / width;
                    int neighborCount = 0;
                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    AddNeighbor(values, x - 1, y, width, height, ref neighborCount, ref r, ref g, ref b, ref a);
                    AddNeighbor(values, x + 1, y, width, height, ref neighborCount, ref r, ref g, ref b, ref a);
                    AddNeighbor(values, x, y - 1, width, height, ref neighborCount, ref r, ref g, ref b, ref a);
                    AddNeighbor(values, x, y + 1, width, height, ref neighborCount, ref r, ref g, ref b, ref a);
                    if (neighborCount > 0)
                    {
                        values[index * 4] = r / neighborCount;
                        values[(index * 4) + 1] = g / neighborCount;
                        values[(index * 4) + 2] = b / neighborCount;
                        values[(index * 4) + 3] = a / neighborCount;
                    }
                }
            }

            var result = new byte[width * height * 4];
            for (int i = 0; i < pixels.Length; i++)
            {
                int alpha = ToByte(values[(i * 4) + 3]);
                result[(i * 4) + 3] = (byte)alpha;
                for (int channel = 0; channel < 3; channel++)
                {
                    // 乗算済みアルファでは色の値がアルファを超えてはならない
                    result[(i * 4) + channel] = (byte)Math.Min(alpha, ToByte(values[(i * 4) + channel]));
                }
            }

            return result;
        }

        /// <summary>穴の初期値を、同じ行の左右にある最も近い既知の画素から直線補間して決める。</summary>
        private static void InitializeHolesByRow(float[] values, bool[] isHole, int width, int height)
        {
            for (int y = 0; y < height; y++)
            {
                int x = 0;
                while (x < width)
                {
                    if (!isHole[(y * width) + x])
                    {
                        x++;
                        continue;
                    }

                    int start = x;
                    while (x < width && isHole[(y * width) + x])
                    {
                        x++;
                    }

                    int left = start - 1;
                    int right = x;
                    for (int fill = start; fill < x; fill++)
                    {
                        for (int channel = 0; channel < 4; channel++)
                        {
                            float leftValue = left >= 0 ? values[(((y * width) + left) * 4) + channel] : float.NaN;
                            float rightValue = right < width ? values[(((y * width) + right) * 4) + channel] : float.NaN;
                            float value;
                            if (float.IsNaN(leftValue) && float.IsNaN(rightValue))
                            {
                                value = 0f;
                            }
                            else if (float.IsNaN(leftValue))
                            {
                                value = rightValue;
                            }
                            else if (float.IsNaN(rightValue))
                            {
                                value = leftValue;
                            }
                            else
                            {
                                float t = (float)(fill - left) / (right - left);
                                value = leftValue + ((rightValue - leftValue) * t);
                            }

                            values[(((y * width) + fill) * 4) + channel] = value;
                        }
                    }
                }
            }
        }

        /// <summary>近傍の画素が画像の範囲内なら、その RGBA を合計に加えて数を 1 増やす（範囲外は無視する）。</summary>
        private static void AddNeighbor(float[] values, int x, int y, int width, int height, ref int count, ref float r, ref float g, ref float b, ref float a)
        {
            if (x < 0 || y < 0 || x >= width || y >= height)
            {
                return;
            }

            int offset = ((y * width) + x) * 4;
            r += values[offset];
            g += values[offset + 1];
            b += values[offset + 2];
            a += values[offset + 3];
            count++;
        }

        /// <summary>値を四捨五入し、0〜255 の範囲に収める。</summary>
        private static int ToByte(float value)
        {
            return (int)Math.Max(0f, Math.Min(255f, (float)Math.Round(value)));
        }

        /// <summary>2 つの画素の各チャンネルの差が、すべて許容範囲内かどうか。</summary>
        private static bool IsClose(uint a, uint b, int tolerance)
        {
            for (int shift = 0; shift < 32; shift += 8)
            {
                int difference = (int)((a >> shift) & 0xFF) - (int)((b >> shift) & 0xFF);
                if (difference > tolerance || difference < -tolerance)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>基準画像の座標系に合わせてずらした画像。</summary>
        private sealed class AlignedImage
        {
            private readonly RgbaImage image;
            private readonly int offsetX;
            private readonly int offsetY;

            /// <summary>画像と、基準画像の座標でのその画像の左上の位置を指定して作る。</summary>
            public AlignedImage(RgbaImage image, int offsetX, int offsetY)
            {
                this.image = image;
                this.offsetX = offsetX;
                this.offsetY = offsetY;
            }

            /// <summary>基準画像の座標 (x, y) に重なる画素を返す。範囲外なら false。</summary>
            public bool TryGetPixel(int x, int y, out uint value)
            {
                int sourceX = x - offsetX;
                int sourceY = y - offsetY;
                if (sourceX < 0 || sourceY < 0 || sourceX >= image.Width || sourceY >= image.Height)
                {
                    value = 0;
                    return false;
                }

                value = image.GetPixel(sourceX, sourceY);
                return true;
            }
        }
    }
}
