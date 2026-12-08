using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace RogueLegacyJa.Core.Patching
{
    /// <summary>
    /// 途中で失敗しても壊れたファイルが残りにくい書き込み・削除の処理。
    /// </summary>
    internal static class SafeFile
    {
        /// <summary>
        /// ファイルを書き込む。まず「名前 + .rlja-tmp」に全内容を書いてディスクへ確実に反映させ、
        /// その後で本来の名前のファイルと入れ替える。入れ替えは同じフォルダー内で行うため、
        /// 書きかけの内容が本来のファイル名で残ることはない。
        /// </summary>
        /// <param name="path">書き込むファイルの絶対パス。フォルダーがなければ作る。</param>
        /// <param name="content">書き込む内容。</param>
        /// <param name="overwriteReadOnly">
        /// true なら、既存ファイルの読み取り専用属性を外してから置き換える（ゲームフォルダーのファイル用。
        /// 読み取り専用のままだと置き換えに失敗し、「権限がありません」と表示されて、管理者として実行しても解決しないため）。
        /// false なら読み取り専用のファイルには書き込まない（利用者が意図して設定を固定している場合がある設定ファイル用）。
        /// </param>
        public static void WriteAtomically(string path, byte[] content, bool overwriteReadOnly)
        {
            if (content == null)
            {
                throw new ArgumentNullException(nameof(content));
            }

            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // 一時ファイルはこのツールが作るものなので、前回の残りが読み取り専用になっていても上書きできるようにする
            string temporary = path + PatchLayout.TemporarySuffix;
            ClearReadOnlyIfExists(temporary);
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
            {
                stream.Write(content, 0, content.Length);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
            {
                if (overwriteReadOnly)
                {
                    ClearReadOnlyIfExists(path);
                }

                // 既存ファイルとの入れ替え（Windows の ReplaceFile）。属性やアクセス権は既存ファイルのものを引き継ぐ
                File.Replace(temporary, path, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temporary, path);
            }
        }

        /// <summary>
        /// ファイルがあれば削除する。このツールが作ったファイル（バックアップ・状態ファイルなど）を消すためのもので、
        /// 読み取り専用属性が付いていても外してから削除する。
        /// </summary>
        public static void DeleteIfExists(string path)
        {
            if (File.Exists(path))
            {
                ClearReadOnlyIfExists(path);
                File.Delete(path);
            }
        }

        /// <summary>
        /// Windows の ReplaceFile（<see cref="WriteAtomically"/> の入れ替え）が途中で使う一時ファイルの残りを削除する。
        ///
        /// ReplaceFile は、置き換えられる側のファイルをいったん「元の名前~RF（16 進数）.TMP」に改名してから
        /// 新しいファイルを本来の名前に移し、最後にその一時ファイルを消す。入れ替えの途中でプロセスが強制終了されると、
        /// 置き換える前の古い内容がこの名前で残る（実測: 「languageSpritesheet.xml~RF3a5ff16.TMP」）。
        /// 消すのは、指定したファイルと同じフォルダーにあり、名前が完全にこの形のものだけ（利用者のファイルは消さない）。
        /// </summary>
        /// <param name="path">このツールが書き込むファイルの絶対パス（ファイル自体はなくてもよい）。</param>
        public static void DeleteReplaceLeftovers(string path)
        {
            string? directory = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return;
            }

            string fileName = Path.GetFileName(path);
            // ワイルドカードは 8.3 形式の短い名前にも一致することがあるため、正規表現で名前全体を確かめ直す
            var leftoverName = new Regex(
                "^" + Regex.Escape(fileName) + @"~RF[0-9A-F]+\.TMP$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (string candidate in Directory.GetFiles(directory, fileName + "~RF*.TMP", SearchOption.TopDirectoryOnly))
            {
                if (leftoverName.IsMatch(Path.GetFileName(candidate)))
                {
                    DeleteIfExists(candidate);
                }
            }
        }

        /// <summary>ファイルに読み取り専用属性が付いていれば外す（ほかの属性はそのまま残す）。</summary>
        private static void ClearReadOnlyIfExists(string path)
        {
            if (!File.Exists(path))
            {
                return;
            }

            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }
        }

        /// <summary>
        /// フォルダーが空なら削除する。パッチが作ったフォルダーでも、利用者が別のファイルを置いていれば残す。
        /// </summary>
        public static void DeleteDirectoryIfEmpty(string path)
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path);
            }
        }

        /// <summary>
        /// 指定したフォルダーの中の空になったサブフォルダーを、深い順にすべて削除し、最後に自身も空なら削除する。
        /// </summary>
        public static void DeleteEmptyDirectoriesRecursively(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            foreach (string child in Directory.GetDirectories(path))
            {
                DeleteEmptyDirectoriesRecursively(child);
            }

            DeleteDirectoryIfEmpty(path);
        }
    }
}
