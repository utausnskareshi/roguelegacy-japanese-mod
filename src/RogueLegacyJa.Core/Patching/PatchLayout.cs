namespace RogueLegacyJa.Core.Patching
{
    /// <summary>
    /// 日本語化パッチがゲームフォルダー内に置くファイルの配置（ゲームフォルダーからの相対パス）。
    ///
    /// パッチが追加するファイルは「RogueLegacyJa.Runtime.dll」と「RogueLegacyJa」フォルダーの中だけに収め、
    /// 元に戻すときに確実に取り除けるようにしている。
    /// 補助 DLL（RogueLegacyJa.Runtime）も同じ相対パスを参照しているため、変更するときは両方をそろえること。
    /// </summary>
    public static class PatchLayout
    {
        /// <summary>ゲームの実行ファイル。インストール先の確認に使う。</summary>
        public const string GameExecutable = "RogueLegacy.exe";

        /// <summary>パッチ専用フォルダー（ゲームフォルダー直下）。</summary>
        public const string DataDirectory = "RogueLegacyJa";

        /// <summary>状態ファイル。処理の段階（適用中・適用済み・復元中）と、書き換えたファイルの記録を持つ。</summary>
        public const string StateFile = @"RogueLegacyJa\state.json";

        /// <summary>書き換える前の元のファイルを保存しておくフォルダー。</summary>
        public const string BackupDirectory = @"RogueLegacyJa\backup";

        /// <summary>補助 DLL。ゲームの exe と同じフォルダーに置かないと読み込まれない。</summary>
        public const string RuntimeDll = "RogueLegacyJa.Runtime.dll";

        /// <summary>主人公の名前（英字）をカタカナで表示するための対応表。補助 DLL が読む。</summary>
        public const string NameTable = @"RogueLegacyJa\names.tsv";

        /// <summary>補助 DLL がゲーム実行中のエラーを書き出すログ。</summary>
        public const string RuntimeErrorLog = @"RogueLegacyJa\runtime-error.log";

        /// <summary>書き込み途中のファイルに付ける接尾辞。書き終えてから本来の名前に置き換える。</summary>
        public const string TemporarySuffix = ".rlja-tmp";
    }
}
