using System;
using System.Collections.Generic;
using System.Linq;

namespace RogueLegacyJa.Core.Patching
{
    /// <summary>日本語化で書き込むファイル 1 件（相対パスと内容）。不変。</summary>
    public sealed class PatchOutputFile
    {
        /// <summary>ファイルを指定して作成する。</summary>
        /// <param name="relativePath">ゲームフォルダーからの相対パス。</param>
        /// <param name="content">書き込む内容。</param>
        public PatchOutputFile(string relativePath, byte[] content)
        {
            RelativePath = RelativePaths.Validate(relativePath);
            Content = content ?? throw new ArgumentNullException(nameof(content));
        }

        /// <summary>ゲームフォルダーからの相対パス。</summary>
        public string RelativePath { get; }

        /// <summary>書き込む内容。</summary>
        public byte[] Content { get; }
    }

    /// <summary>日本語化で書き込むファイルの一覧。不変。</summary>
    public sealed class PatchOutput
    {
        /// <summary>一覧を指定して作成する。</summary>
        public PatchOutput(IEnumerable<PatchOutputFile> files)
        {
            Files = (files ?? throw new ArgumentNullException(nameof(files))).ToList();
        }

        /// <summary>書き込むファイル。</summary>
        public IReadOnlyList<PatchOutputFile> Files { get; }
    }

    /// <summary>
    /// 日本語化で書き込むファイルを作る処理。
    /// ゲームフォルダーの元のファイルを読むだけで、書き込みは行わない（書き込みは <see cref="PatchEngine"/> が行う）。
    /// </summary>
    public interface IPatchOutputBuilder
    {
        /// <summary>
        /// 書き込むファイルを作る。
        /// </summary>
        /// <param name="gameDirectory">ゲームのフォルダー（元のファイルを読む）。</param>
        /// <param name="progress">進行状況の通知先（画面に表示する日本語の文）。</param>
        /// <exception cref="PatchException">素材やゲームのファイルが想定と異なる場合。</exception>
        PatchOutput Build(string gameDirectory, IProgress<string> progress);
    }
}
