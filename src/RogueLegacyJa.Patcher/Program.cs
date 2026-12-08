using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using System.Windows.Forms;
using RogueLegacyJa.Core;
using RogueLegacyJa.Core.Install;
using RogueLegacyJa.Core.Patching;

namespace RogueLegacyJa.Patcher
{
    /// <summary>
    /// パッチツールの入口。
    ///
    /// 起動の流れ:
    ///   1. 同梱の素材（data フォルダー）を確認する。欠けていれば理由を表示して終了する。
    ///   2. Epic Games 版 Rogue Legacy のインストールを探す。見つからなければその旨を表示して終了する。
    ///   3. メイン画面を表示する（状態に応じて「日本語化する」「元に戻す」ボタンを出す）。
    /// </summary>
    internal static class Program
    {
        /// <summary>画面のタイトル。</summary>
        internal const string ApplicationTitle = "Rogue Legacy 日本語化パッチ";

        /// <summary>
        /// 二重起動を防ぐためのミューテックス名。Local\ の名前は Windows のセッション（画面）ごとに区別されるため、
        /// 同じ画面で動いているツールは、管理者や別のアカウントとして実行したものも含めて同じミューテックスを使う。
        /// </summary>
        private const string MutexName = @"Local\RogueLegacyJa.Patcher";

        /// <summary>管理者として起動し直したとき、前のプロセスの終了を待つ時間。</summary>
        private static readonly TimeSpan ElevatedStartWait = TimeSpan.FromSeconds(10);

