using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace RogueLegacyJa.AssetBuilder;

/// <summary>
/// 見出し画像の定義ファイル（assets/headings/headings.json）の内容。
/// 書式は JSON（コメントと末尾のカンマを許可）。各項目の意味は下の各クラスを参照。
/// </summary>
internal sealed class HeadingSpecFile
{
    /// <summary>名前付きの描画スタイル。</summary>
    public Dictionary<string, HeadingStyle> Styles { get; init; } = new();

    /// <summary>生成する見出しの一覧。</summary>
    public List<HeadingDefinition> Headings { get; init; } = new();

    /// <summary>
    /// 定義ファイルを読み込み、内容を検証する。
    /// </summary>
    /// <exception cref="InvalidOperationException">必須項目の欠落や、存在しないスタイルの参照がある場合。</exception>
    public static HeadingSpecFile Load(string path)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };

        HeadingSpecFile spec;
        try
        {
            spec = JsonSerializer.Deserialize<HeadingSpecFile>(File.ReadAllText(path), options)
                ?? throw new InvalidOperationException("見出しの定義ファイルが空です: " + path);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("見出しの定義ファイルを解析できません: " + path + " (" + ex.Message + ")", ex);
        }

        spec.Validate(path);
        return spec;
    }

    /// <summary>
    /// 読み込んだ定義を検証する。JSON で null を書いた項目（"lines": [null] など）も、
    /// NullReferenceException ではなく、どの見出しの何が不正かが分かる例外にする。
    /// </summary>
    /// <param name="path">定義ファイルのパス（エラーメッセージ用）。</param>
    /// <exception cref="InvalidOperationException">定義が不正な場合。</exception>
    private void Validate(string path)
    {
        if (Styles == null || Headings == null || Headings.Any(h => h == null) || Styles.Values.Any(s => s == null))
        {
            throw new InvalidOperationException(path + ": styles と headings、およびその各要素は null にできません。");
        }

        var sprites = new HashSet<string>(StringComparer.Ordinal);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (HeadingDefinition heading in Headings)
        {
            string where = path + " の見出し " + (heading.Sprite ?? "(名前なし)");
            if (string.IsNullOrWhiteSpace(heading.Sprite) || string.IsNullOrWhiteSpace(heading.Sheet) || string.IsNullOrWhiteSpace(heading.File))
            {
                throw new InvalidOperationException(where + ": sprite / sheet / file は必須です。");
            }

            // file は出力フォルダーに作る PNG の名前なので、フォルダーの区切りや使えない文字を含めない（出力先の外に書かないため）
            if (heading.File.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || heading.File.Trim('.').Length == 0)
            {
                throw new InvalidOperationException(where + ": file にはフォルダーを含まないファイル名を指定してください: " + heading.File);
            }

            if (!sprites.Add(heading.Sprite) || !files.Add(heading.File))
            {
                throw new InvalidOperationException(where + ": スプライト名またはファイル名が重複しています。");
            }

            if (heading.Style == null || !Styles.ContainsKey(heading.Style))
            {
                throw new InvalidOperationException(where + ": スタイル " + heading.Style + " が定義されていません。");
            }

            if (heading.Width <= 0 || heading.Height <= 0)
            {
                throw new InvalidOperationException(where + ": width と height は 1 以上にしてください。");
            }

            if (heading.Lines == null || heading.Lines.Count == 0 || heading.Lines.Any(l => l == null || string.IsNullOrEmpty(l.Text) || l.Size <= 0f))
            {
                throw new InvalidOperationException(where + ": lines には文字と大きさ (size) を 1 行以上指定してください。");
            }

            if (heading.Plate != null && (string.IsNullOrWhiteSpace(heading.Plate.Reference) || heading.Plate.Variants == null || heading.Plate.Variants.Count == 0 || heading.Plate.Variants.Any(string.IsNullOrWhiteSpace)))
            {
                throw new InvalidOperationException(where + ": plate には reference と variants（空でないスプライト名）を指定してください。");
            }
        }

        foreach (KeyValuePair<string, HeadingStyle> style in Styles)
        {
            if (string.IsNullOrWhiteSpace(style.Value.Font) || style.Value.Fill == null || style.Value.Fill.Count == 0 || style.Value.Fill.Any(string.IsNullOrWhiteSpace))
            {
                throw new InvalidOperationException(path + " のスタイル " + style.Key + ": font と fill は必須です。");
            }
        }
    }
}

/// <summary>見出しの描画スタイル（色・縁取り・影・光彩・変形）。</summary>
internal sealed class HeadingStyle
{
    /// <summary>フォントのファイル名（フォントフォルダからの相対パス）。</summary>
    public string Font { get; init; } = string.Empty;

