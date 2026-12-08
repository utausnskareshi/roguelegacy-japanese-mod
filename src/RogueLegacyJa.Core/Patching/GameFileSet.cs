using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RogueLegacyJa.Core.Patching
{
    /// <summary>
    /// パッチで書き換える、ゲームに元からあるファイル 1 件。不変。
    /// 元の内容は大きさと SHA-256 で識別する（対応バージョンかどうかの判定と、バックアップの検証に使う）。
    /// </summary>
    public sealed class GameFile
    {
        /// <summary>ファイルの情報を指定して作成する。</summary>
        /// <param name="relativePath">ゲームフォルダーからの相対パス（区切りは \）。</param>
        /// <param name="size">元のファイルの大きさ（バイト）。</param>
        /// <param name="sha256">元のファイルの SHA-256（16 進数 64 文字）。</param>
        public GameFile(string relativePath, long size, string sha256)
        {
            RelativePath = RelativePaths.Validate(relativePath);
            if (size <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(size), "ファイルの大きさは 1 以上を指定してください。");
            }

            Size = size;
            Sha256 = FileHash.Normalize(sha256);
        }

        /// <summary>ゲームフォルダーからの相対パス。</summary>
        public string RelativePath { get; }

        /// <summary>元のファイルの大きさ（バイト）。</summary>
        public long Size { get; }

        /// <summary>元のファイルの SHA-256（大文字の 16 進数）。</summary>
        public string Sha256 { get; }
    }

    /// <summary>
    /// 対応するゲームのバージョンと、そのバージョンでパッチが書き換える・追加するファイルの一覧。不変。
    /// </summary>
    public sealed class GameFileSet
    {
        /// <summary>一覧を指定して作成する。</summary>
        /// <param name="versionName">画面に表示するバージョン名（例: Epic Games 版 1.4.1e）。</param>
        /// <param name="targets">書き換える既存ファイル。</param>
        /// <param name="addedFiles">新しく追加するファイルの相対パス。</param>
        public GameFileSet(string versionName, IEnumerable<GameFile> targets, IEnumerable<string> addedFiles)
        {
            VersionName = versionName ?? throw new ArgumentNullException(nameof(versionName));
            Targets = (targets ?? throw new ArgumentNullException(nameof(targets))).ToList();
            AddedFiles = (addedFiles ?? throw new ArgumentNullException(nameof(addedFiles))).Select(RelativePaths.Validate).ToList();

            // 同じパスが二重に登録されていると、バックアップや削除の判断が曖昧になるため受け付けない
            List<string> duplicates = Targets.Select(t => t.RelativePath)
                .Concat(AddedFiles)
                .GroupBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
            if (duplicates.Count > 0)
            {
                throw new ArgumentException("ファイルが重複して登録されています: " + string.Join(", ", duplicates), nameof(targets));
            }
        }

        /// <summary>画面に表示するバージョン名。</summary>
        public string VersionName { get; }

        /// <summary>書き換える既存ファイル。</summary>
        public IReadOnlyList<GameFile> Targets { get; }

        /// <summary>新しく追加するファイルの相対パス。</summary>
        public IReadOnlyList<string> AddedFiles { get; }

        /// <summary>
        /// Epic Games 版 Rogue Legacy 1.4.1e（このパッチの対応バージョン）。
        /// 値はインストール直後の元のファイルから求めたもの。
        /// </summary>
        public static GameFileSet EpicVersion141e { get; } = new GameFileSet(
            "Epic Games 版 1.4.1e",
            new[]
            {
                new GameFile("RogueLegacy.exe", 1622016, "FFB72F3AE0E7B6BDE5A7E67590D2AB32EBEBD26BA5982BFE1048B94652BE6103"),
                new GameFile("DS2DEngine.dll", 131072, "6876040B54C85526C0E8ACE781472334E17113EC2C845D018E2FB5584311F008"),
                new GameFile(@"zh\RogueLegacy.resources.dll", 136704, "7C1E7361007B87F6AF1106ECAEDDE47FF3742FFA5234CB42AE92E2CFD1EA3FD4"),
                new GameFile(@"Content\Fonts\NotoSansSC.xnb", 4277214, "CEA698CC2504A7E5D56D784BD4D3F8004BDB9BF2FA768EFF903919280B2E1895"),
                new GameFile(@"Content\GameSpritesheets\languageSpritesheet.xnb", 16777403, "E24BEC9297E938A5978A9985BA028084D00FAD3E38C7D172356E970B2F48A51C"),
                new GameFile(@"Content\GameSpritesheets\languageSpritesheet.xml", 22077, "8C3A4390CA1649656721DCD11885C950457E505EB72A540A64728287C167E1B9"),
                new GameFile(@"Content\GameSpritesheets\language2Spritesheet.xnb", 16777403, "53BD3606A1A640C61F291BAC14985F6BC9480F60275C22440F565579321CA7AC"),
                new GameFile(@"Content\GameSpritesheets\language2Spritesheet.xml", 12521, "CD80787528C5069632A1440C7859F1A287094C4DA6164FAC9989D7560CA2CCF3"),
                new GameFile(@"Content\GameSpritesheets\language3Spritesheet.xnb", 4194491, "B2DA682D1F649271085C42ACAB817BA92E8EA2B190046A6D17918E2D15445473"),
                new GameFile(@"Content\GameSpritesheets\language3Spritesheet.xml", 4663, "9035E9E2F72422271F8B69BCA1953738B511D2E6ABAAF4331E1E3C5A95881568"),
            },
            new[] { PatchLayout.RuntimeDll, PatchLayout.NameTable });

        /// <summary>相対パスから書き換え対象のファイルを探す（大文字小文字は区別しない）。</summary>
        public GameFile? FindTarget(string relativePath)
        {
            return Targets.FirstOrDefault(t => string.Equals(t.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>相対パスが「新しく追加するファイル」かどうか。</summary>
        public bool IsAddedFile(string relativePath)
        {
            return AddedFiles.Any(p => string.Equals(p, relativePath, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>ゲームフォルダーからの相対パスの検証。</summary>
    internal static class RelativePaths
    {
        /// <summary>
        /// 相対パスとして安全か（絶対パスや「..」でゲームフォルダーの外を指していないか）を確かめて返す。
        /// 状態ファイルの改ざんなどで、ゲームフォルダー外のファイルを書き換えないための防御。
        /// </summary>
        /// <exception cref="ArgumentException">安全でないパスの場合。</exception>
        public static string Validate(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
            {
                throw new ArgumentException("相対パスが空です。", nameof(relativePath));
            }

            if (Path.IsPathRooted(relativePath) || relativePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                throw new ArgumentException("相対パスが不正です: " + relativePath, nameof(relativePath));
            }

            string[] segments = relativePath.Split('\\', '/');
            if (segments.Any(s => s.Length == 0 || s == "." || s == ".."))
            {
                throw new ArgumentException("相対パスが不正です: " + relativePath, nameof(relativePath));
            }

            return relativePath;
        }
    }
}
