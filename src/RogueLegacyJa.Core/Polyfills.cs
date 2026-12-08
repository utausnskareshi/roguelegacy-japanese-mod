// .NET Framework 4.8 で C# の record / init 専用プロパティを使うための定義。
// コンパイラがこの型の存在を要求するだけで、実行時の動作には影響しない。
namespace System.Runtime.CompilerServices
{
    using System.ComponentModel;

    /// <summary>init アクセサーを持つプロパティのためにコンパイラが参照するマーカー型。</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    internal static class IsExternalInit
    {
    }
}
