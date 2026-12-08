using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SkiaSharp;

namespace RogueLegacyJa.AssetBuilder;

/// <summary>フォント生成の設定値。不変。</summary>
/// <param name="JapaneseFontPath">和文（仮名・漢字・全角記号）と欧文の描画に使うフォント。</param>
/// <param name="FallbackFontPath">和文フォントにない文字（一部の欧文など）に使うフォント。省略可。</param>
/// <param name="LatinEmSize">欧文・数字の大きさ（ピクセル）。ゲームは「0」の幅を文字サイズの基準にする。</param>
/// <param name="JapaneseEmSize">和文の大きさ（ピクセル）。欧文より小さくすると、同じ文字サイズ指定でも和文が詰まって表示される。</param>
/// <param name="BaselineY">行の上端からベースラインまでの距離。</param>
/// <param name="LineSpacing">行送り。</param>
/// <param name="CellHeight">1 行の高さとして申告する値。</param>
/// <param name="Tightness">仮名・約物の字間の詰め具合（0 = 全角のまま、1 = 目標の余白まで詰める）。</param>
/// <param name="AtlasWidth">アトラス画像の幅。</param>
internal sealed record FontBuildOptions(
    string JapaneseFontPath,
    string? FallbackFontPath,
    float LatinEmSize,
    float JapaneseEmSize,
    int BaselineY,
    int LineSpacing,
    int CellHeight,
    float Tightness,
    int AtlasWidth);

/// <summary>
/// TrueType / OpenType フォントから、ゲーム用ビットマップフォントの素材
/// （アトラス画像の PNG と、文字情報のタブ区切りテキスト）を生成する。
/// </summary>
internal static class FontAtlasGenerator
{
    /// <summary>絵の周囲に付ける透明な縁（拡大縮小時に隣の文字がにじまないようにする）。</summary>
    private const int Border = 1;

    /// <summary>アトラス内で文字どうしを離す間隔。</summary>
    private const int Gap = 1;

    /// <summary>1 文字ぶんの描画・配置計画。不変。</summary>
    /// <param name="Character">対象の文字。</param>
    /// <param name="Font">描画に使うフォント。null なら絵のない文字（空白）。</param>
    /// <param name="DrawInkLeft">フォント本来の原点から見た絵の左端（描画位置の計算用）。</param>
    /// <param name="InkTop">ベースラインから見た絵の上端（上方向が負）。</param>
    /// <param name="InkWidth">絵の幅。</param>
    /// <param name="InkHeight">絵の高さ。</param>
    /// <param name="LayoutInkLeft">文字を並べるときの、ペン位置から絵の左端までの距離（字間を詰めた後の値）。</param>
    /// <param name="Advance">文字送り。</param>
    private sealed record GlyphPlan(
        char Character,
        SKFont? Font,
        int DrawInkLeft,
        int InkTop,
        int InkWidth,
        int InkHeight,
        int LayoutInkLeft,
        float Advance);

