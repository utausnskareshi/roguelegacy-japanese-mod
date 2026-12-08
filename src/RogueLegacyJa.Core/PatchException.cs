using System;

namespace RogueLegacyJa.Core
{
    /// <summary>
    /// パッチ処理で発生した「利用者に内容を伝えるべきエラー」を表す例外。
    /// メッセージは日本語で、そのまま画面に表示できる文面にする。
    /// </summary>
    [Serializable]
    public sealed class PatchException : Exception
    {
        /// <summary>メッセージを指定して作成する。</summary>
        public PatchException(string message)
            : base(message)
        {
        }

        /// <summary>メッセージと原因の例外を指定して作成する。</summary>
        public PatchException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