        /// <summary>入口。想定外の例外の表示を設定し、引数を解析して、二重起動でなければ Run を実行する。戻り値は 0 が正常終了、1 が続けられない場合（二重起動、素材の不足、インストールが見つからないなど）、2 が引数の誤り。</summary>
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (sender, e) => ShowUnexpectedError(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (sender, e) => ShowUnexpectedError(e.ExceptionObject as Exception);

            CommandLine commandLine;
            try
            {
                commandLine = CommandLine.Parse(args);
            }
            catch (ArgumentException ex)
            {
                ShowError(ex.Message);
                return 2;
            }

            TimeSpan wait = commandLine.Elevated ? ElevatedStartWait : TimeSpan.Zero;
            Mutex? singleInstance = OpenSingleInstanceMutex(wait);
            if (singleInstance == null)
            {
                ShowInformation("日本語化パッチツールはすでに起動しています。");
                return 1;
            }

            using (Mutex mutex = singleInstance)
            {
                if (!TryAcquire(mutex, wait))
                {
                    ShowInformation("日本語化パッチツールはすでに起動しています。");
                    return 1;
                }

                try
                {
                    return Run(commandLine);
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
        }

        /// <summary>素材を読み込み、インストール先を探してメイン画面を表示する。続けられないときは理由を表示して 1 を返す。</summary>
        private static int Run(CommandLine commandLine)
        {
            PatchPayload payload;
            try
            {
                payload = PatchPayload.Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data"));
            }
            catch (PatchException ex)
            {
                ShowError(ex.Message);
                return 1;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // 素材のフォルダーの中を読めない（アクセス権のない場所に展開した、など）
                ShowError(
                    "日本語化に必要なファイルを読み取れませんでした（" + ex.Message + "）。" + Environment.NewLine +
                    "配布された ZIP ファイルを展開し直してから、展開先のフォルダーにあるパッチツールを起動してください。");
                return 1;
            }

            IReadOnlyList<GameInstallation> installations = FindInstallations(commandLine);
            if (installations.Count == 0)
            {
                return 1; // 理由は FindInstallations の中で表示済み
            }

            bool canChangeLanguageSetting = CanChangeLanguageSetting(commandLine.InvokerSid, Elevation.CurrentUserSid());
            Application.Run(new MainForm(installations, payload, Application.ProductVersion, canChangeLanguageSetting));
            return 0;
        }

        /// <summary>
        /// ゲームの言語設定（%APPDATA% の GameConfig.ini）を変更してよいかどうか（純粋関数）。
        /// 管理者として起動し直すときに UAC の画面で別のアカウント（管理者）の資格情報が入力されると、このプロセスの
        /// %APPDATA% はゲームを遊ぶ人のものではなくなる。その場合に別の人の設定を書き換えないよう false を返す
        /// （言語設定には触れず、ゲームのオプションで言語を選ぶよう案内する）。
        /// </summary>
        /// <param name="invokerSid">起動し直す前のアカウントの SID（起動し直したのでなければ null）。</param>
        /// <param name="currentSid">このプロセスを実行しているアカウントの SID（取得できなければ null）。</param>
        internal static bool CanChangeLanguageSetting(string? invokerSid, string? currentSid)
        {
            return invokerSid == null || string.Equals(invokerSid, currentSid, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 対象のゲームフォルダーを決める。見つからない場合は理由を表示して空の一覧を返す。
        /// </summary>
        private static IReadOnlyList<GameInstallation> FindInstallations(CommandLine commandLine)
        {
            if (commandLine.GameDirectory != null)
            {
                string directory;
                try
                {
                    directory = Path.GetFullPath(commandLine.GameDirectory);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException || ex is SecurityException)
                {
                    // 使えない文字を含む、長すぎるなど、パスとして解釈できない
                    ShowError("指定されたフォルダーのパスが正しくありません: " + commandLine.GameDirectory + Environment.NewLine + ex.Message);
                    return Array.Empty<GameInstallation>();
                }

                if (!File.Exists(Path.Combine(directory, PatchLayout.GameExecutable)))
                {
                    ShowError("指定されたフォルダーに " + PatchLayout.GameExecutable + " がありません: " + directory);
                    return Array.Empty<GameInstallation>();
                }

                return new[] { new GameInstallation(directory, null, "--game-dir") };
            }

            InstallSearchResult result = new EpicInstallLocator(EpicLauncherPaths.FromEnvironment()).Locate();
            if (result.Installations.Count > 0)
            {
                return result.Installations;
            }

            // インストール情報を読めなかっただけの場合もあるため、「インストールされていない」とは言い切らない
            string message =
                "Rogue Legacy（Epic Games 版）のインストール先が見つからないため、日本語化できません。" + Environment.NewLine + Environment.NewLine +
                "Epic Games Launcher で Rogue Legacy をインストールしてから、もう一度このツールを起動してください。";
            if (result.Warnings.Count > 0)
            {
                // インストールしているのに見つからない場合の手がかりとして、読めなかった情報を添える
                message += Environment.NewLine + Environment.NewLine + "（参考: インストール情報の確認中に次の問題がありました）" + Environment.NewLine +
                    string.Join(Environment.NewLine, result.Warnings.Take(5));
            }

            ShowInformation(message);
            return Array.Empty<GameInstallation>();
        }

        /// <summary>
        /// 二重起動を防ぐミューテックスを開く（なければ作る）。
        /// 管理者として実行中のツールが作ったミューテックスは、通常の権限では開けない（UnauthorizedAccessException）。
        /// その場合は起動済みとみなして null を返す。ただし管理者として起動し直した直後に、UAC の画面で別のアカウントの
        /// 資格情報が入力された場合は、終了しかけている前のプロセスのミューテックスを開けないことがあるため、
        /// wait の間は前のプロセスの終了を待って開き直す。
        /// </summary>
        private static Mutex? OpenSingleInstanceMutex(TimeSpan wait)
        {
            Stopwatch elapsed = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    return new Mutex(false, MutexName);
                }
                catch (UnauthorizedAccessException) when (elapsed.Elapsed < wait)
                {
                    Thread.Sleep(200);
                }
                catch (UnauthorizedAccessException)
                {
                    return null; // ほかのアカウントの権限で実行中のツールがある
                }
            }
        }

        /// <summary>
        /// ミューテックスを取得する。前のプロセスが異常終了して放棄されたものも取得できたものとして扱う。
        /// </summary>
        private static bool TryAcquire(Mutex mutex, TimeSpan timeout)
        {
            try
            {
                return mutex.WaitOne(timeout);
            }
            catch (AbandonedMutexException)
            {
                return true; // 前のプロセスが解放せずに終了した（所有権はこのプロセスに移っている）
            }
        }

        /// <summary>お知らせのメッセージボックスを表示する。</summary>
        internal static void ShowInformation(string message)
        {
            MessageBox.Show(message, ApplicationTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>エラーのメッセージボックスを表示する。</summary>
        internal static void ShowError(string message)
        {
            MessageBox.Show(message, ApplicationTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        /// <summary>想定外の例外。原因の調査に使えるよう、詳細をそのまま表示する。</summary>
        private static void ShowUnexpectedError(Exception? exception)
        {
            ShowError("予期しないエラーが発生しました。" + Environment.NewLine + Environment.NewLine + (exception?.ToString() ?? "（詳細不明）"));
        }
    }
}
