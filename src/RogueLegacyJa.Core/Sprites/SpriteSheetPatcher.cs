using System;
using System.Collections.Generic;
using System.Linq;
using RogueLegacyJa.Core.Imaging;
using RogueLegacyJa.Core.Xnb;

namespace RogueLegacyJa.Core.Sprites
{
    /// <summary>スプライトシートの書き換え結果（テクスチャと XML の組）。不変。</summary>
    public sealed class SpriteSheetPatchResult
    {
        /// <summary>結果を指定して作成する。</summary>
        public SpriteSheetPatchResult(XnbTexture texture, SpriteSheetXml xml)
        {
            Texture = texture ?? throw new ArgumentNullException(nameof(texture));
            Xml = xml ?? throw new ArgumentNullException(nameof(xml));
        }

        /// <summary>書き換え後のテクスチャ。</summary>
        public XnbTexture Texture { get; }

        /// <summary>書き換え後の XML。</summary>
        public SpriteSheetXml Xml { get; }
    }

    /// <summary>
    /// スプライトシート（テクスチャ XNB と XML の組）の一部のスプライトを、別の画像に置き換える。
    ///
    /// 新しい画像が元の枠に収まる場合はその場所に描き、収まらない場合は空き領域へ移して
    /// XML の位置・大きさ・基準点を書き換える。基準点は新しい画像の中央にする
    /// （置き換え対象の見出しは、どれも元から中央が基準点になっている）。
    /// </summary>
    public static class SpriteSheetPatcher
    {
        /// <summary>空き領域へ移すときに周囲へ確保する余白（ピクセル）。</summary>
        internal const int Padding = 2;

        /// <summary>
        /// 日本語の見出し画像をスプライトシートへ組み込む。
        /// </summary>
        /// <param name="originalTexture">元のテクスチャ（プレート背景の復元にも使う）。</param>
        /// <param name="originalXml">元の XML。</param>
        /// <param name="entries">このシートに組み込む見出しの一覧。</param>
        /// <param name="loadLayer">配布物の PNG ファイル名から画像を読み込む関数。</param>
        /// <param name="displayName">エラーメッセージに出すシート名。</param>
        public static SpriteSheetPatchResult ApplyHeadings(
            XnbTexture originalTexture,
            SpriteSheetXml originalXml,
            IReadOnlyList<HeadingEntry> entries,
            Func<string, RgbaImage> loadLayer,
            string displayName)
        {
            if (originalTexture == null)
            {
                throw new ArgumentNullException(nameof(originalTexture));
            }

            if (originalXml == null)
            {
                throw new ArgumentNullException(nameof(originalXml));
            }

            if (entries == null)
            {
                throw new ArgumentNullException(nameof(entries));
            }

            if (loadLayer == null)
            {
                throw new ArgumentNullException(nameof(loadLayer));
            }

            var replacements = entries
                .Select(entry => new KeyValuePair<string, RgbaImage>(entry.SpriteName, ComposeHeading(entry, originalTexture, originalXml, loadLayer(entry.ImageFileName))))
                .ToList();
            return Replace(originalTexture, originalXml, replacements, displayName);
        }

        /// <summary>
        /// 見出し 1 枚分の画像を作る。プレートなら背景を復元して文字の層を重ねる。
        /// </summary>
        internal static RgbaImage ComposeHeading(HeadingEntry entry, XnbTexture originalTexture, SpriteSheetXml originalXml, RgbaImage layer)
        {
            if (!entry.IsPlate)
            {
                return layer;
            }

            RgbaImage reference = Crop(originalTexture, originalXml.Find(entry.PlateReference!));
            List<RgbaImage> others = entry.PlateVariants.Select(name => Crop(originalTexture, originalXml.Find(name))).ToList();
            RgbaImage plate = PlateReconstructor.Reconstruct(reference, others);
            if (plate.Width != layer.Width || plate.Height != layer.Height)
            {
                throw new PatchException(
                    "見出し " + entry.SpriteName + " の文字画像の大きさ (" + layer.Width + "x" + layer.Height +
                    ") が、背景の大きさ (" + plate.Width + "x" + plate.Height + ") と一致しません。");
            }

            return plate.DrawOver(layer, 0, 0);
        }

