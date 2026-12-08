using System;
using System.IO;
using System.Text;

namespace RogueLegacyJa.Core.Xnb
{
    /// <summary>
    /// XNB（XNA / FNA のコンテンツ形式）の共通定数と、読み書きの補助関数。
    /// このツールが扱うのは「Windows 向け・バージョン 5・非圧縮」の XNB のみ。
    /// </summary>
    internal static class XnbFormat
    {
        /// <summary>ヘッダー先頭の識別子 "XNB"。</summary>
        public static readonly byte[] Magic = { (byte)'X', (byte)'N', (byte)'B' };

        /// <summary>対象プラットフォーム（'w' = Windows）。</summary>
        public const byte PlatformWindows = (byte)'w';

        /// <summary>XNA 4.0 の形式バージョン。</summary>
        public const byte Version = 5;

        /// <summary>フラグのうち「LZX 圧縮」を表すビット。</summary>
        public const byte FlagCompressedLzx = 0x80;

        /// <summary>フラグのうち「LZ4 圧縮」を表すビット（FNA / MonoGame 拡張）。</summary>
        public const byte FlagCompressedLz4 = 0x40;

        /// <summary>ヘッダー（識別子 3 + プラットフォーム 1 + バージョン 1 + フラグ 1 + ファイルサイズ 4）の長さ。</summary>
        public const int HeaderLength = 10;

        /// <summary>SurfaceFormat.Color（1 ピクセル 4 バイト、RGBA の順、乗算済みアルファ）。</summary>
        public const int SurfaceFormatColor = 0;

        /// <summary>SurfaceFormat.Dxt3（4×4 ピクセルを 16 バイトに圧縮。アルファは 4 ビット）。</summary>
        public const int SurfaceFormatDxt3 = 5;

        /// <summary>
        /// ヘッダーを検証し、非圧縮の Windows 向け XNB でなければ例外を投げる。
        /// </summary>
        /// <param name="data">ファイル全体。</param>
        /// <param name="displayName">エラーメッセージに出すファイル名。</param>
        public static void ValidateHeader(byte[] data, string displayName)
        {
            if (data.Length < HeaderLength || data[0] != Magic[0] || data[1] != Magic[1] || data[2] != Magic[2])
            {
                throw new PatchException(displayName + " は XNB 形式のファイルではありません。");
            }

            if (data[3] != PlatformWindows || data[4] != Version)
            {
                throw new PatchException(displayName + " は対応していない XNB です（プラットフォームまたはバージョンが想定と異なります）。");
            }

            if ((data[5] & (FlagCompressedLzx | FlagCompressedLz4)) != 0)
            {
                throw new PatchException(displayName + " は圧縮された XNB のため、このツールでは扱えません。");
            }

            uint declaredSize = BitConverter.ToUInt32(data, 6);
            if (declaredSize != (uint)data.Length)
            {
                throw new PatchException(displayName + " のサイズ情報が実際のファイルサイズと一致しません（ファイルが壊れている可能性があります）。");
            }
        }

        /// <summary>7 ビット可変長整数を読み、読み取り位置を進める。</summary>
        public static int Read7BitEncodedInt(byte[] data, ref int position)
        {
            int result = 0;
            int shift = 0;
            while (true)
            {
                if (position >= data.Length || shift > 28)
                {
                    throw new PatchException("XNB の可変長整数を読み取れませんでした（ファイルが壊れている可能性があります）。");
                }

                byte b = data[position++];
                result |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0)
                {
                    return result;
                }

                shift += 7;
            }
        }

        /// <summary>7 ビット可変長整数を書き込む。</summary>
        public static void Write7BitEncodedInt(BinaryWriter writer, int value)
        {
            uint remaining = (uint)value;
            while (remaining >= 0x80)
            {
                writer.Write((byte)(remaining | 0x80));
                remaining >>= 7;
            }

            writer.Write((byte)remaining);
        }

        /// <summary>
        /// 型リーダー一覧（名前とバージョンの組）と共有リソース数を読み飛ばし、
        /// ルートオブジェクトの先頭位置を返す。
        /// </summary>
        /// <param name="data">ファイル全体。</param>
        /// <param name="firstReaderName">最初の型リーダー名（ルートオブジェクトの種類の確認用）。</param>
        public static int SkipReaderTable(byte[] data, out string firstReaderName)
        {
            int position = HeaderLength;
            int readerCount = Read7BitEncodedInt(data, ref position);
            firstReaderName = string.Empty;
            for (int i = 0; i < readerCount; i++)
            {
                int nameLength = Read7BitEncodedInt(data, ref position);
                // 5 バイト目まで使った可変長整数は負の値にもなり、大きな値では position + nameLength が桁あふれするため、
                // 引き算の形で「残りのバイト数に収まるか」を確かめる（壊れたファイルで ArgumentOutOfRangeException にしない）
                if (nameLength < 0 || nameLength > data.Length - position - 4)
                {
                    throw new PatchException("XNB の型リーダー一覧を読み取れませんでした（ファイルが壊れている可能性があります）。");
                }

                if (i == 0)
                {
                    firstReaderName = Encoding.UTF8.GetString(data, position, nameLength);
                }

                position += nameLength + 4; // 名前 + バージョン (int32)
            }

            Read7BitEncodedInt(data, ref position); // 共有リソース数
            return position;
        }
    }
}
