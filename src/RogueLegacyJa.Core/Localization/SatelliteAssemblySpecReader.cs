using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;

namespace RogueLegacyJa.Core.Localization
{
    /// <summary>
    /// 元の言語リソース DLL（サテライトアセンブリ）から、置き換え用の DLL を作るための仕様
    /// （アセンブリ名・バージョン・カルチャ・リソース名）を読み取る。
    ///
    /// ゲームの ResourceManager は、これらが本体と一致する DLL しか読み込まないため、
    /// 値を決め打ちせず元の DLL から引き継ぐ。読み取るのは名前などのメタデータだけで、
    /// 元の DLL の文字列リソースは生成物に含めない。
    /// </summary>
    public static class SatelliteAssemblySpecReader
    {
        private const string ResourceExtension = ".resources";

        /// <summary>
        /// 元のサテライトアセンブリから仕様を読み取る。
        /// </summary>
        /// <param name="originalSatellite">元のサテライトアセンブリのバイト列。</param>
        /// <param name="displayName">エラーメッセージに出すファイル名。</param>
        /// <exception cref="PatchException">アセンブリとして読めない、または文字列リソースがちょうど 1 つではない場合。</exception>
        public static SatelliteAssemblySpec Read(byte[] originalSatellite, string displayName)
        {
            if (originalSatellite == null)
            {
                throw new ArgumentNullException(nameof(originalSatellite));
            }

            try
            {
                var parameters = new ReaderParameters { ReadingMode = ReadingMode.Immediate, InMemory = true, ReadSymbols = false };
                using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(new MemoryStream(originalSatellite, writable: false), parameters))
                {
                    List<EmbeddedResource> resources = assembly.MainModule.Resources
                        .OfType<EmbeddedResource>()
                        .Where(r => r.Name.EndsWith(ResourceExtension, StringComparison.Ordinal))
                        .ToList();
                    if (resources.Count != 1)
                    {
                        throw new PatchException(displayName + " の構造が想定と異なります（文字列リソースが " + resources.Count + " 個あります）。");
                    }

                    AssemblyNameDefinition name = assembly.Name;
                    if (string.IsNullOrEmpty(name.Culture))
                    {
                        throw new PatchException(displayName + " の構造が想定と異なります（カルチャが設定されていません）。");
                    }

                    return new SatelliteAssemblySpec(name.Name, name.Version, name.Culture, resources[0].Name);
                }
            }
            catch (BadImageFormatException ex)
            {
                throw new PatchException(displayName + " をアセンブリとして読み取れません。", ex);
            }
        }
    }
}
