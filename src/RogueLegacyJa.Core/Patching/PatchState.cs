using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Xml;

namespace RogueLegacyJa.Core.Patching
{
    /// <summary>パッチ処理の段階。</summary>
    public enum PatchPhase
    {
        /// <summary>日本語化の途中（バックアップ作成・書き換えの最中）。この状態で残っていれば中断されたことを表す。</summary>
        Applying,

        /// <summary>日本語化が完了している。</summary>
        Applied,

        /// <summary>元に戻す処理の途中。この状態で残っていれば中断されたことを表す。</summary>
        Restoring,
    }

    /// <summary>書き換えたファイル 1 件の記録。不変。</summary>
    public sealed class PatchedFileRecord
    {
        /// <summary>記録を指定して作成する。</summary>
        public PatchedFileRecord(string relativePath, string originalSha256, string patchedSha256)
        {
            RelativePath = RelativePaths.Validate(relativePath);
            OriginalSha256 = FileHash.Normalize(originalSha256);
            PatchedSha256 = FileHash.Normalize(patchedSha256);
        }

        /// <summary>ゲームフォルダーからの相対パス。</summary>
        public string RelativePath { get; }

        /// <summary>書き換える前の内容の SHA-256。</summary>
        public string OriginalSha256 { get; }

        /// <summary>書き換えた後の内容の SHA-256。</summary>
        public string PatchedSha256 { get; }
    }

    /// <summary>ゲームの言語設定を変更した記録。元に戻すときに使う。不変。</summary>
    public sealed class ConfigChangeRecord
    {
        /// <summary>記録を指定して作成する。</summary>
        /// <param name="changed">設定ファイルを書き換えたかどうか（もともと日本語スロットだった場合などは false）。</param>
        /// <param name="fileExisted">変更前に設定ファイルが存在したかどうか。</param>
        /// <param name="originalLanguage">変更前の言語の設定値。Language 行がなかった場合は null。</param>
        public ConfigChangeRecord(bool changed, bool fileExisted, string? originalLanguage)
        {
            Changed = changed;
            FileExisted = fileExisted;
            OriginalLanguage = originalLanguage;
        }

        /// <summary>設定ファイルを書き換えたかどうか。</summary>
        public bool Changed { get; }

        /// <summary>変更前に設定ファイルが存在したかどうか。</summary>
        public bool FileExisted { get; }

        /// <summary>変更前の言語の設定値（Language 行がなかった場合は null）。</summary>
        public string? OriginalLanguage { get; }
    }

    /// <summary>
    /// ゲームフォルダーに保存するパッチの状態（RogueLegacyJa\state.json の内容）。不変。
    ///
    /// 処理を始める前に「適用中」として保存し、完了したら「適用済み」に更新する。
    /// 途中で強制終了しても、次回起動時に状態ファイルから中断を検出して元に戻せる。
    /// 利用者を特定できる情報（ユーザー名を含むパスなど）は保存しない。
    /// </summary>
    public sealed class PatchState
    {
        /// <summary>状態ファイルの書式の版。互換性のない変更をしたら上げる。</summary>
        public const int CurrentFormatVersion = 1;

        /// <summary>状態を指定して作成する。</summary>
        public PatchState(
            string toolVersion,
            string gameVersion,
            PatchPhase phase,
            IEnumerable<PatchedFileRecord> files,
            IEnumerable<string> addedFiles,
            ConfigChangeRecord? config)
        {
            ToolVersion = toolVersion ?? throw new ArgumentNullException(nameof(toolVersion));
            GameVersion = gameVersion ?? throw new ArgumentNullException(nameof(gameVersion));
            Phase = phase;
            Files = (files ?? throw new ArgumentNullException(nameof(files))).ToList();
            AddedFiles = (addedFiles ?? throw new ArgumentNullException(nameof(addedFiles))).Select(RelativePaths.Validate).ToList();
            Config = config;
        }

        /// <summary>状態を書いたパッチツールのバージョン。</summary>
        public string ToolVersion { get; }

        /// <summary>適用したゲームのバージョン名。</summary>
        public string GameVersion { get; }

        /// <summary>処理の段階。</summary>
        public PatchPhase Phase { get; }

        /// <summary>書き換えたファイル。</summary>
        public IReadOnlyList<PatchedFileRecord> Files { get; }

        /// <summary>追加したファイルの相対パス。</summary>
        public IReadOnlyList<string> AddedFiles { get; }

        /// <summary>言語設定の変更の記録（まだ変更していなければ null）。</summary>
        public ConfigChangeRecord? Config { get; }

