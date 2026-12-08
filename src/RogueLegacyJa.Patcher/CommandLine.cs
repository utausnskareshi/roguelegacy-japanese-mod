using System;
using System.Collections.Generic;

namespace RogueLegacyJa.Patcher
{
    /// <summary>
    /// パッチツールのコマンドライン引数。不変。
    ///
    /// 利用者が指定する必要はない。次の用途のためだけにある。
    ///   --game-dir &lt;フォルダー&gt; … 自動検出の代わりに対象のフォルダーを指定する
    ///                               （管理者として起動し直すときの引き継ぎ、および開発時の動作確認用）
    ///   --elevated                  … 管理者として起動し直したことを表す（前のプロセスの終了を待つ）
    ///   --invoker-sid &lt;SID&gt;     … 管理者として起動し直す前のアカウントのセキュリティ識別子。
    ///                               UAC の画面で別のアカウント（管理者）の資格情報が入力されたかどうかを見分けるのに使う
    /// </summary>
    internal sealed class CommandLine
    {
        private const string GameDirectoryOption = "--game-dir";
        private const string ElevatedOption = "--elevated";
        private const string InvokerSidOption = "--invoker-sid";

        /// <summary>解析済みの値から作る（外部からは Parse を使う）。</summary>
        private CommandLine(string? gameDirectory, bool elevated, string? invokerSid)
        {
            GameDirectory = gameDirectory;
            Elevated = elevated;
            InvokerSid = invokerSid;
        }

        /// <summary>指定された対象フォルダー（指定がなければ null）。</summary>
        public string? GameDirectory { get; }

        /// <summary>管理者として起動し直したプロセスかどうか。</summary>
        public bool Elevated { get; }

        /// <summary>管理者として起動し直す前のアカウントの SID（指定がなければ null）。</summary>
        public string? InvokerSid { get; }

        /// <summary>引数を解析する。</summary>
        /// <exception cref="ArgumentException">不明な引数や値のない引数がある場合。</exception>
        public static CommandLine Parse(IReadOnlyList<string> args)
        {
            string? gameDirectory = null;
            bool elevated = false;
            string? invokerSid = null;
            for (int i = 0; i < args.Count; i++)
            {
                switch (args[i])
                {
                    case GameDirectoryOption:
                        gameDirectory = RequireValue(args, ref i, "フォルダー");
                        break;
                    case ElevatedOption:
                        elevated = true;
                        break;
                    case InvokerSidOption:
                        invokerSid = RequireValue(args, ref i, "SID");
                        break;
                    default:
                        throw new ArgumentException("不明な引数です: " + args[i]);
                }
            }

            return new CommandLine(gameDirectory, elevated, invokerSid);
        }

        /// <summary>
        /// 管理者として起動し直すときの引数を作る。
        /// </summary>
        /// <param name="gameDirectory">対象のゲームフォルダー。</param>
        /// <param name="invokerSid">起動し直す前のアカウントの SID（取得できなければ null で、引数に含めない）。</param>
        public static string ElevatedArguments(string gameDirectory, string? invokerSid)
        {
            string arguments = ElevatedOption + " " + GameDirectoryOption + " " + Quote(gameDirectory);
            return invokerSid == null ? arguments : arguments + " " + InvokerSidOption + " " + Quote(invokerSid);
        }

        /// <summary>
        /// 値を取る引数の値を読み、読み取り位置を進める。値がない、または空文字列なら ArgumentException。
        /// </summary>
        private static string RequireValue(IReadOnlyList<string> args, ref int index, string valueName)
        {
            string option = args[index];
            if (index + 1 >= args.Count || args[index + 1].Length == 0)
            {
                throw new ArgumentException(option + " の後に" + valueName + "を指定してください。");
            }

            return args[++index];
        }

        /// <summary>
        /// 引数を二重引用符で囲む。Windows の引数の解釈では、閉じ引用符の直前の \ は 2 つで 1 つを表すため、
        /// 末尾の \ だけを 2 倍にする（例: D:\ → "D:\\"）。
        /// </summary>
        private static string Quote(string value)
        {
            if (value.IndexOf('"') >= 0)
            {
                throw new ArgumentException("パスに二重引用符は使えません: " + value, nameof(value));
            }

            int trailingBackslashes = value.Length - value.TrimEnd('\\').Length;
            return "\"" + value + new string('\\', trailingBackslashes) + "\"";
        }
    }
}
