using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using Microsoft.Win32;
using RogueLegacyJa.Core.Patching;

namespace RogueLegacyJa.Core.Install
{
    /// <summary>見つかった Rogue Legacy のインストール 1 件。不変。</summary>
    public sealed class GameInstallation
    {
        /// <summary>情報を指定して作成する。</summary>
        public GameInstallation(string directory, string? version, string source)
        {
            Directory = directory ?? throw new ArgumentNullException(nameof(directory));
            Version = version;
            Source = source ?? throw new ArgumentNullException(nameof(source));
        }

        /// <summary>ゲームのフォルダー（RogueLegacy.exe のあるフォルダー）。</summary>
        public string Directory { get; }

        /// <summary>ランチャーが記録しているバージョン（不明なら null）。</summary>
        public string? Version { get; }

        /// <summary>情報の出どころ。</summary>
        public string Source { get; }
    }

    /// <summary>インストールの検索結果。不変。</summary>
    public sealed class InstallSearchResult
    {
        /// <summary>結果を指定して作成する。</summary>
        public InstallSearchResult(IEnumerable<GameInstallation> installations, IEnumerable<string> warnings)
        {
            Installations = (installations ?? throw new ArgumentNullException(nameof(installations))).ToList();
            Warnings = (warnings ?? throw new ArgumentNullException(nameof(warnings))).ToList();
        }

        /// <summary>見つかったインストール（実際にフォルダーと RogueLegacy.exe があるものだけ）。</summary>
        public IReadOnlyList<GameInstallation> Installations { get; }

        /// <summary>検索中に読めなかった情報などの説明。</summary>
        public IReadOnlyList<string> Warnings { get; }
    }

    /// <summary>
    /// Epic Games Launcher の情報ファイルの置き場所。不変。
    /// テストでは一時フォルダーを指定し、実際の環境では <see cref="FromEnvironment"/> で求める。
    /// </summary>
    public sealed class EpicLauncherPaths
    {
        /// <summary>置き場所を指定して作成する。</summary>
        /// <param name="localAppData">%LOCALAPPDATA%（不明なら null）。</param>
        /// <param name="programData">%ProgramData%（不明なら null）。</param>
        /// <param name="registryAppDataPaths">レジストリの AppDataPath の値（ランチャーのデータフォルダー）。</param>
        /// <param name="warnings">置き場所を求める途中で起きた問題の説明（レジストリを読めなかった等）。</param>
        public EpicLauncherPaths(string? localAppData, string? programData, IEnumerable<string> registryAppDataPaths, IEnumerable<string>? warnings = null)
        {
            LocalAppData = localAppData;
            ProgramData = programData;
            RegistryAppDataPaths = (registryAppDataPaths ?? throw new ArgumentNullException(nameof(registryAppDataPaths))).ToList();
            Warnings = (warnings ?? Enumerable.Empty<string>()).ToList();
        }

        /// <summary>%LOCALAPPDATA%。</summary>
        public string? LocalAppData { get; }

        /// <summary>%ProgramData%。</summary>
        public string? ProgramData { get; }

        /// <summary>レジストリに記録されたランチャーのデータフォルダー。</summary>
        public IReadOnlyList<string> RegistryAppDataPaths { get; }

        /// <summary>置き場所を求める途中で起きた問題の説明。</summary>
        public IReadOnlyList<string> Warnings { get; }

