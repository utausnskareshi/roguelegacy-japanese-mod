using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using RogueLegacyJa.Core.Xnb;

namespace RogueLegacyJa.Core.Sprites
{
    /// <summary>スプライトシート上の 1 枚のスプライト（XML の instance 要素）。不変。</summary>
    public sealed class SpriteInstance
    {
        /// <summary>スプライトの情報を指定して作成する。</summary>
        public SpriteInstance(string name, PixelRect bounds, double anchorX, double anchorY)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Bounds = bounds;
            AnchorX = anchorX;
            AnchorY = anchorY;
        }

        /// <summary>スプライト名（例: OptionsScreenTitle_Sprite_ZH）。</summary>
        public string Name { get; }

        /// <summary>テクスチャ上の位置と大きさ。</summary>
        public PixelRect Bounds { get; }

        /// <summary>描画の基準点（スプライト左上からの X 座標）。</summary>
        public double AnchorX { get; }

        /// <summary>描画の基準点（スプライト左上からの Y 座標）。</summary>
        public double AnchorY { get; }
    }

    /// <summary>
    /// スプライトシートの XML（Content/GameSpritesheets/*.xml）を表す。不変。
    ///
    /// 書式の例:
    /// <code>
    /// &lt;xml&gt;
    ///   &lt;instance name="OptionsScreenTitle_Sprite_ZH" index="0" posX="705" posY="0" anchorX="38" anchorY="20" width="76" height="39"/&gt;
    ///   &lt;animation frame="1" name="OptionsScreenTitle_Sprite_ZH" index="0" duration="1" label=""/&gt;
    /// &lt;/xml&gt;
    /// </code>
    /// 位置を書き換えるときは、対象の instance 要素の属性値だけを置き換え、
    /// それ以外の文字（空白・改行・属性の順序）は元のまま残す。
    /// </summary>
    public sealed class SpriteSheetXml
    {
        private static readonly Regex InstancePattern = new Regex("<instance\\b[^>]*?/>", RegexOptions.CultureInvariant);
        private static readonly Regex AttributePattern = new Regex("\\b([A-Za-z]+)=\"([^\"]*)\"", RegexOptions.CultureInvariant);

        private readonly string displayName;

        /// <summary>解析済みの内容から作る（外部からは Parse を使う）。</summary>
        private SpriteSheetXml(string text, string displayName, IReadOnlyList<SpriteInstance> instances)
        {
            Text = text;
            this.displayName = displayName;
            Instances = instances;
        }

        /// <summary>XML の全文。</summary>
        public string Text { get; }

        /// <summary>すべてのスプライト（ファイル内の順）。</summary>
        public IReadOnlyList<SpriteInstance> Instances { get; }

        /// <summary>
        /// XML の全文を解析する。
        /// </summary>
        /// <param name="text">XML の全文。</param>
        /// <param name="displayName">エラーメッセージに出すファイル名。</param>
        /// <exception cref="PatchException">instance 要素の属性が欠けている、または数値として読めない場合。</exception>
        public static SpriteSheetXml Parse(string text, string displayName)
        {
            if (text == null)
            {
                throw new ArgumentNullException(nameof(text));
            }

            var instances = new List<SpriteInstance>();
            foreach (Match match in InstancePattern.Matches(text))
            {
                instances.Add(ParseInstance(match.Value, displayName));
            }

            if (instances.Count == 0)
            {
                throw new PatchException(displayName + " にスプライトの定義がありません。");
            }

            return new SpriteSheetXml(text, displayName, instances);
        }

        /// <summary>
        /// 名前でスプライトを探す。
        /// </summary>
        /// <exception cref="PatchException">見つからない、または同じ名前が複数ある場合。</exception>
        public SpriteInstance Find(string name)
        {
            List<SpriteInstance> found = Instances.Where(i => string.Equals(i.Name, name, StringComparison.Ordinal)).ToList();
            if (found.Count != 1)
            {
                throw new PatchException(displayName + " にスプライト " + name + " が" + (found.Count == 0 ? "見つかりません。" : "複数定義されています。"));
            }

            return found[0];
        }

        /// <summary>
        /// 指定したスプライトの位置・大きさ・基準点を書き換えた、新しいインスタンスを返す。
        /// </summary>
        public SpriteSheetXml WithInstance(string name, PixelRect bounds, double anchorX, double anchorY)
        {
            Find(name); // 存在と一意性の確認

            var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["posX"] = FormatInt(bounds.X),
                ["posY"] = FormatInt(bounds.Y),
                ["width"] = FormatInt(bounds.Width),
                ["height"] = FormatInt(bounds.Height),
                ["anchorX"] = FormatNumber(anchorX),
                ["anchorY"] = FormatNumber(anchorY),
            };

            string newText = InstancePattern.Replace(Text, match =>
            {
                if (!string.Equals(GetAttribute(match.Value, "name"), name, StringComparison.Ordinal))
                {
                    return match.Value;
                }

                return AttributePattern.Replace(match.Value, attribute =>
                    replacements.TryGetValue(attribute.Groups[1].Value, out string? value)
                        ? attribute.Groups[1].Value + "=\"" + value + "\""
                        : attribute.Value);
            });

            return Parse(newText, displayName);
        }

        /// <summary>スプライト定義の要素 1 つを読む。名前や数値の属性が欠けていれば PatchException。</summary>
        private static SpriteInstance ParseInstance(string element, string displayName)
        {
            string name = GetAttribute(element, "name") ?? throw new PatchException(displayName + " に名前のないスプライト定義があります: " + element);
            var bounds = new PixelRect(
                RequireInt(element, "posX", displayName),
                RequireInt(element, "posY", displayName),
                RequireInt(element, "width", displayName),
                RequireInt(element, "height", displayName));
            return new SpriteInstance(name, bounds, RequireNumber(element, "anchorX", displayName), RequireNumber(element, "anchorY", displayName));
        }

        /// <summary>要素の文字列から属性の値を取り出す。なければ null。</summary>
        private static string? GetAttribute(string element, string attributeName)
        {
            foreach (Match match in AttributePattern.Matches(element))
            {
                if (string.Equals(match.Groups[1].Value, attributeName, StringComparison.Ordinal))
                {
                    return match.Groups[2].Value;
                }
            }

            return null;
        }

        /// <summary>整数の属性を読む。ない・読めない場合は PatchException。</summary>
        private static int RequireInt(string element, string attributeName, string displayName)
        {
            string? text = GetAttribute(element, attributeName);
            if (text == null || !int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            {
                throw new PatchException(displayName + " のスプライト定義で " + attributeName + " を整数として読めません: " + element);
            }

            return value;
        }

        /// <summary>数値の属性を読む。ない・読めない場合は PatchException。</summary>
        private static double RequireNumber(string element, string attributeName, string displayName)
        {
            string? text = GetAttribute(element, attributeName);
            if (text == null || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            {
                throw new PatchException(displayName + " のスプライト定義で " + attributeName + " を数値として読めません: " + element);
            }

            return value;
        }

        /// <summary>整数を属性の値として書く（カルチャーに依存しない書式）。</summary>
        private static string FormatInt(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>数値を属性の値として書く（小数点以下は 3 桁まで、カルチャーに依存しない書式）。</summary>
        private static string FormatNumber(double value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
