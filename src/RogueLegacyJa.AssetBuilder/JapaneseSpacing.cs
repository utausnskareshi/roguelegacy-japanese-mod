using System;

namespace RogueLegacyJa.AssetBuilder;

/// <summary>字間を詰めた結果（左余白と文字送り）。</summary>
/// <param name="LeftBearing">ペン位置から字面の左端までの距離。</param>
/// <param name="Advance">文字送り。</param>
internal readonly record struct SpacingResult(float LeftBearing, float Advance);

/// <summary>
/// 和文の字間（文字送り）を決める規則。
///
/// 和文フォントの仮名や句読点は「全角」幅で、字面の左右に大きな余白を持つ。
/// このゲームの画面は欧文の長さを前提に作られているため、そのままでは日本語がはみ出しやすい。
/// そこで、字面の左右の余白が目標値より大きい文字に限って余白を詰める（プロポーショナル仮名に近い処理）。
/// 漢字は全角のまま変えない。
/// </summary>
internal static class JapaneseSpacing
{
    /// <summary>仮名の左右に残す余白（文字の大きさに対する割合）。</summary>
    private const float KanaSide = 0.065f;

    /// <summary>句読点・括弧の「字面がある側」に残す余白。</summary>
    private const float PunctuationInkSide = 0.05f;

    /// <summary>句読点・括弧の「空いている側」に残す余白。</summary>
    private const float PunctuationOpenSide = 0.20f;

    /// <summary>中黒・コロン・感嘆符などの左右に残す余白。</summary>
    private const float SymbolSide = 0.11f;

    private const string ClosingPunctuation = "、。，．」』）】〕｝］》〉";
    private const string OpeningPunctuation = "「『（【〔｛［《〈";
    private const string CenteredSymbols = "・：；！？";

    /// <summary>
    /// 1 文字の左余白と文字送りを計算する（純粋関数）。
    /// </summary>
    /// <param name="c">対象の文字。</param>
    /// <param name="inkLeft">フォント本来の、原点から字面の左端までの距離。</param>
    /// <param name="inkWidth">字面の幅。</param>
    /// <param name="naturalAdvance">フォント本来の文字送り。</param>
    /// <param name="emSize">文字の大きさ（ピクセル）。</param>
    /// <param name="tightness">詰め具合（0 = 詰めない、1 = 目標の余白まで詰める）。</param>
    public static SpacingResult Compute(char c, float inkLeft, float inkWidth, float naturalAdvance, float emSize, float tightness)
    {
        float naturalRight = naturalAdvance - inkLeft - inkWidth;
        (float targetLeft, float targetRight)? targets = GetTargets(c, emSize);
        if (targets == null || tightness <= 0f)
        {
            return new SpacingResult(inkLeft, naturalAdvance);
        }

        float t = Math.Min(1f, tightness);
        float left = Tighten(inkLeft, targets.Value.targetLeft, t);
        float right = Tighten(naturalRight, targets.Value.targetRight, t);
        return new SpacingResult(left, left + inkWidth + right);
    }

    /// <summary>文字の種類ごとの目標余白（左, 右）を返す。詰めない文字は null。</summary>
    private static (float Left, float Right)? GetTargets(char c, float emSize)
    {
        if (ClosingPunctuation.IndexOf(c) >= 0)
        {
            return (PunctuationInkSide * emSize, PunctuationOpenSide * emSize);
        }

        if (OpeningPunctuation.IndexOf(c) >= 0)
        {
            return (PunctuationOpenSide * emSize, PunctuationInkSide * emSize);
        }

        if (CenteredSymbols.IndexOf(c) >= 0)
        {
            return (SymbolSide * emSize, SymbolSide * emSize);
        }

        bool isHiragana = c >= 0x3041 && c <= 0x3096;
        bool isKatakana = c >= 0x30A1 && c <= 0x30FA;
        bool isProlongedSound = c == 'ー';
        if (isHiragana || isKatakana || isProlongedSound)
        {
            return (KanaSide * emSize, KanaSide * emSize);
        }

        return null;
    }

    /// <summary>余白が目標より大きいときだけ、目標へ向けて詰める（広げることはしない）。</summary>
    private static float Tighten(float natural, float target, float tightness)
    {
        return natural > target ? natural + ((target - natural) * tightness) : natural;
    }
}