        /// <summary>
        /// 現在の環境から置き場所を求める。レジストリが読めない場合は、その旨を警告に残して既定の場所だけを使う。
        /// </summary>
        public static EpicLauncherPaths FromEnvironment()
        {
            var registryPaths = new List<string>();
            var warnings = new List<string>();
            AddRegistryValue(registryPaths, warnings, Registry.CurrentUser, @"SOFTWARE\Epic Games\EpicGamesLauncher");
            AddRegistryValue(registryPaths, warnings, Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Epic Games\EpicGamesLauncher");
            AddRegistryValue(registryPaths, warnings, Registry.LocalMachine, @"SOFTWARE\Epic Games\EpicGamesLauncher");
            return new EpicLauncherPaths(
                NullIfEmpty(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
                NullIfEmpty(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)),
                registryPaths,
                warnings);
        }

        /// <summary>レジストリの AppDataPath（Epic Games Launcher のデータフォルダー）を読み、値があれば一覧に加える。読めなければ警告に残して続ける。</summary>
        private static void AddRegistryValue(List<string> paths, List<string> warnings, RegistryKey root, string subKey)
        {
            try
            {
                using (RegistryKey? key = root.OpenSubKey(subKey))
                {
                    if (key?.GetValue("AppDataPath") is string value && value.Length > 0)
                    {
                        paths.Add(value);
                    }
                }
            }
            catch (Exception ex) when (ex is SecurityException || ex is UnauthorizedAccessException || ex is IOException)
            {
                // 読めないキーは情報源の 1 つが使えないだけなので、警告に残してほかの場所の検索を続ける
                warnings.Add("レジストリ " + root.Name + "\\" + subKey + " を読み取れません: " + ex.Message);
            }
        }

        /// <summary>空文字列を null にする（それ以外はそのまま返す）。</summary>
        private static string? NullIfEmpty(string value)
        {
            return string.IsNullOrEmpty(value) ? null : value;
        }
    }

    /// <summary>
    /// Epic Games 版 Rogue Legacy のインストール先を探す。
    ///
    /// ランチャーの情報ファイル（新旧両方の形式）から Rogue Legacy のカタログ ID を持つものを探し、
    /// 実際にフォルダーと RogueLegacy.exe が存在するものだけを返す。
    /// </summary>
    public sealed class EpicInstallLocator
    {
        private const string Eglv2DirectoryName = "com.epicgames.eglv2";
        private const string InstallationsFileName = "installations.jsonl";

        private readonly EpicLauncherPaths paths;

        /// <summary>情報ファイルの置き場所を指定して作成する。</summary>
        public EpicInstallLocator(EpicLauncherPaths paths)
        {
            this.paths = paths ?? throw new ArgumentNullException(nameof(paths));
        }

        /// <summary>インストール先を探す。</summary>
        public InstallSearchResult Locate()
        {
            var warnings = new List<string>(paths.Warnings);
            var records = new List<EpicInstallRecord>();

            foreach (string jsonl in InstallationsJsonlCandidates(warnings))
            {
                string? text = TryReadText(jsonl, warnings);
                if (text != null)
                {
                    records.AddRange(EpicLauncherData.ParseInstallationsJsonl(SplitLines(text), jsonl, warnings));
                }
            }

            foreach (string manifestDirectory in ManifestDirectoryCandidates(warnings))
            {
                foreach (string item in EnumerateManifestItems(manifestDirectory, warnings))
                {
                    string? text = TryReadText(item, warnings);
                    EpicInstallRecord? record = text == null ? null : EpicLauncherData.ParseManifestItem(text, item, warnings);
                    if (record != null)
                    {
                        records.Add(record);
                    }
                }
            }

            if (paths.ProgramData != null)
            {
                string launcherInstalled = Path.Combine(paths.ProgramData, "Epic", "UnrealEngineLauncher", "LauncherInstalled.dat");
                string? text = TryReadText(launcherInstalled, warnings);
                if (text != null)
                {
                    records.AddRange(EpicLauncherData.ParseLauncherInstalled(text, launcherInstalled, warnings));
                }
            }

            // 同じフォルダーが複数の情報源に載っていることがあるため、フォルダーで重複を除く
            var installations = new List<GameInstallation>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (EpicInstallRecord record in records.Where(RogueLegacyEpicIds.Matches))
            {
                string? directory = NormalizeDirectory(record.InstallDirectory, warnings);
                if (directory == null || !seen.Add(directory))
                {
                    continue;
                }

                if (File.Exists(Path.Combine(directory, PatchLayout.GameExecutable)))
                {
                    installations.Add(new GameInstallation(directory, record.Version, record.Source));
                }
                else
                {
                    warnings.Add("ランチャーの記録にあるフォルダーに " + PatchLayout.GameExecutable + " がありません: " + directory);
                }
            }

            return new InstallSearchResult(installations, warnings);
        }

