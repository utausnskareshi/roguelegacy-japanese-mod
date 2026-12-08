using System.Diagnostics;

namespace RogueLegacyJa.Core.Patching
{
    /// <summary>ゲームが起動中かどうかの確認。</summary>
    public static class GameProcess
    {
        /// <summary>ゲームのプロセス名（RogueLegacy.exe）。</summary>
        public const string ProcessName = "RogueLegacy";

        /// <summary>
        /// ゲームが起動中かどうか。起動中はファイルが使用中で置き換えられず、
        /// 置き換えられたとしても実行中のゲームと食い違うため、パッチの適用・復元の前に確認する。
        /// </summary>
        public static bool IsRunning()
        {
            Process[] processes = Process.GetProcessesByName(ProcessName);
            try
            {
                return processes.Length > 0;
            }
            finally
            {
                foreach (Process process in processes)
                {
                    process.Dispose();
                }
            }
        }
    }
}
