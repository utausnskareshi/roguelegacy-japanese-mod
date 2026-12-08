using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RogueLegacyJa.Core.Localization;

namespace RogueLegacyJa.Core.Patching
{
    /// <summary>
    /// 配布物に同梱する、日本語化に使う素材（すべてこのプロジェクトで作成したもの）の置き場所。不変。
    ///
    /// 配布物の data フォルダーの構成:
    /// <code>
    /// data\
    ///   translation\*.tsv        訳文（文字列 ID と日本語訳）
    ///   names.tsv                主人公の名前の表示用対応表（英字 → カタカナ）
    ///   font\font.png, font.tsv  日本語フォントの文字画像と文字情報
    ///   headings\headings.tsv    見出し画像の一覧
    ///   headings\*.png           見出し画像
    ///   RogueLegacyJa.Runtime.dll 補助 DLL
    /// </code>
    /// ゲームのファイルは含まない（ゲームのファイルは、利用者の PC にあるものを読み込んで加工する）。
    /// </summary>
    public sealed class PatchPayload
    {
        /// <summary>素材フォルダーの中の各ファイルのパスを決める（外部からは Load を使う）。</summary>
        private PatchPayload(string directory)
        {
            Directory = directory;
            TranslationDirectory = Path.Combine(directory, "translation");
            NameTablePath = Path.Combine(directory, "names.tsv");
            FontImagePath = Path.Combine(directory, "font", "font.png");
            FontMetricsPath = Path.Combine(directory, "font", "font.tsv");
            HeadingDirectory = Path.Combine(directory, "headings");
            HeadingManifestPath = Path.Combine(HeadingDirectory, "headings.tsv");
            RuntimeDllPath = Path.Combine(directory, PatchLayout.RuntimeDll);
        }

        /// <summary>素材のフォルダー（data）。</summary>
        public string Directory { get; }

        /// <summary>訳文ファイルのフォルダー。</summary>
        public string TranslationDirectory { get; }

        /// <summary>名前の表示用対応表。</summary>
        public string NameTablePath { get; }

        /// <summary>フォントの文字画像。</summary>
        public string FontImagePath { get; }

        /// <summary>フォントの文字情報。</summary>
        public string FontMetricsPath { get; }

        /// <summary>見出し画像のフォルダー。</summary>
        public string HeadingDirectory { get; }

        /// <summary>見出し画像の一覧。</summary>
        public string HeadingManifestPath { get; }

        /// <summary>補助 DLL。</summary>
        public string RuntimeDllPath { get; }

        /// <summary>
        /// 素材のフォルダーを確認して読み込む（ファイルの中身は読まない）。
        /// </summary>
        /// <param name="directory">素材のフォルダー（配布物の data フォルダー）。</param>
        /// <exception cref="PatchException">必要なファイルが欠けている場合。</exception>
        public static PatchPayload Load(string directory)
        {
            if (string.IsNullOrEmpty(directory))
            {
                throw new ArgumentException("素材のフォルダーを指定してください。", nameof(directory));
            }

            var payload = new PatchPayload(Path.GetFullPath(directory));
            var missing = new List<string>();
            // 翻訳ファイルの数え方は、実際に読み込むときと同じ規則にする（ui.tsv~ などは数えない）
            if (!System.IO.Directory.Exists(payload.TranslationDirectory)
                || TranslationTable.GetTranslationFiles(payload.TranslationDirectory).Count == 0)
            {
                missing.Add(@"translation\*.tsv");
            }

            missing.AddRange(new[]
                {
                    payload.NameTablePath,
                    payload.FontImagePath,
                    payload.FontMetricsPath,
                    payload.HeadingManifestPath,
                    payload.RuntimeDllPath,
                }
                .Where(path => !File.Exists(path))
                .Select(path => GetRelativePath(payload.Directory, path)));

            if (missing.Count > 0)
            {
                throw new PatchException(
                    "日本語化に必要なファイルが見つかりません（" + string.Join("、", missing) + "）。" +
                    "配布された ZIP ファイルをすべて展開してから、展開先のフォルダーにあるパッチツールを起動してください。");
            }

            return payload;
        }

        /// <summary>baseDirectory からの相対パスを返す（その下にないパスはそのまま返す）。</summary>
        private static string GetRelativePath(string baseDirectory, string path)
        {
            string prefix = baseDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? path.Substring(prefix.Length) : path;
        }
    }
}
