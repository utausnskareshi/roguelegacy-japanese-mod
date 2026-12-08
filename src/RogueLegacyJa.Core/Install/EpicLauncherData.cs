using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace RogueLegacyJa.Core.Install
{
    /// <summary>
    /// Epic Games Launcher が記録しているインストール情報 1 件（ランチャーの版による書式の違いを吸収した共通の形）。不変。
    /// </summary>
    public sealed class EpicInstallRecord
    {
        /// <summary>情報を指定して作成する。</summary>
        /// <param name="installDirectory">インストール先のフォルダー。</param>
        /// <param name="catalogNamespace">カタログの名前空間 ID。</param>
        /// <param name="catalogItemId">カタログのアイテム ID。</param>
        /// <param name="artifactId">アーティファクト ID（旧形式では AppName）。</param>
        /// <param name="version">インストールされているバージョン（不明なら null）。</param>
        /// <param name="source">情報の出どころ（エラーメッセージ用のファイル名）。</param>
        public EpicInstallRecord(string installDirectory, string? catalogNamespace, string? catalogItemId, string? artifactId, string? version, string source)
        {
            InstallDirectory = installDirectory ?? throw new ArgumentNullException(nameof(installDirectory));
            CatalogNamespace = catalogNamespace;
            CatalogItemId = catalogItemId;
            ArtifactId = artifactId;
            Version = version;
            Source = source ?? throw new ArgumentNullException(nameof(source));
        }

        /// <summary>インストール先のフォルダー。</summary>
        public string InstallDirectory { get; }

        /// <summary>カタログの名前空間 ID。</summary>
        public string? CatalogNamespace { get; }

        /// <summary>カタログのアイテム ID。</summary>
        public string? CatalogItemId { get; }

        /// <summary>アーティファクト ID（旧形式では AppName）。</summary>
        public string? ArtifactId { get; }

        /// <summary>インストールされているバージョン。</summary>
        public string? Version { get; }

        /// <summary>情報の出どころ。</summary>
        public string Source { get; }
    }

    /// <summary>
    /// Epic Games 版 Rogue Legacy を識別する ID（Epic のカタログ上の値）。
    /// </summary>
    public static class RogueLegacyEpicIds
    {
        /// <summary>カタログの名前空間 ID。</summary>
        public const string CatalogNamespace = "66ce501aea0a424cb80cfe5f31f80f03";

        /// <summary>カタログのアイテム ID。</summary>
        public const string CatalogItemId = "a079b2d882af49eeb742859635654c83";

        /// <summary>アーティファクト ID（旧形式のランチャーでは AppName）。</summary>
        public const string ArtifactId = "01f1e8046e9e433db190a611a0411579";

        /// <summary>インストール情報が Rogue Legacy のものかどうか。</summary>
        public static bool Matches(EpicInstallRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            bool catalogMatches = EqualsId(record.CatalogNamespace, CatalogNamespace) && EqualsId(record.CatalogItemId, CatalogItemId);
            return catalogMatches || EqualsId(record.ArtifactId, ArtifactId);
        }

        /// <summary>Epic の ID を、大文字小文字を区別せずに比べる。</summary>
        private static bool EqualsId(string? actual, string expected)
        {
            return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Epic Games Launcher のインストール情報ファイルを解析する（ファイルに依存しない純粋関数）。
    ///
    /// 対応している書式:
    ///   ・installations.jsonl（新しいランチャー）: 1 行 1 件の JSON。同じ installationId の行が複数あれば後の行が有効で、
    ///     "deleted": true の行はアンインストールを表す。先頭行はファイル全体の情報（installationId を持たない）。
    ///   ・Manifests\*.item（従来のランチャー）: 1 ファイル 1 件の JSON。
    ///   ・LauncherInstalled.dat（従来のランチャー）: InstallationList 配列を持つ JSON。
    /// </summary>
    public static class EpicLauncherData
    {
        /// <summary>
        /// installations.jsonl を解析し、現在インストールされているものの一覧を返す。
        /// </summary>
        /// <param name="lines">ファイルの各行。</param>
        /// <param name="source">エラーメッセージに出すファイル名。</param>
        /// <param name="warnings">読めなかった行の説明を追加するリスト。</param>
        public static IReadOnlyList<EpicInstallRecord> ParseInstallationsJsonl(IEnumerable<string> lines, string source, ICollection<string> warnings)
        {
            if (lines == null)
            {
                throw new ArgumentNullException(nameof(lines));
            }

            if (warnings == null)
            {
                throw new ArgumentNullException(nameof(warnings));
            }

            // installationId ごとに最後の行を有効にする（登録順も保つ）
            var latest = new Dictionary<string, EpicInstallRecord?>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            int lineNumber = 0;
            foreach (string rawLine in lines)
            {
                lineNumber++;
                string line = rawLine.Trim().TrimStart('﻿');
                if (line.Length == 0)
                {
                    continue;
                }

                IDictionary<string, object>? entry = ParseObject(line, source + " の " + lineNumber + " 行目", warnings);
                string? installationId = entry == null ? null : GetString(entry, "installationId");
                if (entry == null || installationId == null)
                {
                    continue; // 読めない行、またはファイル全体の情報の行
                }

                if (!latest.ContainsKey(installationId))
                {
                    order.Add(installationId);
                }

                string? directory = GetString(entry, "dir");
                latest[installationId] = GetBoolean(entry, "deleted") || directory == null
                    ? null
                    : new EpicInstallRecord(
                        directory,
                        GetString(entry, "namespace"),
                        GetString(entry, "itemId"),
                        GetString(entry, "artifactId"),
                        GetString(entry, "version") ?? GetString(entry, "pendingVersion"),
                        source);
            }

            return order.Select(id => latest[id]).Where(r => r != null).Select(r => r!).ToList();
        }

        /// <summary>
        /// 従来のランチャーのマニフェスト（*.item）を解析する。
        /// </summary>
        /// <returns>インストール情報。インストール先が書かれていなければ null。</returns>
        public static EpicInstallRecord? ParseManifestItem(string json, string source, ICollection<string> warnings)
        {
            IDictionary<string, object>? item = ParseObject(json, source, warnings);
            string? directory = item == null ? null : GetString(item, "InstallLocation");
            if (item == null || directory == null)
            {
                return null;
            }

            return new EpicInstallRecord(
                directory,
                GetString(item, "CatalogNamespace"),
                GetString(item, "CatalogItemId"),
                GetString(item, "AppName"),
                GetString(item, "AppVersionString"),
                source);
        }

        /// <summary>
        /// 従来のランチャーの LauncherInstalled.dat を解析する。
        /// </summary>
        public static IReadOnlyList<EpicInstallRecord> ParseLauncherInstalled(string json, string source, ICollection<string> warnings)
        {
            IDictionary<string, object>? root = ParseObject(json, source, warnings);
            if (root == null || !root.TryGetValue("InstallationList", out object? list) || !(list is object[] entries))
            {
                return Array.Empty<EpicInstallRecord>();
            }

            return entries
                .OfType<IDictionary<string, object>>()
                .Select(entry => new
                {
                    Entry = entry,
                    Directory = GetString(entry, "InstallLocation"),
                })
                .Where(x => x.Directory != null)
                .Select(x => new EpicInstallRecord(
                    x.Directory!,
                    GetString(x.Entry, "NamespaceId"),
                    GetString(x.Entry, "ItemId"),
                    GetString(x.Entry, "ArtifactId") ?? GetString(x.Entry, "AppName"),
                    GetString(x.Entry, "AppVersion"),
                    source))
                .ToList();
        }

        /// <summary>JSON のオブジェクトを読む。読めなければ説明を warnings に加えて null を返す。</summary>
        private static IDictionary<string, object>? ParseObject(string json, string source, ICollection<string> warnings)
        {
            object? value;
            try
            {
                value = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException)
            {
                // ランチャーの書きかけのファイルなどで起こりうる（FormatException は "\u12" のような不正な \u エスケープで投げられる）。
                // ほかのゲームの記録が 1 つ壊れているだけでツールが起動できなくならないよう、警告として記録して検索を続ける
                warnings.Add(source + " を JSON として読み取れません: " + ex.Message);
                return null;
            }

            if (value is IDictionary<string, object> dictionary)
            {
                return dictionary;
            }

            warnings.Add(source + " の内容が想定した形式（JSON のオブジェクト）ではありません。");
            return null;
        }

        /// <summary>JSON オブジェクトから空でない文字列の値を取り出す。ない・文字列でない・空の場合は null。</summary>
        private static string? GetString(IDictionary<string, object> obj, string key)
        {
            return obj.TryGetValue(key, out object? value) && value is string text && text.Length > 0 ? text : null;
        }

        /// <summary>JSON オブジェクトから真偽値を取り出す。ない・真偽値でない場合は false。</summary>
        private static bool GetBoolean(IDictionary<string, object> obj, string key)
        {
            return obj.TryGetValue(key, out object? value) && value is bool flag && flag;
        }
    }
}
