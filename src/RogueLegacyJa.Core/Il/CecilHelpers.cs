using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace RogueLegacyJa.Core.Il
{
    /// <summary>
    /// Mono.Cecil を使ったアセンブリ修正の共通処理。
    ///
    /// このツールは「バイト位置を指定した差分」ではなく、メソッドの構造（型名・メソッド名・命令の並び）を
    /// 手がかりに修正する。想定した構造が見つからなければ何も書き込まずに例外を投げるので、
    /// 想定外のバージョンのゲームを壊すことはない。
    /// </summary>
    internal static class CecilHelpers
    {
        /// <summary>バイト列からアセンブリを読み込む（ファイルをロックしない）。</summary>
        /// <param name="assemblyBytes">アセンブリのバイト列。</param>
        /// <param name="resolver">参照先の DLL を探すリゾルバー。</param>
        public static AssemblyDefinition Read(byte[] assemblyBytes, IAssemblyResolver resolver)
        {
            var parameters = new ReaderParameters
            {
                ReadingMode = ReadingMode.Immediate,
                InMemory = true,
                ReadSymbols = false,
                AssemblyResolver = resolver,
            };
            return AssemblyDefinition.ReadAssembly(new MemoryStream(assemblyBytes, writable: false), parameters);
        }

        /// <summary>アセンブリをバイト列として書き出す。</summary>
        public static byte[] Write(AssemblyDefinition assembly)
        {
            using (var output = new MemoryStream())
            {
                assembly.Write(output, new WriterParameters { WriteSymbols = false });
                return output.ToArray();
            }
        }

        /// <summary>型を名前で取得する。見つからなければ「対応していないバージョン」として例外にする。</summary>
        public static TypeDefinition RequireType(ModuleDefinition module, string fullName)
        {
            TypeDefinition? type = module.GetType(fullName);
            if (type == null)
            {
                throw Unsupported(module, "型 " + fullName + " が見つかりません");
            }

            return type;
        }

        /// <summary>
        /// メソッドを名前と引数の型名で取得する。ちょうど 1 つ見つからなければ例外にする。
        /// </summary>
        public static MethodDefinition RequireMethod(TypeDefinition type, string name, params string[] parameterTypeFullNames)
        {
            List<MethodDefinition> matches = type.Methods
                .Where(m => m.Name == name
                    && m.Parameters.Count == parameterTypeFullNames.Length
                    && m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(parameterTypeFullNames))
                .ToList();
            if (matches.Count != 1 || !matches[0].HasBody)
            {
                throw Unsupported(type.Module, "メソッド " + type.FullName + "::" + name + " が想定どおりに見つかりません");
            }

            return matches[0];
        }

        /// <summary>フィールドを名前で取得する。見つからなければ例外にする。</summary>
        public static FieldDefinition RequireField(TypeDefinition type, string name)
        {
            FieldDefinition? field = type.Fields.FirstOrDefault(f => f.Name == name);
            if (field == null)
            {
                throw Unsupported(type.Module, "フィールド " + type.FullName + "::" + name + " が見つかりません");
            }

            return field;
        }

        /// <summary>
        /// メソッド本体の中から、指定した名前のメソッドを呼び出している命令のオペランド（メソッド参照）を探す。
        /// ゲームが参照している外部ライブラリ（FNA など）のメンバーを、そのライブラリを読み込まずに再利用するために使う。
        /// </summary>
        public static MethodReference RequireCalledMethod(MethodDefinition method, string declaringTypeFullName, string name)
        {
            MethodReference? reference = method.Body.Instructions
                .Select(i => i.Operand as MethodReference)
                .FirstOrDefault(m => m != null && m.Name == name && m.DeclaringType.FullName == declaringTypeFullName);
            if (reference == null)
            {
                throw Unsupported(method.Module, method.FullName + " 内に " + declaringTypeFullName + "::" + name + " の呼び出しが見つかりません");
            }

            return reference;
        }

        /// <summary>メソッド本体の中から、指定したフィールドを参照している命令のオペランドを探す。</summary>
        public static FieldReference RequireAccessedField(MethodDefinition method, string declaringTypeFullName, string name)
        {
            FieldReference? reference = method.Body.Instructions
                .Select(i => i.Operand as FieldReference)
                .FirstOrDefault(f => f != null && f.Name == name && f.DeclaringType.FullName == declaringTypeFullName);
            if (reference == null)
            {
                throw Unsupported(method.Module, method.FullName + " 内に " + declaringTypeFullName + "::" + name + " の参照が見つかりません");
            }

            return reference;
        }

        /// <summary>
        /// 補助 DLL の公開静的メソッドを、修正対象のモジュールから呼べる参照として取り込む。
        /// </summary>
        public static MethodReference ImportRuntimeMethod(ModuleDefinition target, AssemblyDefinition runtime, string typeFullName, string methodName)
        {
            TypeDefinition? type = runtime.MainModule.GetType(typeFullName);
            MethodDefinition? method = type?.Methods.SingleOrDefault(m => m.Name == methodName && m.IsPublic && m.IsStatic);
            if (method == null)
            {
                throw new PatchException("補助 DLL に " + typeFullName + "." + methodName + " が見つかりません（配布ファイルが壊れている可能性があります）。");
            }

            return target.ImportReference(method);
        }

        /// <summary>「対応していないバージョン」を表す例外を作る。</summary>
        public static PatchException Unsupported(ModuleDefinition module, string detail)
        {
            return new PatchException(
                module.Name + " の構造が想定と異なるため修正できません（" + detail + "）。" +
                "対応していないバージョンのゲームか、すでに別の改造が加えられている可能性があります。");
        }
    }
}
