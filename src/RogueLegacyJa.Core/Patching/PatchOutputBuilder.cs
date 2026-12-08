using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RogueLegacyJa.Core.Assets;
using RogueLegacyJa.Core.Il;
using RogueLegacyJa.Core.Imaging;
using RogueLegacyJa.Core.Localization;
using RogueLegacyJa.Core.Sprites;
using RogueLegacyJa.Core.Xnb;

namespace RogueLegacyJa.Core.Patching
{
    /// <summary>
    /// 配布物の素材と、利用者の PC にある元のゲームファイルから、日本語化したファイルを作る。
    ///
    /// 作るファイル:
    ///   ・zh\RogueLegacy.resources.dll … 訳文だけを持つ言語リソース DLL（新規生成）
    ///   ・Content\Fonts\NotoSansSC.xnb … 日本語フォント（中国語スロットのフォントを置き換え）
    ///   ・RogueLegacy.exe / DS2DEngine.dll … 構造を手がかりにした最小限の修正
    ///   ・Content\GameSpritesheets\language*Spritesheet.xnb/.xml … 見出し画像の差し替え
    ///   ・RogueLegacyJa.Runtime.dll / RogueLegacyJa\names.tsv … 補助 DLL と名前の対応表（追加）
    /// </summary>
    public sealed class PatchOutputBuilder : IPatchOutputBuilder
    {
        private const string SatelliteRelativePath = @"zh\RogueLegacy.resources.dll";
        private const string FontRelativePath = @"Content\Fonts\NotoSansSC.xnb";
        private const string SpriteSheetDirectory = @"Content\GameSpritesheets";

        private readonly PatchPayload payload;

        /// <summary>素材を指定して作成する。</summary>
        public PatchOutputBuilder(PatchPayload payload)
        {
            this.payload = payload ?? throw new ArgumentNullException(nameof(payload));
        }

        /// <inheritdoc />
        public PatchOutput Build(string gameDirectory, IProgress<string> progress)
        {
            if (string.IsNullOrEmpty(gameDirectory))
            {
                throw new ArgumentException("ゲームのフォルダーを指定してください。", nameof(gameDirectory));
            }

            if (progress == null)
            {
                throw new ArgumentNullException(nameof(progress));
            }

            byte[] runtimeDll = File.ReadAllBytes(payload.RuntimeDllPath);
            var files = new List<PatchOutputFile>();

            progress.Report("訳文から言語リソースを作成しています…");
            files.Add(BuildSatellite(gameDirectory));

            progress.Report("日本語フォントを作成しています…");
            files.Add(BuildFont());

            progress.Report("ゲーム本体（RogueLegacy.exe）を修正しています…");
            files.Add(new PatchOutputFile(
                PatchLayout.GameExecutable,
                GameAssemblyPatcher.Patch(ReadGameFile(gameDirectory, PatchLayout.GameExecutable), runtimeDll, gameDirectory)));

            progress.Report("文字表示の処理（DS2DEngine.dll）を修正しています…");
            files.Add(new PatchOutputFile(
                "DS2DEngine.dll",
                EngineAssemblyPatcher.Patch(ReadGameFile(gameDirectory, "DS2DEngine.dll"), runtimeDll, gameDirectory)));

            files.AddRange(BuildSpriteSheets(gameDirectory, progress));

            files.Add(new PatchOutputFile(PatchLayout.RuntimeDll, runtimeDll));
            files.Add(new PatchOutputFile(PatchLayout.NameTable, File.ReadAllBytes(payload.NameTablePath)));
            return new PatchOutput(files);
        }

        /// <summary>訳文から言語リソース DLL を作る。仕様（名前・バージョンなど）は元の DLL から引き継ぐ。</summary>
        private PatchOutputFile BuildSatellite(string gameDirectory)
        {
            TranslationTable table = TranslationTable.LoadDirectory(payload.TranslationDirectory);
            IReadOnlyList<string> problems = table.Validate();
            if (problems.Count > 0)
            {
                throw new PatchException("訳文に問題があります（配布ファイルが壊れている可能性があります）:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
            }

            SatelliteAssemblySpec spec = SatelliteAssemblySpecReader.Read(
                ReadGameFile(gameDirectory, SatelliteRelativePath), SatelliteRelativePath);
            return new PatchOutputFile(SatelliteRelativePath, SatelliteAssemblyBuilder.Build(table.Entries, spec));
        }

        /// <summary>フォント素材から XNB 形式のフォントを作る（ゲームと同じく DXT3 圧縮）。</summary>
        private PatchOutputFile BuildFont()
        {
            FontAtlas atlas = FontAtlasFile.Load(payload.FontImagePath, payload.FontMetricsPath);
            return new PatchOutputFile(FontRelativePath, SpriteFontXnbWriter.Write(atlas, FontTextureFormat.Dxt3));
        }

        /// <summary>見出し画像を、シートごとに元のスプライトシートへ組み込む。</summary>
        private IEnumerable<PatchOutputFile> BuildSpriteSheets(string gameDirectory, IProgress<string> progress)
        {
            IReadOnlyList<HeadingEntry> entries = HeadingManifest.Load(payload.HeadingManifestPath);
            Func<string, RgbaImage> loadLayer = fileName => RgbaImage.LoadPng(Path.Combine(payload.HeadingDirectory, fileName));

            // シート名の出現順に処理する（出力の順序を一覧ファイルの順にそろえる）
            foreach (string sheet in entries.Select(e => e.SheetName).Distinct(StringComparer.Ordinal).ToList())
            {
                progress.Report("見出し画像を合成しています（" + sheet + "）…");
                string texturePath = Path.Combine(SpriteSheetDirectory, sheet + ".xnb");
                string xmlPath = Path.Combine(SpriteSheetDirectory, sheet + ".xml");

                XnbTexture texture = XnbTexture.Parse(ReadGameFile(gameDirectory, texturePath), texturePath);
                SpriteSheetXml xml = SpriteSheetXml.Parse(DecodeUtf8(ReadGameFile(gameDirectory, xmlPath), xmlPath), xmlPath);
                List<HeadingEntry> sheetEntries = entries.Where(e => string.Equals(e.SheetName, sheet, StringComparison.Ordinal)).ToList();

                SpriteSheetPatchResult result = SpriteSheetPatcher.ApplyHeadings(texture, xml, sheetEntries, loadLayer, sheet);
                yield return new PatchOutputFile(texturePath, result.Texture.ToFileBytes());
                // 元の XML と同じく BOM なしの UTF-8 で書く
                yield return new PatchOutputFile(xmlPath, new UTF8Encoding(false).GetBytes(result.Xml.Text));
            }
        }

        /// <summary>ゲームフォルダーのファイルを読む。</summary>
        private static byte[] ReadGameFile(string gameDirectory, string relativePath)
        {
            string path = Path.Combine(gameDirectory, relativePath);
            if (!File.Exists(path))
            {
                throw new PatchException("ゲームのファイル " + relativePath + " が見つかりません。");
            }

            return File.ReadAllBytes(path);
        }

        /// <summary>UTF-8 のテキストを読む（BOM があれば取り除く）。</summary>
        private static string DecodeUtf8(byte[] content, string displayName)
        {
            try
            {
                string text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content);
                return text.Length > 0 && text[0] == '﻿' ? text.Substring(1) : text;
            }
            catch (DecoderFallbackException ex)
            {
                throw new PatchException(displayName + " を UTF-8 のテキストとして読み取れません。", ex);
            }
        }
    }
}
