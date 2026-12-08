using System;
using System.Collections.Generic;
using System.IO;
using Mono.Cecil;

namespace RogueLegacyJa.Core.Il
{
    /// <summary>
    /// 修正対象のアセンブリが参照している DLL（FNA.dll など）を、ゲームフォルダーから探して読み込む。
    ///
    /// Mono.Cecil はアセンブリを書き出す際、列挙型の定数などの型情報を確認するために参照先の DLL を読む。
    /// 参照先は利用者の PC にあるゲームフォルダーの DLL を使い、.NET Framework 自体のアセンブリ
    /// （mscorlib など）は Cecil 標準の探索に任せる。
    ///
    /// ゲームフォルダーの DLL はメモリーへ読み込んでから解析するため、ファイルをロックしない
    /// （同じフォルダーのファイルを後で置き換えても失敗しない）。
    /// </summary>
    internal sealed class GameAssemblyResolver : IAssemblyResolver
    {
        private static readonly string[] Extensions = { ".dll", ".exe" };

        private readonly string directory;
        private readonly DefaultAssemblyResolver frameworkResolver = new DefaultAssemblyResolver();
        private readonly Dictionary<string, AssemblyDefinition> ownedAssemblies =
            new Dictionary<string, AssemblyDefinition>(StringComparer.OrdinalIgnoreCase);

        private bool disposed;

        /// <summary>参照先を探すフォルダーを指定して作成する。</summary>
        /// <param name="directory">ゲームのフォルダー（RogueLegacy.exe のあるフォルダー）。</param>
        public GameAssemblyResolver(string directory)
        {
            if (string.IsNullOrEmpty(directory))
            {
                throw new ArgumentException("参照先を探すフォルダーを指定してください。", nameof(directory));
            }

            this.directory = directory;
        }

        /// <inheritdoc />
        public AssemblyDefinition Resolve(AssemblyNameReference name)
        {
            return Resolve(name, new ReaderParameters());
        }

        /// <inheritdoc />
        public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            if (disposed)
            {
                throw new ObjectDisposedException(nameof(GameAssemblyResolver));
            }

            if (ownedAssemblies.TryGetValue(name.Name, out AssemblyDefinition cached))
            {
                return cached;
            }

            foreach (string extension in Extensions)
            {
                string path = Path.Combine(directory, name.Name + extension);
                if (!File.Exists(path))
                {
                    continue;
                }

                var readerParameters = new ReaderParameters
                {
                    AssemblyResolver = this,
                    ReadingMode = ReadingMode.Deferred,
                    InMemory = true,
                    ReadSymbols = false,
                };
                AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(
                    new MemoryStream(File.ReadAllBytes(path), writable: false), readerParameters);
                ownedAssemblies.Add(name.Name, assembly);
                return assembly;
            }

            // ゲームフォルダーにないものは .NET Framework のアセンブリとして探す（見つからなければ Cecil が例外を投げる）
            return frameworkResolver.Resolve(name, parameters);
        }

        /// <summary>読み込んだアセンブリをすべて解放する。</summary>
        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            foreach (AssemblyDefinition assembly in ownedAssemblies.Values)
            {
                assembly.Dispose();
            }

            ownedAssemblies.Clear();
            frameworkResolver.Dispose();
        }
    }
}
