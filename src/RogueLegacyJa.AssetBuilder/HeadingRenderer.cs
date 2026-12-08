using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

namespace RogueLegacyJa.AssetBuilder;

/// <summary>
/// 見出し画像（ゲーム内の画像化された見出し文字）を描画する。
///
/// 描画の順序（下から）: 光彩 → 影 → 縁取り → グラデーションの塗り。
/// 最後に必要ならアーチ状に反らせる。文字が画像に収まらない場合は全体を縮小する。
/// 出力は日本語の文字だけで構成され、ゲームの画像は一切含まない。
/// </summary>
internal static class HeadingRenderer
{
    /// <summary>
    /// 定義ファイルのすべての見出しを描画し、PNG と見出し一覧（パッチツール用）と確認用の一覧画像を書き出す。
    /// </summary>
    /// <returns>生成結果の要約（ログ表示用）。</returns>
    public static string RenderAll(HeadingSpecFile spec, string fontDirectory, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        var typefaces = new Dictionary<string, SKTypeface>(StringComparer.OrdinalIgnoreCase);
        var rendered = new List<(HeadingDefinition Heading, SKBitmap Bitmap)>();
        try
        {
            foreach (HeadingDefinition heading in spec.Headings)
            {
                HeadingStyle style = spec.Styles[heading.Style!];
                if (!typefaces.TryGetValue(style.Font, out SKTypeface? typeface))
                {
                    typeface = LoadTypeface(Path.Combine(fontDirectory, style.Font));
                    typefaces[style.Font] = typeface;
                }

                SKBitmap bitmap = Render(heading, style, typeface);
                rendered.Add((heading, bitmap));
                WritePng(bitmap, Path.Combine(outputDirectory, heading.File));
            }

            WriteManifest(spec, Path.Combine(outputDirectory, "headings.tsv"));
            WritePreview(rendered, Path.Combine(outputDirectory, "_preview.png"));
            return "headings=" + rendered.Count + " -> " + outputDirectory;
        }
        finally
        {
            foreach ((HeadingDefinition _, SKBitmap bitmap) in rendered)
            {
                bitmap.Dispose();
            }

            foreach (SKTypeface typeface in typefaces.Values)
            {
                typeface.Dispose();
            }
        }
    }

    /// <summary>見出し 1 枚を描画する。</summary>
    public static SKBitmap Render(HeadingDefinition heading, HeadingStyle style, SKTypeface typeface)
    {
        // 1) 行ごとの文字の輪郭を作り、縦に積む（各行は最も広い行に対して中央揃え）
        var lines = heading.Lines.Select(line => BuildLinePath(line, style, typeface)).ToList();
        var lineBlocks = new List<SKPath>();
        try
        {
            float maxWidth = lines.Max(l => l.Advance);
            using var block = new SKPath();
            float baseline = 0f;
            for (int i = 0; i < lines.Count; i++)
            {
                if (i > 0)
                {
                    baseline += heading.Lines[i].Size * style.LineGap;
                }

                var placed = new SKPath(lines[i].Path);
                placed.Transform(SKMatrix.CreateTranslation((maxWidth - lines[i].Advance) / 2f, baseline));
                lineBlocks.Add(placed);
                block.AddPath(placed);
            }

            // 2) 斜体の傾きを付ける（文字の塊の中心を軸にする）
            if (style.Skew != 0f)
            {
                SKRect skewBounds = block.TightBounds;
                SKMatrix skew = SKMatrix.CreateTranslation(-skewBounds.MidX, -skewBounds.MidY)
                    .PostConcat(SKMatrix.CreateSkew(style.Skew, 0f))
                    .PostConcat(SKMatrix.CreateTranslation(skewBounds.MidX, skewBounds.MidY));
                block.Transform(skew);
                foreach (SKPath line in lineBlocks)
                {
                    line.Transform(skew);
                }
            }

            // 3) 効果のはみ出しぶんを見込んで、画像に収まる大きさへ縮小し、中央に配置する
            float effectMargin = EffectMargin(style);
            SKRect bounds = block.TightBounds;
            float availableWidth = heading.Width - (heading.Padding * 2f) - (effectMargin * 2f);
            float availableHeight = heading.Height - (heading.Padding * 2f) - (effectMargin * 2f) - style.Arch;
            if (availableWidth <= 0f || availableHeight <= 0f)
            {
                throw new InvalidOperationException("見出し " + heading.Sprite + " の画像が小さすぎて、効果を含めた文字が収まりません。");
            }

            float scale = Math.Min(1f, Math.Min(availableWidth / bounds.Width, availableHeight / bounds.Height));
            float centerX = (heading.Width / 2f) + heading.OffsetX;
            float centerY = (heading.Height / 2f) + heading.OffsetY + (style.Arch / 2f);
            SKMatrix fit = SKMatrix.CreateTranslation(-bounds.MidX, -bounds.MidY)
                .PostConcat(SKMatrix.CreateScale(scale, scale))
                .PostConcat(SKMatrix.CreateTranslation(centerX, centerY));
            block.Transform(fit);
            foreach (SKPath line in lineBlocks)
            {
                line.Transform(fit);
            }

            // 4) 描画する
            var bitmap = new SKBitmap(new SKImageInfo(heading.Width, heading.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.Transparent);
                DrawGlow(canvas, block, style);
                DrawShadow(canvas, block, style);
                DrawOutline(canvas, block, style);
                foreach (SKPath line in lineBlocks)
                {
                    DrawFill(canvas, line, style);
                }
            }

            // 5) アーチ状に反らせる
            if (style.Arch > 0f)
            {
                SKRect finalBounds = block.TightBounds;
                ApplyArch(bitmap, style.Arch, finalBounds.MidX, (finalBounds.Width / 2f) + effectMargin);
            }

            return bitmap;
        }
        finally
        {
            foreach (SKPath line in lineBlocks)
            {
                line.Dispose();
            }

            foreach ((SKPath path, float _) in lines)
            {
                path.Dispose();
            }
        }
    }

