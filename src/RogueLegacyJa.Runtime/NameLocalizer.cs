using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RogueLegacyJa.Runtime
{
    /// <summary>
    /// 主人公の名前を「表示するときだけ」カタカナに置き換える。
    ///
    /// セーブデータに保存される名前は英字のまま変更しない。こうすることで、日本語化を
    /// 元に戻したあとの（かな文字を持たない）元のフォントでも、セーブデータが問題なく表示できる。
    ///
    /// 対応表はゲームフォルダー内の <c>RogueLegacyJa\names.tsv</c>（タブ区切り: 英字名、表示名）から
    /// 初回利用時に 1 度だけ読み込む。読み込みに失敗してもゲームを止めないよう、
    /// 失敗内容をログへ書き出したうえで「置き換えなし」として動作を続ける。
    /// </summary>
    public static class NameLocalizer
    {
        /// <summary>対応表ファイルの、この DLL のあるフォルダーからの相対パス。</summary>
        internal const string NameTableRelativePath = @"RogueLegacyJa\names.tsv";

        /// <summary>読み込み失敗時に内容を書き出すログの相対パス。</summary>
        internal const string ErrorLogRelativePath = @"RogueLegacyJa\runtime-error.log";

        private static readonly object Gate = new object();
        private static Dictionary<string, string>? nameTable;

        /// <summary>
        /// 英字の名前に対応する表示名を返す。対応表にない名前（利用者が独自に追加した名前など）は
        /// そのまま返す。
        /// </summary>
        /// <param name="playerName">セーブデータ上の名前。</param>
        public static string ToDisplayName(string playerName)
        {
            if (string.IsNullOrEmpty(playerName))
            {
                return playerName;
            }

            Dictionary<string, string> table = GetNameTable();
            string displayName;
            return table.TryGetValue(playerName.Trim(), out displayName) ? displayName : playerName;
        }

        /// <summary>
        /// 対応表のテキスト（タブ区切り）を解析する。
        /// 空行と <c>#</c> で始まる行は無視し、同じ名前が複数回出た場合は最初の定義を採用する。
        /// </summary>
        internal static Dictionary<string, string> ParseNameTable(IEnumerable<string> lines)
        {
            var table = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string rawLine in lines)
            {
                string line = rawLine.TrimEnd('\r');
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                int tab = line.IndexOf('\t');
                if (tab <= 0)
                {
                    continue;
                }

                string key = line.Substring(0, tab).Trim();
                string value = line.Substring(tab + 1).Trim();
                if (key.Length > 0 && value.Length > 0 && !table.ContainsKey(key))
                {
                    table.Add(key, value);
                }
            }

            return table;
        }

        /// <summary>対応表を返す（未読み込みなら読み込む）。スレッドセーフ。</summary>
        private static Dictionary<string, string> GetNameTable()
        {
            lock (Gate)
            {
                if (nameTable == null)
                {
                    nameTable = LoadNameTable();
                }

                return nameTable;
            }
        }

        /// <summary>対応表ファイルを読み込む。失敗時はログへ記録し、空の対応表を返す。</summary>
        private static Dictionary<string, string> LoadNameTable()
        {
            string baseDirectory = GetBaseDirectory();
            string path = Path.Combine(baseDirectory, NameTableRelativePath);
            try
            {
                return ParseNameTable(File.ReadAllLines(path, Encoding.UTF8));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                // ゲームの進行を止めないため例外は外へ出さないが、原因は必ずログに残す
                WriteErrorLog(baseDirectory, "名前の対応表を読み込めませんでした: " + path + Environment.NewLine + ex);
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }
        }

        /// <summary>この DLL が置かれているフォルダー（＝ゲームフォルダー）を返す。</summary>
        private static string GetBaseDirectory()
        {
            string location = typeof(NameLocalizer).Assembly.Location;
            string? directory = string.IsNullOrEmpty(location) ? null : Path.GetDirectoryName(location);
            return string.IsNullOrEmpty(directory) ? AppDomain.CurrentDomain.BaseDirectory : directory!;
        }

        /// <summary>
        /// エラーログへ追記する。ログの書き込み自体に失敗した場合は、これ以上できることがないため
        /// 標準エラーへ出力するに留める（ゲームを異常終了させないことを優先する）。
        /// </summary>
        private static void WriteErrorLog(string baseDirectory, string message)
        {
            try
            {
                string logPath = Path.Combine(baseDirectory, ErrorLogRelativePath);
                string? logDirectory = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(logDirectory))
                {
                    Directory.CreateDirectory(logDirectory!);
                }

                File.AppendAllText(
                    logPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine,
                    Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                Console.Error.WriteLine("[RogueLegacyJa] " + message);
                Console.Error.WriteLine("[RogueLegacyJa] ログを書き込めませんでした: " + ex.Message);
            }
        }
    }
}