        /// <summary>新しいランチャーの installations.jsonl の候補（重複を除く）。</summary>
        private IReadOnlyList<string> InstallationsJsonlCandidates(ICollection<string> warnings)
        {
            var candidates = new List<string>();
            if (paths.LocalAppData != null)
            {
                candidates.Add(Path.Combine(paths.LocalAppData, Eglv2DirectoryName, InstallationsFileName));
            }

            candidates.AddRange(paths.RegistryAppDataPaths.Select(p => CombineOrNull(p, InstallationsFileName, warnings)).OfType<string>());
            return Distinct(candidates, warnings);
        }

        /// <summary>従来のランチャーのマニフェストフォルダーの候補（重複を除く）。</summary>
        private IReadOnlyList<string> ManifestDirectoryCandidates(ICollection<string> warnings)
        {
            var candidates = paths.RegistryAppDataPaths.Select(p => CombineOrNull(p, "Manifests", warnings)).OfType<string>().ToList();
            if (paths.ProgramData != null)
            {
                candidates.Add(Path.Combine(paths.ProgramData, "Epic", "EpicGamesLauncher", "Data", "Manifests"));
            }

            return Distinct(candidates, warnings);
        }

        /// <summary>レジストリ由来のフォルダーにファイル名を連結する。パスとして不正なら警告に残して null を返す。</summary>
        private static string? CombineOrNull(string directory, string name, ICollection<string> warnings)
        {
            try
            {
                return Path.Combine(directory, name);
            }
            catch (ArgumentException ex)
            {
                warnings.Add("ランチャーのデータフォルダーのパスを解釈できません（" + directory + "）: " + ex.Message);
                return null;
            }
        }

        /// <summary>フォルダー内の *.item（旧形式のインストール情報）を名前順に列挙する。フォルダーがなければ空、読めなければ警告に残して空を返す。</summary>
        private static IEnumerable<string> EnumerateManifestItems(string directory, ICollection<string> warnings)
        {
            if (!Directory.Exists(directory))
            {
                return Array.Empty<string>();
            }

            try
            {
                return Directory.GetFiles(directory, "*.item", SearchOption.TopDirectoryOnly)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                warnings.Add(directory + " を読み取れません: " + ex.Message);
                return Array.Empty<string>();
            }
        }

        /// <summary>ファイルがあれば UTF-8 で読む。読めなければ説明を warnings に加えて null を返す。</summary>
        private static string? TryReadText(string path, ICollection<string> warnings)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                // ランチャーが書き込み中でも読めるよう、共有読み取りで開く
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                {
                    return reader.ReadToEnd();
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                warnings.Add(path + " を読み取れません: " + ex.Message);
                return null;
            }
        }

        /// <summary>文字列を行に分ける（改行は \r\n と \n の両方に対応する）。</summary>
        private static IEnumerable<string> SplitLines(string text)
        {
            return text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
        }

        /// <summary>パスを絶対パスにそろえる。パスとして解釈できなければ警告に残して null を返す（その記録は使わない）。</summary>
        private static string? NormalizeDirectory(string directory, ICollection<string> warnings)
        {
            try
            {
                return Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException || ex is SecurityException)
            {
                warnings.Add("ランチャーの記録にあるパスを解釈できません（" + directory + "）: " + ex.Message);
                return null;
            }
        }

        /// <summary>パスを正規化し、大文字小文字を区別せずに重複を除く（正規化できないパスは除く）。</summary>
        private static IReadOnlyList<string> Distinct(IEnumerable<string> paths, ICollection<string> warnings)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            foreach (string path in paths)
            {
                string? normalized = NormalizeDirectory(path, warnings);
                if (normalized != null && seen.Add(normalized))
                {
                    result.Add(normalized);
                }
            }

            return result;
        }
    }
}