    /// <summary>1 行ぶんの文字の輪郭を作る。和文の仮名・約物は字間を詰める。</summary>
    private static (SKPath Path, float Advance) BuildLinePath(HeadingLine line, HeadingStyle style, SKTypeface typeface)
    {
        using var font = new SKFont(typeface, line.Size)
        {
            Edging = SKFontEdging.Antialias,
            Hinting = SKFontHinting.None,
            Subpixel = true,
            LinearMetrics = true,
        };

        var path = new SKPath();
        float pen = 0f;
        foreach (char c in line.Text)
        {
            ushort glyph = typeface.GetGlyph(c);
            if (glyph == 0)
            {
                path.Dispose();
                throw new InvalidOperationException(
                    "フォント " + typeface.FamilyName + " に文字「" + c + "」(U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture) + ") がありません。");
            }

            float naturalAdvance = font.MeasureText(new[] { glyph }, out SKRect inkBounds);
            float drawOffset = 0f;
            float advance = naturalAdvance;
            if (inkBounds.Width > 0f && c >= 0x2E80)
            {
                SpacingResult spacing = JapaneseSpacing.Compute(c, inkBounds.Left, inkBounds.Width, naturalAdvance, line.Size, style.Tightness);
                drawOffset = spacing.LeftBearing - inkBounds.Left;
                advance = spacing.Advance;
            }

            using (SKPath? glyphPath = font.GetGlyphPath(glyph))
            {
                if (glyphPath != null)
                {
                    path.AddPath(glyphPath, pen + drawOffset, 0f);
                }
            }

            pen += advance + (style.Tracking * line.Size);
        }

        return (path, pen - (style.Tracking * line.Size));
    }

    /// <summary>文字の輪郭の外側へ効果がはみ出す最大の幅。</summary>
    private static float EffectMargin(HeadingStyle style)
    {
        float margin = style.Outline != null ? style.OutlineWidth : 0f;
        if (style.Glow != null)
        {
            margin = Math.Max(margin, style.OutlineWidth + style.Glow.Width + (style.Glow.Blur * 3f));
        }

        if (style.Shadow != null)
        {
            float shadow = style.OutlineWidth + (style.Shadow.Blur * 3f) + Math.Max(Math.Abs(style.Shadow.Dx), Math.Abs(style.Shadow.Dy));
            margin = Math.Max(margin, shadow);
        }

        return margin;
    }

