using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;

namespace RogueLegacyJa.Patcher
{
    /// <summary>
    /// ゲームのフォルダーへの書き込み権限の確認と、管理者としての再起動。
    ///
    /// Epic Games Launcher は既定で C:\Program Files\Epic Games にゲームを入れるため、
    /// 通常の権限では書き込めないことがある。その場合だけ、利用者の確認を得て管理者として起動し直す。
    /// </summary>
    internal static class Elevation
    {
        /// <summary>UAC の確認画面で「いいえ」が選ばれたときのエラーコード (ERROR_CANCELLED)。</summary>
        private const int ErrorCancelled = 1223;

        /// <summary>
        /// フォルダーにファイルを作成できるかどうかを、実際に一時ファイルを作って確かめる。
        /// 作ったファイルは閉じると同時に削除される。
        /// </summary>
        /// <exception cref="IOException">権限以外の理由（ディスクの空き不足など）で確認できない場合。</exception>
        public static bool CanWrite(string directory)
        {
            string probe = Path.Combine(directory, "RogueLegacyJa.write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is SecurityException)
            {
                return false;
            }
        }

        /// <summary>管理者として実行しているかどうか。</summary>
        public static bool IsElevated()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            {
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        /// <summary>このプロセスを実行しているアカウントの SID（S-1-5-21-… の形式）。取得できなければ null。</summary>
        public static string? CurrentUserSid()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            {
                return identity.User?.Value;
            }
        }

        /// <summary>
        /// 同じゲームフォルダーを対象にして、パッチツールを管理者として起動し直す。
        /// 起動し直したプロセスが「別のアカウントとして実行されたか」を見分けられるよう、今のアカウントの SID を渡す。
        /// </summary>
        /// <param name="executablePath">パッチツールの実行ファイル。</param>
        /// <param name="gameDirectory">対象のゲームフォルダー。</param>
        /// <returns>起動できたら true。利用者が UAC の確認画面で拒否した場合は false。</returns>
        /// <exception cref="Win32Exception">拒否以外の理由で起動できなかった場合。</exception>
        public static bool TryRestartElevated(string executablePath, string gameDirectory)
        {
            var startInfo = new ProcessStartInfo(executablePath, CommandLine.ElevatedArguments(gameDirectory, CurrentUserSid()))
            {
                UseShellExecute = true,
                Verb = "runas",
            };

            try
            {
                using (Process.Start(startInfo))
                {
                    return true;
                }
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
            {
                return false;
            }
        }
    }
}