    /// <summary>文字の塗りのグラデーション（上から下へ。#RRGGBB または #AARRGGBB）。</summary>
    public List<string> Fill { get; init; } = new();

    /// <summary>縁取りの色。null なら縁取りなし。</summary>
    public string? Outline { get; init; }

    /// <summary>縁取りの太さ（文字の外側へ広がる幅、ピクセル）。</summary>
    public float OutlineWidth { get; init; }

    /// <summary>影。null なら影なし。</summary>
    public HeadingShadow? Shadow { get; init; }

    /// <summary>外側の光彩。null なら光彩なし。</summary>
    public HeadingGlow? Glow { get; init; }

    /// <summary>アーチ状の反りの量（中央が持ち上がるピクセル数）。0 なら平ら。</summary>
    public float Arch { get; init; }

    /// <summary>字間の追加量（文字の大きさに対する割合。負で詰める）。</summary>
    public float Tracking { get; init; }

    /// <summary>仮名・約物の字間の詰め具合（0〜1）。</summary>
    public float Tightness { get; init; } = 0.6f;

    /// <summary>斜体の傾き（負で右に傾く。例: -0.2）。</summary>
    public float Skew { get; init; }

    /// <summary>行間（下の行の大きさに対する割合）。</summary>
    public float LineGap { get; init; } = 1.05f;
}

/// <summary>影の設定。</summary>
internal sealed class HeadingShadow
{
    /// <summary>影の色。</summary>
    public string Color { get; init; } = "#000000";

    /// <summary>影のずれ（右方向、ピクセル）。</summary>
    public float Dx { get; init; }

    /// <summary>影のずれ（下方向、ピクセル）。</summary>
    public float Dy { get; init; }

    /// <summary>ぼかしの強さ（ガウスぼかしの標準偏差）。</summary>
    public float Blur { get; init; }
}

/// <summary>外側の光彩の設定。</summary>
internal sealed class HeadingGlow
{
    /// <summary>光彩の色。</summary>
    public string Color { get; init; } = "#FFFFFF";

    /// <summary>光彩の広がり（縁取りの外側へさらに広げる幅、ピクセル）。</summary>
    public float Width { get; init; }

    /// <summary>ぼかしの強さ（ガウスぼかしの標準偏差）。</summary>
    public float Blur { get; init; }

    /// <summary>重ね塗りの回数（多いほど濃くなる）。</summary>
    public int Passes { get; init; } = 1;
}

/// <summary>見出し 1 枚の定義。</summary>
internal sealed class HeadingDefinition
{
    /// <summary>置き換えるスプライト名（例: OptionsScreenTitle_Sprite_ZH）。</summary>
    public string Sprite { get; init; } = string.Empty;

    /// <summary>スプライトシート名（拡張子なし）。</summary>
    public string Sheet { get; init; } = string.Empty;

    /// <summary>出力する PNG のファイル名。</summary>
    public string File { get; init; } = string.Empty;

    /// <summary>使うスタイルの名前。</summary>
    public string? Style { get; init; }

    /// <summary>画像の幅。プレートの場合は背景と同じ大きさにすること。</summary>
    public int Width { get; init; }

    /// <summary>画像の高さ。</summary>
    public int Height { get; init; }

    /// <summary>文字の位置の微調整（右方向、ピクセル）。</summary>
    public float OffsetX { get; init; }

    /// <summary>文字の位置の微調整（下方向、ピクセル）。</summary>
    public float OffsetY { get; init; }

    /// <summary>画像の縁から文字（効果を含む）までの最小の余白。</summary>
    public float Padding { get; init; } = 2f;

    /// <summary>文字の行（上から順）。</summary>
    public List<HeadingLine> Lines { get; init; } = new();

    /// <summary>プレート（背景を利用者の PC で復元する見出し）の場合の設定。</summary>
    public HeadingPlate? Plate { get; init; }
}

/// <summary>見出しの 1 行。</summary>
internal sealed class HeadingLine
{
    /// <summary>文字列。</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>文字の大きさ（ピクセル）。画像に収まらない場合は自動で縮小する。</summary>
    public float Size { get; init; }
}

/// <summary>プレートの背景の復元に使うスプライト。</summary>
internal sealed class HeadingPlate
{
    /// <summary>背景の位置と大きさの基準にするスプライト名。</summary>
    public string Reference { get; init; } = string.Empty;

    /// <summary>復元に使うほかの言語版のスプライト名。</summary>
    public List<string> Variants { get; init; } = new();
}