    /// <summary>
    /// フォント素材を生成してファイルへ書き出す。
    /// </summary>
    /// <param name="options">生成の設定。</param>
    /// <param name="characters">収録する文字（どのフォントにもない文字は収録せず、要約の missing に挙げる）。</param>
    /// <param name="required">訳文などで実際に使われている文字。どのフォントにもなければ、ファイルを書き出す前に失敗させる。</param>
    /// <param name="pngPath">文字画像の出力先。</param>
    /// <param name="metricsPath">文字情報の出力先。</param>
    /// <returns>生成結果の要約（ログ表示用）。</returns>
    /// <exception cref="InvalidOperationException">必要な文字がフォントにない場合。</exception>
    public static string Generate(FontBuildOptions options, IReadOnlyList<char> characters, ISet<char> required, string pngPath, string metricsPath)
    {
        using SKTypeface japanese = LoadTypeface(options.JapaneseFontPath);
        using SKTypeface? fallback = options.FallbackFontPath == null ? null : LoadTypeface(options.FallbackFontPath);

        using SKFont japaneseWide = CreateFont(japanese, options.JapaneseEmSize);
        using SKFont japaneseLatin = CreateFont(japanese, options.LatinEmSize);
        using SKFont? fallbackLatin = fallback == null ? null : CreateFont(fallback, options.LatinEmSize);

        var plans = new List<GlyphPlan>();
        var missing = new List<char>();
        foreach (char c in characters)
        {
            bool wide = IsJapaneseScale(c);
            SKFont? font = SelectFont(c, wide ? japaneseWide : japaneseLatin, fallbackLatin);
            if (font == null)
            {
                missing.Add(c);
                continue;
            }

            plans.Add(PlanGlyph(c, font, wide, options));
        }

        if (!plans.Any(p => p.Character == '0') || !plans.Any(p => p.Character == ' '))
        {
            throw new InvalidOperationException("フォントに「0」または半角スペースが含まれていません。ゲームが文字サイズを計算できなくなります。");
        }

        if (!plans.Any(p => p.Character == Charset.DefaultCharacter))
        {
            throw new InvalidOperationException("フォントに既定の文字 (U+25A1) が含まれていません。");
        }

        // 訳文などで使っている文字がどのフォントにもないと、ゲームでは □ と表示される。配布する前に気付けるよう失敗させる
        // （収録範囲として加えただけの文字は、なくても困らないため要約に挙げるだけにする）
        List<char> missingRequired = missing.Where(required.Contains).ToList();
        if (missingRequired.Count > 0)
        {
            throw new InvalidOperationException(
                "訳文または名前の対応表で使っている文字が、どのフォントにもありません（ゲームでは □ と表示されます）。別の文字に置き換えてください: " +
                string.Join("、", missingRequired.Select(c => c + " (U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture) + ")")));
        }

        // 高さの大きい順に棚へ詰める（単純な棚詰め法）。同じ入力なら必ず同じ配置になる。
        List<GlyphPlan> ordered = plans
            .OrderByDescending(p => p.InkHeight)
            .ThenBy(p => p.Character)
            .ToList();
        var positions = new Dictionary<char, SKPointI>();
        int cursorX = Gap;
        int cursorY = Gap;
        int shelfHeight = 0;
        foreach (GlyphPlan plan in ordered)
        {
            int cellWidth = plan.InkWidth + (Border * 2);
            int cellHeight = plan.InkHeight + (Border * 2);
            if (cursorX + cellWidth + Gap > options.AtlasWidth)
            {
                cursorX = Gap;
                cursorY += shelfHeight + Gap;
                shelfHeight = 0;
            }

            positions[plan.Character] = new SKPointI(cursorX, cursorY);
            cursorX += cellWidth + Gap;
            shelfHeight = Math.Max(shelfHeight, cellHeight);
        }

        int usedHeight = cursorY + shelfHeight + Gap;
        int atlasHeight = NextPowerOfTwo(usedHeight);

        using var bitmap = new SKBitmap(new SKImageInfo(options.AtlasWidth, atlasHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = SKColors.White, IsAntialias = true })
        {
            canvas.Clear(SKColors.Transparent);
            foreach (GlyphPlan plan in ordered)
            {
                if (plan.Font == null)
                {
                    continue;
                }

                SKPointI cell = positions[plan.Character];
                // セルの外へはみ出さないよう切り抜いたうえで、絵の左上がセルの縁の内側に来る位置へ描く
                canvas.Save();
                canvas.ClipRect(SKRect.Create(cell.X, cell.Y, plan.InkWidth + (Border * 2), plan.InkHeight + (Border * 2)));
                canvas.DrawText(
                    plan.Character.ToString(),
                    cell.X + Border - plan.DrawInkLeft,
                    cell.Y + Border - plan.InkTop,
                    plan.Font,
                    paint);
                canvas.Restore();
            }
        }

        WritePng(bitmap, pngPath);
        WriteMetrics(options, plans, positions, metricsPath);

        var summary = new StringBuilder();
        summary.Append(CultureInfo.InvariantCulture, $"glyphs={plans.Count} atlas={options.AtlasWidth}x{atlasHeight} usedHeight={usedHeight}");
        GlyphPlan zero = plans.First(p => p.Character == '0');
        summary.Append(CultureInfo.InvariantCulture, $" zeroAdvance={zero.Advance}");
        if (missing.Count > 0)
        {
            summary.Append(" missing=").Append(string.Join(",", missing.Select(c => "U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture))));
        }

        return summary.ToString();
    }

    /// <summary>指定したフォントが各文字の字形を持っているかを調べ、持っていない文字コードを返す（調査用）。</summary>
    public static IReadOnlyList<int> FindMissing(string fontPath, IEnumerable<int> codePoints)
    {
        using SKTypeface typeface = LoadTypeface(fontPath);
        return codePoints.Where(cp => typeface.GetGlyph(cp) == 0).ToList();
    }

    /// <summary>フォントファイルを読み込む。見つからなければ FileNotFoundException、フォントとして読めなければ InvalidOperationException。</summary>
    private static SKTypeface LoadTypeface(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("フォントファイルが見つかりません: " + path, path);
        }

        return SKTypeface.FromFile(path) ?? throw new InvalidOperationException("フォントを読み込めませんでした: " + path);
    }

    /// <summary>アトラスに描くためのフォントを作る。字形の位置と幅を正確にするため、ヒンティングなし・サブピクセル配置・線形メトリクスにする。</summary>
    private static SKFont CreateFont(SKTypeface typeface, float size)
    {
        return new SKFont(typeface, size)
        {
            Edging = SKFontEdging.Antialias,
            Hinting = SKFontHinting.None,
            Subpixel = true,
            LinearMetrics = true,
        };
    }

    /// <summary>その文字の字形を持つフォントを選ぶ。どれにもなければ null。</summary>
    private static SKFont? SelectFont(char c, SKFont primary, SKFont? fallback)
    {
        if (primary.Typeface.GetGlyph(c) != 0)
        {
            return primary;
        }

        if (fallback != null && fallback.Typeface.GetGlyph(c) != 0)
        {
            return fallback;
        }

        return null;
    }

    /// <summary>和文の大きさで描く文字かどうか（仮名・漢字・全角記号・矢印や図形の記号など）。</summary>
    private static bool IsJapaneseScale(char c)
    {
        return c >= 0x2E80 || (c >= 0x2190 && c <= 0x2BFF) || c == '※';
    }

    /// <summary>1 文字ぶんの絵の範囲と文字送りを決める。</summary>
    private static GlyphPlan PlanGlyph(char c, SKFont font, bool wide, FontBuildOptions options)
    {
        ushort[] glyphs = { font.Typeface.GetGlyph(c) };
        float naturalAdvance = font.MeasureText(glyphs, out SKRect bounds);

        if (bounds.Width <= 0f || bounds.Height <= 0f)
        {
            // 空白類: 絵はなく、文字送りだけを持つ
            return new GlyphPlan(c, null, 0, 0, 0, 0, 0, MathF.Max(1f, MathF.Round(naturalAdvance)));
        }

        int inkLeft = (int)MathF.Floor(bounds.Left);
        int inkTop = (int)MathF.Floor(bounds.Top);
        int inkWidth = (int)MathF.Ceiling(bounds.Right) - inkLeft;
        int inkHeight = (int)MathF.Ceiling(bounds.Bottom) - inkTop;

        if (!wide)
        {
            return new GlyphPlan(c, font, inkLeft, inkTop, inkWidth, inkHeight, inkLeft, MathF.Round(naturalAdvance));
        }

        // 和文: 字面の左右の余白を詰めて、文字送りと絵の位置を決め直す
        SpacingResult spacing = JapaneseSpacing.Compute(
            c, bounds.Left, bounds.Width, naturalAdvance, options.JapaneseEmSize, options.Tightness);
        float subPixelShift = bounds.Left - inkLeft; // 絵を整数位置に置いたぶんのずれ
        int layoutInkLeft = (int)MathF.Round(spacing.LeftBearing - subPixelShift);
        return new GlyphPlan(c, font, inkLeft, inkTop, inkWidth, inkHeight, layoutInkLeft, MathF.Round(spacing.Advance));
    }

    /// <summary>画像を PNG として保存する（出力先のフォルダーがなければ作る）。</summary>
    private static void WritePng(SKBitmap bitmap, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        using FileStream stream = File.Create(path);
        data.SaveTo(stream);
    }

    /// <summary>文字情報をタブ区切りテキストとして書き出す（書式は Core の FontAtlasFile を参照）。</summary>
    private static void WriteMetrics(FontBuildOptions options, List<GlyphPlan> plans, Dictionary<char, SKPointI> positions, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var text = new StringBuilder();
        text.Append("# RogueLegacyJa bitmap font metrics\n");
        text.Append("# codepoint\tx\ty\twidth\theight\toffsetX\toffsetY\tleft\tadvanceWidth\tright\n");
        text.Append(CultureInfo.InvariantCulture, $"@lineSpacing\t{options.LineSpacing}\n");
        text.Append(CultureInfo.InvariantCulture, $"@cellHeight\t{options.CellHeight}\n");
        text.Append(CultureInfo.InvariantCulture, $"@defaultChar\t{(int)Charset.DefaultCharacter:X4}\n");

        foreach (GlyphPlan plan in plans.OrderBy(p => p.Character))
        {
            SKPointI cell = positions[plan.Character];
            bool blank = plan.Font == null;
            int width = blank ? 1 : plan.InkWidth + (Border * 2);
            int height = blank ? 1 : plan.InkHeight + (Border * 2);

            // 文字送りを「左余白 + 絵の幅 + 右余白」に分解する（絵のない文字は右余白だけで送る）
            float left = blank ? 0f : plan.LayoutInkLeft - Border;
            float advanceWidth = blank ? 0f : width;
            float right = plan.Advance - left - advanceWidth;
            int offsetY = blank ? 0 : options.BaselineY + plan.InkTop - Border;

            text.Append(CultureInfo.InvariantCulture,
                $"{(int)plan.Character:X4}\t{cell.X}\t{cell.Y}\t{width}\t{height}\t0\t{offsetY}\t{left}\t{advanceWidth}\t{right}\n");
        }

        File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
    }

    /// <summary>value 以上で最小の 2 のべき乗を返す。</summary>
    private static int NextPowerOfTwo(int value)
    {
        int result = 1;
        while (result < value)
        {
            result <<= 1;
        }

        return result;
    }
}
