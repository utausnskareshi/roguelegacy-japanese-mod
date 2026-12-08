using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RogueLegacyJa.AssetBuilder;

/// <summary>
/// フォントに収録する文字の集合を組み立てる。
///
/// 収録するのは次の和集合:
///   1. 元の中国語フォントが持っていた欧文・キリル文字など（スタッフロールの人名などに必要）
///   2. ひらがな・カタカナ・全角記号
///   3. JIS 第 1 水準漢字（利用者が翻訳を書き換えたときにも文字が欠けにくいようにするため）
///   4. 翻訳ファイルと名前の対応表で実際に使われている文字（どのフォントにもなければ生成を失敗させる）
/// </summary>
internal static class Charset
{
    /// <summary>フォントに収録されていない文字の代わりに表示する文字（□）。</summary>
    public const char DefaultCharacter = '□';

    /// <summary>
    /// テキストファイル（翻訳・名前の対応表など）で実際に使われている文字を集める。
    /// # で始まる行はファイルの説明コメントで、ゲーム中には表示されないため文字を拾わない。
    /// 制御文字（区切りのタブなど）と BOM は文字として数えない。
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// フォントに収録できない文字（サロゲートペアで表す文字・私用領域の文字）が使われている場合。
    /// 以前は黙って読み飛ばしていたため、ゲームでは □ と表示されるまで気付けなかった。
    /// </exception>
    public static ISet<char> CollectUsed(IEnumerable<string> textFiles)
    {
        var used = new SortedSet<char>();
        var problems = new List<string>();
        foreach (string path in textFiles)
        {
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
            {
                string line = lines[lineIndex];
                if (line.TrimStart('﻿').StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                for (int i = 0; i < line.Length; i++)
                {
                    char c = line[i];
                    if (c < 0x20 || c == 0x7F || c == '﻿')
                    {
                        continue;
                    }

                    if (char.IsSurrogate(c) || (c >= 0xE000 && c <= 0xF8FF))
                    {
                        // サロゲートペアは 1 文字として報告する（対になっていない半端なサロゲートはそのまま）
                        int codePoint = char.IsHighSurrogate(c) && i + 1 < line.Length && char.IsLowSurrogate(line[i + 1])
                            ? char.ConvertToUtf32(c, line[++i])
                            : c;
                        problems.Add(Path.GetFileName(path) + " の " + (lineIndex + 1) + " 行目: U+" + codePoint.ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
                        continue;
                    }

                    used.Add(c);
                }
            }
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                "フォントに収録できない文字（絵文字などサロゲートペアで表す文字、私用領域の文字）が使われています。別の文字に置き換えてください:" +
                Environment.NewLine + string.Join(Environment.NewLine, problems));
        }

        return used;
    }

    /// <summary>
    /// 収録文字の集合を作る（文字コード順）。
    /// </summary>
    /// <param name="usedCharacters">実際に使われている文字（<see cref="CollectUsed"/> で集めたもの）。</param>
    public static IReadOnlyList<char> Build(IEnumerable<char> usedCharacters)
    {
        var characters = new SortedSet<char>();

        AddRange(characters, 0x0020, 0x007E); // ASCII
        AddRange(characters, 0x00A0, 0x00FF); // Latin-1（フランス語・ドイツ語などの人名用）
        AddRange(characters, 0x0100, 0x017F); // Latin Extended-A（ポーランド語などの人名用）
        AddRange(characters, 0x0400, 0x045F); // キリル文字
        AddRange(characters, 0x2010, 0x2027); // ダッシュ・引用符・三点リーダーなど
        AddRange(characters, 0x2030, 0x203B); // ‰ ′ ″ ※ など
        AddRange(characters, 0x3000, 0x303F); // 和文の句読点・括弧
        AddRange(characters, 0x3041, 0x3096); // ひらがな
        AddRange(characters, 0x3099, 0x309F); // 濁点・繰り返し記号
        AddRange(characters, 0x30A0, 0x30FF); // カタカナ
        AddRange(characters, 0xFF01, 0xFF5E); // 全角英数・記号
        AddRange(characters, 0xFFE0, 0xFFE5); // 全角の通貨記号など

        foreach (char c in "←↑→↓⇒⇔■□▲△▼▽◆◇○◎●★☆♪♥♡♠♣♦×÷±∞≠≦≧℃")
        {
            characters.Add(c);
        }

        foreach (char c in JisLevel1Kanji())
        {
            characters.Add(c);
        }

        foreach (char c in usedCharacters)
        {
            characters.Add(c);
        }

        characters.Add(DefaultCharacter);
        return characters.ToList();
    }

    /// <summary>
    /// JIS X 0208 の第 1 水準漢字（2,965 字）を列挙する。
    /// 一覧表を持たずに、Shift_JIS の該当範囲（0x889F〜0x9872）を復号して求める。
    /// </summary>
    private static IEnumerable<char> JisLevel1Kanji()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding shiftJis = Encoding.GetEncoding(
            932, EncoderFallback.ExceptionFallback, new DecoderReplacementFallback(string.Empty));

        var bytes = new byte[2];
        for (int lead = 0x88; lead <= 0x98; lead++)
        {
            for (int trail = 0x40; trail <= 0xFC; trail++)
            {
                if (trail == 0x7F)
                {
                    continue;
                }

                int code = (lead << 8) | trail;
                if (code < 0x889F || code > 0x9872)
                {
                    continue;
                }

                bytes[0] = (byte)lead;
                bytes[1] = (byte)trail;
                string decoded = shiftJis.GetString(bytes);
                if (decoded.Length == 1 && decoded[0] >= 0x4E00 && decoded[0] <= 0x9FFF)
                {
                    yield return decoded[0];
                }
            }
        }
    }

    /// <summary>first から last まで（両端を含む）の文字コードの文字をすべて加える。</summary>
    private static void AddRange(SortedSet<char> characters, int first, int last)
    {
        for (int code = first; code <= last; code++)
        {
            characters.Add((char)code);
        }
    }
}
