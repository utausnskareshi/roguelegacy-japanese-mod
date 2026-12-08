using System;

namespace RogueLegacyJa.Core.Xnb
{
    /// <summary>ピクセル単位の矩形（左上座標と大きさ）。不変の値型。</summary>
    public readonly struct PixelRect : IEquatable<PixelRect>
    {
        /// <summary>左上座標と大きさを指定して作成する。</summary>
        public PixelRect(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        /// <summary>左端の X 座標。</summary>
        public int X { get; }

        /// <summary>上端の Y 座標。</summary>
        public int Y { get; }

        /// <summary>幅。</summary>
        public int Width { get; }

        /// <summary>高さ。</summary>
        public int Height { get; }

        /// <summary>右端の次の X 座標。</summary>
        public int Right => X + Width;

        /// <summary>下端の次の Y 座標。</summary>
        public int Bottom => Y + Height;

        /// <summary>2 つの矩形が重なるかどうか。</summary>
        public bool Intersects(PixelRect other)
        {
            return X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;
        }

        /// <inheritdoc />
        public bool Equals(PixelRect other)
        {
            return X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;
        }

        /// <inheritdoc />
        public override bool Equals(object? obj)
        {
            return obj is PixelRect other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = X;
                hash = (hash * 397) ^ Y;
                hash = (hash * 397) ^ Width;
                hash = (hash * 397) ^ Height;
                return hash;
            }
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return "(" + X + "," + Y + " " + Width + "x" + Height + ")";
        }
    }
}