        /// <summary>段階だけを変えた新しい状態を返す。</summary>
        public PatchState WithPhase(PatchPhase phase)
        {
            return new PatchState(ToolVersion, GameVersion, phase, Files, AddedFiles, Config);
        }

        /// <summary>言語設定の変更の記録を加えた新しい状態を返す。</summary>
        public PatchState WithConfig(ConfigChangeRecord config)
        {
            return new PatchState(ToolVersion, GameVersion, Phase, Files, AddedFiles, config ?? throw new ArgumentNullException(nameof(config)));
        }

        /// <summary>
        /// 指定したファイルの記録を除いた新しい状態を返す（パスの大文字・小文字は区別しない）。
        /// 「元に戻す」で、日本語化の後に変更されたため触らないと決めたファイルを記録から外すのに使う。
        /// </summary>
        public PatchState WithoutFiles(IEnumerable<string> relativePaths)
        {
            var excluded = new HashSet<string>(relativePaths ?? throw new ArgumentNullException(nameof(relativePaths)), StringComparer.OrdinalIgnoreCase);
            return new PatchState(ToolVersion, GameVersion, Phase, Files.Where(f => !excluded.Contains(f.RelativePath)), AddedFiles, Config);
        }

        /// <summary>相対パスから書き換えたファイルの記録を探す。</summary>
        public PatchedFileRecord? FindFile(string relativePath)
        {
            return Files.FirstOrDefault(f => string.Equals(f.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// <see cref="PatchState"/> と JSON の相互変換。
    /// </summary>
    public static class PatchStateSerializer
    {
        private const string PhaseApplying = "applying";
        private const string PhaseApplied = "applied";
        private const string PhaseRestoring = "restoring";

        /// <summary>状態を JSON（UTF-8、BOM なし、インデント付き）に変換する。</summary>
        public static byte[] Serialize(PatchState state)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            var dto = new PatchStateDto
            {
                FormatVersion = PatchState.CurrentFormatVersion,
                ToolVersion = state.ToolVersion,
                GameVersion = state.GameVersion,
                Phase = FormatPhase(state.Phase),
                Files = state.Files.Select(f => new PatchedFileDto
                {
                    Path = f.RelativePath,
                    OriginalSha256 = f.OriginalSha256,
                    PatchedSha256 = f.PatchedSha256,
                }).ToList(),
                AddedFiles = state.AddedFiles.ToList(),
                Config = state.Config == null ? null : new ConfigChangeDto
                {
                    Changed = state.Config.Changed,
                    FileExisted = state.Config.FileExisted,
                    OriginalLanguage = state.Config.OriginalLanguage,
                },
            };

            using (var stream = new MemoryStream())
            {
                using (XmlDictionaryWriter writer = JsonReaderWriterFactory.CreateJsonWriter(stream, new UTF8Encoding(false), ownsStream: false, indent: true))
                {
                    new DataContractJsonSerializer(typeof(PatchStateDto)).WriteObject(writer, dto);
                    writer.Flush();
                }

                return stream.ToArray();
            }
        }

        /// <summary>JSON から状態を復元する。</summary>
        /// <exception cref="PatchException">JSON として読めない、または内容が不正な場合。</exception>
        public static PatchState Deserialize(byte[] json)
        {
            if (json == null)
            {
                throw new ArgumentNullException(nameof(json));
            }

            PatchStateDto? dto;
            try
            {
                using (var stream = new MemoryStream(json, writable: false))
                {
                    dto = new DataContractJsonSerializer(typeof(PatchStateDto)).ReadObject(stream) as PatchStateDto;
                }
            }
            catch (Exception ex) when (IsMalformedJsonError(ex))
            {
                throw new PatchException("状態ファイルを JSON として読み取れません。", ex);
            }

            if (dto == null)
            {
                throw new PatchException("状態ファイルが空です。");
            }

            if (dto.FormatVersion != PatchState.CurrentFormatVersion)
            {
                throw new PatchException("状態ファイルの書式の版 (" + dto.FormatVersion + ") に対応していません。");
            }

            try
            {
                return new PatchState(
                    Require(dto.ToolVersion, "toolVersion"),
                    Require(dto.GameVersion, "gameVersion"),
                    ParsePhase(dto.Phase),
                    // 配列の要素が null（"files":[null] のような破損）でも、壊れた状態ファイルとして扱えるよう PatchException にする
                    Require(dto.Files, "files").Select(f => f ?? throw new PatchException("状態ファイルの files に空の要素があります。")).Select(f => new PatchedFileRecord(
                        Require(f.Path, "files.path"),
                        Require(f.OriginalSha256, "files.originalSha256"),
                        Require(f.PatchedSha256, "files.patchedSha256"))),
                    Require(dto.AddedFiles, "addedFiles"),
                    dto.Config == null ? null : new ConfigChangeRecord(dto.Config.Changed, dto.Config.FileExisted, dto.Config.OriginalLanguage));
            }
            catch (ArgumentException ex)
            {
                // パスやハッシュの形式が不正（改ざんや破損）
                throw new PatchException("状態ファイルの内容が不正です: " + ex.Message, ex);
            }
        }

        /// <summary>
        /// 壊れた JSON を読んだときにシリアライザーが投げる例外かどうか。
        /// DataContractJsonSerializer は SerializationException だけでなく、内容によっては XmlException（停電などでゼロ埋めになったファイル）や
        /// IndexOutOfRangeException（配列の括弧が欠けたファイル）なども投げる。これらを取りこぼすと画面に「予期しないエラー」が出て
        /// 「元に戻す」も使えなくなるため、処理を続けられない致命的な例外（メモリー不足・スレッドの中止）以外はすべて
        /// 「状態ファイルが壊れている」として扱う（読み取るのはメモリー上のバイト列だけなので、ほかの原因の例外は起こらない）。
        /// </summary>
        private static bool IsMalformedJsonError(Exception exception)
        {
            return !(exception is OutOfMemoryException || exception is ThreadAbortException);
        }

        /// <summary>状態ファイルに必須の項目があることを確かめる。なければ PatchException。</summary>
        private static T Require<T>(T? value, string name)
            where T : class
        {
            return value ?? throw new PatchException("状態ファイルに " + name + " がありません。");
        }

        /// <summary>段階を、状態ファイルに書く文字列にする。</summary>
        private static string FormatPhase(PatchPhase phase)
        {
            switch (phase)
            {
                case PatchPhase.Applying:
                    return PhaseApplying;
                case PatchPhase.Applied:
                    return PhaseApplied;
                case PatchPhase.Restoring:
                    return PhaseRestoring;
                default:
                    throw new ArgumentOutOfRangeException(nameof(phase), phase, "未知の段階です。");
            }
        }

        /// <summary>状態ファイルの文字列を段階にする。未知の値なら PatchException。</summary>
        private static PatchPhase ParsePhase(string? phase)
        {
            switch (phase)
            {
                case PhaseApplying:
                    return PatchPhase.Applying;
                case PhaseApplied:
                    return PatchPhase.Applied;
                case PhaseRestoring:
                    return PatchPhase.Restoring;
                default:
                    throw new PatchException("状態ファイルの段階 (" + (phase ?? "なし") + ") が不正です。");
            }
        }

        /// <summary>JSON の形（シリアライザー専用。外部には公開しない）。</summary>
        [DataContract]
        private sealed class PatchStateDto
        {
            [DataMember(Name = "formatVersion", Order = 0)]
            public int FormatVersion { get; set; }

            [DataMember(Name = "toolVersion", Order = 1)]
            public string? ToolVersion { get; set; }

            [DataMember(Name = "gameVersion", Order = 2)]
            public string? GameVersion { get; set; }

            [DataMember(Name = "phase", Order = 3)]
            public string? Phase { get; set; }

            [DataMember(Name = "files", Order = 4)]
            public List<PatchedFileDto>? Files { get; set; }

            [DataMember(Name = "addedFiles", Order = 5)]
            public List<string>? AddedFiles { get; set; }

            [DataMember(Name = "config", Order = 6, EmitDefaultValue = false)]
            public ConfigChangeDto? Config { get; set; }
        }

        /// <summary>書き換えたファイル 1 件の JSON の形。</summary>
        [DataContract]
        private sealed class PatchedFileDto
        {
            [DataMember(Name = "path", Order = 0)]
            public string? Path { get; set; }

            [DataMember(Name = "originalSha256", Order = 1)]
            public string? OriginalSha256 { get; set; }

            [DataMember(Name = "patchedSha256", Order = 2)]
            public string? PatchedSha256 { get; set; }
        }

        /// <summary>言語設定の変更の記録の JSON の形。</summary>
        [DataContract]
        private sealed class ConfigChangeDto
        {
            [DataMember(Name = "changed", Order = 0)]
            public bool Changed { get; set; }

            [DataMember(Name = "fileExisted", Order = 1)]
            public bool FileExisted { get; set; }

            [DataMember(Name = "originalLanguage", Order = 2)]
            public string? OriginalLanguage { get; set; }
        }
    }
}