        /// <summary>
        /// 指定したスプライトを新しい画像に置き換える。
        /// </summary>
        /// <param name="texture">元のテクスチャ。</param>
        /// <param name="xml">元の XML。</param>
        /// <param name="replacements">スプライト名と新しい画像の組。</param>
        /// <param name="displayName">エラーメッセージに出すシート名。</param>
        /// <exception cref="PatchException">スプライトが見つからない、または空き領域が足りない場合。</exception>
        public static SpriteSheetPatchResult Replace(
            XnbTexture texture,
            SpriteSheetXml xml,
            IReadOnlyList<KeyValuePair<string, RgbaImage>> replacements,
            string displayName)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            var targets = new List<Target>();
            foreach (KeyValuePair<string, RgbaImage> pair in replacements)
            {
                if (!names.Add(pair.Key))
                {
                    throw new PatchException(displayName + " で、スプライト " + pair.Key + " が二重に指定されています。");
                }

                targets.Add(new Target(xml.Find(pair.Key), pair.Value));
            }

            // 1) 置き換え対象の元の絵を消す（消した範囲は空き領域として再利用できる）
            XnbTexture cleared = texture.WithRegions(targets.Select(t =>
                new KeyValuePair<PixelRect, byte[]>(t.Original.Bounds, new byte[t.Original.Bounds.Width * t.Original.Bounds.Height * 4])));

            // 2) 置き場所を決める。元の枠に収まるものを先に確定し、残りを大きい順に空き領域へ割り当てる
            var allocator = new SpaceAllocator(
                cleared.Width,
                cleared.Height,
                cleared.ReadRegion(new PixelRect(0, 0, cleared.Width, cleared.Height)),
                xml.Instances.Where(i => !names.Contains(i.Name)).Select(i => i.Bounds),
                Padding);

            var placements = new Dictionary<string, PixelRect>(StringComparer.Ordinal);
            foreach (Target target in targets.Where(t => t.FitsInOriginal))
            {
                var bounds = new PixelRect(target.Original.Bounds.X, target.Original.Bounds.Y, target.Image.Width, target.Image.Height);
                allocator.Reserve(target.Original.Bounds);
                placements[target.Original.Name] = bounds;
            }

            IEnumerable<Target> relocated = targets
                .Where(t => !t.FitsInOriginal)
                .OrderByDescending(t => t.Image.Height)
                .ThenByDescending(t => t.Image.Width)
                .ThenBy(t => t.Original.Name, StringComparer.Ordinal);
            foreach (Target target in relocated)
            {
                PixelRect? bounds = allocator.TryAllocate(target.Image.Width, target.Image.Height);
                if (bounds == null)
                {
                    throw new PatchException(
                        displayName + " に、見出し " + target.Original.Name + " (" + target.Image.Width + "x" + target.Image.Height + ") を置く空き領域がありません。");
                }

                placements[target.Original.Name] = bounds.Value;
            }

            // 3) 画像を書き込み、XML を更新する
            XnbTexture newTexture = cleared.WithRegions(targets.Select(t =>
                new KeyValuePair<PixelRect, byte[]>(placements[t.Original.Name], t.Image.PremultipliedRgba)));
            SpriteSheetXml newXml = xml;
            foreach (Target target in targets)
            {
                newXml = newXml.WithInstance(target.Original.Name, placements[target.Original.Name], target.Image.Width / 2.0, target.Image.Height / 2.0);
            }

            return new SpriteSheetPatchResult(newTexture, newXml);
        }

        /// <summary>テクスチャからスプライトの範囲を切り出す。</summary>
        private static RgbaImage Crop(XnbTexture texture, SpriteInstance instance)
        {
            return new RgbaImage(instance.Bounds.Width, instance.Bounds.Height, texture.ReadRegion(instance.Bounds));
        }

        /// <summary>置き換え対象のスプライトと新しい画像の組。</summary>
        private sealed class Target
        {
            /// <summary>置き換えるスプライトの元の定義と、新しい画像を指定して作る。</summary>
            public Target(SpriteInstance original, RgbaImage image)
            {
                Original = original;
                Image = image ?? throw new ArgumentNullException(nameof(image));
            }

            /// <summary>置き換えるスプライトの元の定義。</summary>
            public SpriteInstance Original { get; }

            /// <summary>新しい画像。</summary>
            public RgbaImage Image { get; }

            /// <summary>新しい画像が元の枠に収まるかどうか。</summary>
            public bool FitsInOriginal => Image.Width <= Original.Bounds.Width && Image.Height <= Original.Bounds.Height;
        }
    }
}
