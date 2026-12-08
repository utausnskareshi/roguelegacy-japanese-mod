using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace RogueLegacyJa.AssetBuilder;

/// <summary>
/// 素材生成ツールの入口。
///
/// 使い方:
///   font   --jp-font &lt;otf&gt; [--fallback-font &lt;ttf&gt;] --text &lt;file&gt; [--text &lt;file&gt; ...]
///          --out-png &lt;png&gt; --out-metrics &lt;tsv&gt;
///          [--latin-em 40] [--jp-em 36] [--tightness 0.6] [--atlas-width 2048]
///   probe  --font &lt;otf&gt; --codepoints &lt;16進コードを空白区切りで並べたファイル&gt;
///   headings --spec &lt;headings.json&gt; --fonts &lt;フォントのフォルダ&gt; --out &lt;出力フォルダ&gt;
/// </summary>
internal static class Program
{
    /// <summary>入口。最初の引数でコマンド（font / probe / headings）を選び、残りを「--名前 値」の引数として渡す。戻り値は 0 が成功、1 が失敗（引数の誤りを含む）、2 がコマンドの指定誤り。</summary>
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                Console.Error.WriteLine("コマンドを指定してください (font / probe / headings)。");
                return 2;
            }

            Arguments arguments = Arguments.Parse(args.Skip(1));
            switch (args[0])
            {
                case "font":
                    return RunFont(arguments);
                case "probe":
                    return RunProbe(arguments);
                case "headings":
                    return RunHeadings(arguments);
                default:
                    Console.Error.WriteLine("不明なコマンドです: " + args[0]);
                    return 2;
            }
        }
        catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is ArgumentException || ex is FormatException)
        {
            // 利用者（ビルド担当者）が原因を特定できるよう、内容をそのまま表示して異常終了する
            Console.Error.WriteLine("エラー: " + ex.Message);
            return 1;
        }
    }

    /// <summary>フォント素材（アトラス画像と文字情報）を生成する。</summary>
    private static int RunFont(Arguments arguments)
    {
        var options = new FontBuildOptions(
            JapaneseFontPath: arguments.Require("--jp-font"),
            FallbackFontPath: arguments.Optional("--fallback-font"),
            LatinEmSize: arguments.Float("--latin-em", 40f),
            JapaneseEmSize: arguments.Float("--jp-em", 36f),
            BaselineY: arguments.Int("--baseline", 46),
            LineSpacing: arguments.Int("--line-spacing", 60),
            CellHeight: arguments.Int("--cell-height", 65),
            Tightness: arguments.Float("--tightness", 0.6f),
            AtlasWidth: arguments.Int("--atlas-width", 2048));

        ISet<char> used = Charset.CollectUsed(arguments.All("--text"));
        IReadOnlyList<char> characters = Charset.Build(used);
        string summary = FontAtlasGenerator.Generate(
            options, characters, used, arguments.Require("--out-png"), arguments.Require("--out-metrics"));
        Console.WriteLine("font: " + summary);
        return 0;
    }

    /// <summary>見出し画像（PNG）とパッチツール用の見出し一覧を生成する。</summary>
    private static int RunHeadings(Arguments arguments)
    {
        HeadingSpecFile spec = HeadingSpecFile.Load(arguments.Require("--spec"));
        string summary = HeadingRenderer.RenderAll(spec, arguments.Require("--fonts"), arguments.Require("--out"));
        Console.WriteLine("headings: " + summary);
        return 0;
    }

    /// <summary>フォントが指定の文字を持っているかを調べる（調査用）。</summary>
    private static int RunProbe(Arguments arguments)
    {
        string fontPath = arguments.Require("--font");
        List<int> codePoints = File.ReadAllText(arguments.Require("--codepoints"))
            .Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(token => int.Parse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
            .ToList();
        IReadOnlyList<int> missing = FontAtlasGenerator.FindMissing(fontPath, codePoints);
        Console.WriteLine($"probe: checked={codePoints.Count} missing={missing.Count}");
        if (missing.Count > 0)
        {
            Console.WriteLine("missing: " + string.Join(" ", missing.Select(cp => cp.ToString("X4", CultureInfo.InvariantCulture))));
        }

        return 0;
    }

    /// <summary>「--名前 値」形式のコマンドライン引数。同じ名前を複数回指定できる。不変。</summary>
    private sealed class Arguments
    {
        private readonly ILookup<string, string> values;

        /// <summary>名前ごとにまとめた引数から作る（外部からは Parse を使う）。</summary>
        private Arguments(ILookup<string, string> values)
        {
            this.values = values;
        }

        /// <summary>「--名前 値」の並びを解析する。形式が正しくなければ ArgumentException。</summary>
        public static Arguments Parse(IEnumerable<string> args)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            string? pendingName = null;
            foreach (string arg in args)
            {
                if (pendingName == null)
                {
                    if (!arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new ArgumentException("引数は「--名前 値」の形式で指定してください: " + arg);
                    }

                    pendingName = arg;
                }
                else
                {
                    pairs.Add(new KeyValuePair<string, string>(pendingName, arg));
                    pendingName = null;
                }
            }

            if (pendingName != null)
            {
                throw new ArgumentException(pendingName + " の値がありません。");
            }

            return new Arguments(pairs.ToLookup(p => p.Key, p => p.Value, StringComparer.Ordinal));
        }

        /// <summary>必須の引数の値を返す（同じ名前が複数あれば最後のもの）。指定されていなければ ArgumentException。</summary>
        public string Require(string name)
        {
            return Optional(name) ?? throw new ArgumentException(name + " を指定してください。");
        }

        /// <summary>任意の引数の値を返す（同じ名前が複数あれば最後のもの。指定されていなければ null）。</summary>
        public string? Optional(string name)
        {
            return values[name].LastOrDefault();
        }

        /// <summary>同じ名前で指定されたすべての値を、指定された順に返す。</summary>
        public IReadOnlyList<string> All(string name)
        {
            return values[name].ToList();
        }

        /// <summary>小数の引数を返す（指定されていなければ既定値）。カルチャーに依存しない書式で解釈し、読めなければ FormatException。</summary>
        public float Float(string name, float defaultValue)
        {
            string? text = Optional(name);
            return text == null ? defaultValue : float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        /// <summary>整数の引数を返す（指定されていなければ既定値）。カルチャーに依存しない書式で解釈し、読めなければ FormatException。</summary>
        public int Int(string name, int defaultValue)
        {
            string? text = Optional(name);
            return text == null ? defaultValue : int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
        }
    }
}