    /// <summary>スタイルに光彩があれば、文字の外側にぼかした光彩を描く（なければ何もしない）。</summary>
    private static void DrawGlow(SKCanvas canvas, SKPath path, HeadingStyle style)
    {
        if (style.Glow == null)
        {
            return;
        }

        using var paint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.StrokeAndFill,
            StrokeJoin = SKStrokeJoin.Round,
            StrokeWidth = (style.OutlineWidth + style.Glow.Width) * 2f,
            Color = ParseColor(style.Glow.Color),
            MaskFilter = style.Glow.Blur > 0f ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, style.Glow.Blur) : null,
        };
        for (int i = 0; i < Math.Max(1, style.Glow.Passes); i++)
        {
            canvas.DrawPath(path, paint);
        }
    }

    /// <summary>スタイルに影があれば、ずらしてぼかした文字の影を描く（なければ何もしない）。</summary>
    private static void DrawShadow(SKCanvas canvas, SKPath path, HeadingStyle style)
    {
        if (style.Shadow == null)
        {
            return;
        }

        // 縁取りがない場合は塗りだけ（線幅 0 の線は Skia では 1 ピクセルの細線になるため使わない）
        bool hasOutline = style.Outline != null && style.OutlineWidth > 0f;
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Style = hasOutline ? SKPaintStyle.StrokeAndFill : SKPaintStyle.Fill,
            StrokeJoin = SKStrokeJoin.Round,
            StrokeWidth = hasOutline ? style.OutlineWidth * 2f : 0f,
            Color = ParseColor(style.Shadow.Color),
            MaskFilter = style.Shadow.Blur > 0f ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, style.Shadow.Blur) : null,
        };
        canvas.Save();
        canvas.Translate(style.Shadow.Dx, style.Shadow.Dy);
        canvas.DrawPath(path, paint);
        canvas.Restore();
    }

    /// <summary>スタイルに縁取りがあれば、文字の縁取りを描く（色がないか太さが 0 以下なら何もしない）。</summary>
    private static void DrawOutline(SKCanvas canvas, SKPath path, HeadingStyle style)
    {
        if (style.Outline == null || style.OutlineWidth <= 0f)
        {
            return;
        }

        using var paint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.StrokeAndFill,
            StrokeJoin = SKStrokeJoin.Round,
            StrokeWidth = style.OutlineWidth * 2f, // 線は輪郭の内外に半分ずつ広がるため 2 倍にする
            Color = ParseColor(style.Outline),
        };
        canvas.DrawPath(path, paint);
    }

    /// <summary>文字を塗る。色が 1 色なら単色、複数なら文字の上端から下端へのグラデーションにする。</summary>
    private static void DrawFill(SKCanvas canvas, SKPath path, HeadingStyle style)
    {
        SKRect bounds = path.TightBounds;
        SKColor[] colors = style.Fill.Select(ParseColor).ToArray();
        using var shader = colors.Length == 1
            ? SKShader.CreateColor(colors[0])
            : SKShader.CreateLinearGradient(
                new SKPoint(0f, bounds.Top),
                new SKPoint(0f, bounds.Bottom),
                colors,
                Enumerable.Range(0, colors.Length).Select(i => i / (float)(colors.Length - 1)).ToArray(),
                SKShaderTileMode.Clamp);
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Shader = shader };
        canvas.DrawPath(path, paint);
    }

    /// <summary>
    /// 画像を列ごとに上へずらし、中央が持ち上がったアーチ状にする（上下方向の線形補間）。
    /// </summary>
    /// <param name="arch">中央での持ち上げ量。</param>
    /// <param name="centerX">アーチの中心。</param>
    /// <param name="halfWidth">アーチの半幅（これより外側はずらさない）。</param>
    private static void ApplyArch(SKBitmap bitmap, float arch, float centerX, float halfWidth)
    {
        int width = bitmap.Width;
        int height = bitmap.Height;
        int stride = bitmap.RowBytes;
        byte[] source = bitmap.Bytes;
        var result = new byte[source.Length];
        for (int x = 0; x < width; x++)
        {
            float u = Math.Clamp((x + 0.5f - centerX) / halfWidth, -1f, 1f);
            float shift = arch * (1f - (u * u));
            for (int y = 0; y < height; y++)
            {
                float sourceY = y + shift;
                int y0 = (int)MathF.Floor(sourceY);
                float t = sourceY - y0;
                for (int channel = 0; channel < 4; channel++)
                {
                    float a = SampleChannel(source, stride, height, x, y0, channel);
                    float b = SampleChannel(source, stride, height, x, y0 + 1, channel);
                    result[(y * stride) + (x * 4) + channel] = (byte)Math.Clamp(MathF.Round(a + ((b - a) * t)), 0f, 255f);
                }
            }
        }

        Marshal.Copy(result, 0, bitmap.GetPixels(), result.Length);
    }

    /// <summary>画素の 1 チャンネルの値を返す。上下の範囲外は透明（0）として扱う。</summary>
    private static float SampleChannel(byte[] pixels, int stride, int height, int x, int y, int channel)
    {
        return y < 0 || y >= height ? 0f : pixels[(y * stride) + (x * 4) + channel];
    }

    /// <summary>パッチツールが読む見出し一覧（書式は Core の HeadingManifest を参照）を書き出す。</summary>
    private static void WriteManifest(HeadingSpecFile spec, string path)
    {
        var text = new StringBuilder();
        text.Append("# RogueLegacyJa heading images (generated by RogueLegacyJa.AssetBuilder)\n");
        text.Append("# sprite\tsheet\timage\t[plateReference\tplateVariants]\n");
        foreach (HeadingDefinition heading in spec.Headings)
        {
            text.Append(heading.Sprite).Append('\t').Append(heading.Sheet).Append('\t').Append(heading.File);
            if (heading.Plate != null)
            {
                text.Append('\t').Append(heading.Plate.Reference).Append('\t').Append(string.Join(",", heading.Plate.Variants));
            }

            text.Append('\n');
        }

        File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
    }

    /// <summary>確認用に、すべての見出しを暗い背景の上に並べた画像を書き出す。</summary>
    private static void WritePreview(List<(HeadingDefinition Heading, SKBitmap Bitmap)> rendered, string path)
    {
        const int SheetWidth = 1000;
        const int Gap = 8;
        int x = Gap;
        int y = Gap;
        int rowHeight = 0;
        var positions = new List<SKPointI>();
        foreach ((HeadingDefinition _, SKBitmap bitmap) in rendered)
        {
            if (x + bitmap.Width + Gap > SheetWidth)
            {
                x = Gap;
                y += rowHeight + Gap;
                rowHeight = 0;
            }

            positions.Add(new SKPointI(x, y));
            x += bitmap.Width + Gap;
            rowHeight = Math.Max(rowHeight, bitmap.Height);
        }

        using var sheet = new SKBitmap(new SKImageInfo(SheetWidth, y + rowHeight + Gap, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(sheet))
        using (var border = new SKPaint { Style = SKPaintStyle.Stroke, Color = new SKColor(90, 90, 90), StrokeWidth = 1f })
        {
            canvas.Clear(new SKColor(48, 44, 52));
            for (int i = 0; i < rendered.Count; i++)
            {
                SKBitmap bitmap = rendered[i].Bitmap;
                canvas.DrawRect(positions[i].X - 0.5f, positions[i].Y - 0.5f, bitmap.Width + 1f, bitmap.Height + 1f, border);
                canvas.DrawBitmap(bitmap, positions[i].X, positions[i].Y);
            }
        }

        WritePng(sheet, path);
    }

    /// <summary>#RRGGBB または #AARRGGBB の色の指定を解釈する。解釈できなければ InvalidOperationException。</summary>
    private static SKColor ParseColor(string text)
    {
        return SKColor.TryParse(text, out SKColor color)
            ? color
            : throw new InvalidOperationException("色の指定を解釈できません: " + text);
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

    /// <summary>画像を PNG として保存する。</summary>
    private static void WritePng(SKBitmap bitmap, string path)
    {
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        using FileStream stream = File.Create(path);
        data.SaveTo(stream);
    }
}
