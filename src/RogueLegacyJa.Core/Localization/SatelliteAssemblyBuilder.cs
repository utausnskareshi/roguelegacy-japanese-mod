using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Resources;
using Mono.Cecil;

namespace RogueLegacyJa.Core.Localization
{
    /// <summary>
    /// ゲームが読み込む言語リソース DLL（サテライトアセンブリ）を、翻訳テーブルから新規に生成する。
    ///
    /// 元の DLL を加工するのではなく、文字列リソースだけを持つ DLL を一から作る。
    /// そのため、生成物にゲーム由来のコードやデータは含まれない。
    /// </summary>
    public static class SatelliteAssemblyBuilder
    {
        /// <summary>
        /// サテライトアセンブリのバイト列を生成する。
        /// </summary>
        /// <param name="strings">文字列 ID と表示文字列。</param>
        /// <param name="spec">生成するアセンブリの名前・バージョン・カルチャなど。</param>
        public static byte[] Build(IReadOnlyDictionary<string, string> strings, SatelliteAssemblySpec spec)
        {
            if (strings == null)
            {
                throw new ArgumentNullException(nameof(strings));
            }

            if (spec == null)
            {
                throw new ArgumentNullException(nameof(spec));
            }

            byte[] resources = BuildResources(strings);

            var name = new AssemblyNameDefinition(spec.AssemblyName, spec.AssemblyVersion)
            {
                Culture = spec.Culture,
            };

            var parameters = new ModuleParameters
            {
                Kind = ModuleKind.Dll,
                Runtime = TargetRuntime.Net_4_0,
                Architecture = TargetArchitecture.I386, // ILOnly と組み合わせると AnyCPU 扱いになる
            };

            using (AssemblyDefinition assembly = AssemblyDefinition.CreateAssembly(name, spec.AssemblyName + ".dll", parameters))
            {
                assembly.MainModule.Attributes = ModuleAttributes.ILOnly;
                // 毎回同じバイト列になるよう、モジュール ID を内容から決まる固定値にする
                assembly.MainModule.Mvid = CreateDeterministicGuid(resources);
                assembly.MainModule.Resources.Add(
                    new EmbeddedResource(spec.ResourceName, ManifestResourceAttributes.Public, resources));

                using (var output = new MemoryStream())
                {
                    assembly.Write(output, new WriterParameters { Timestamp = 0 });
                    return output.ToArray();
                }
            }
        }

        /// <summary>.resources 形式（ResourceManager が読む形式）のバイト列を生成する。</summary>
        internal static byte[] BuildResources(IReadOnlyDictionary<string, string> strings)
        {
            using (var stream = new MemoryStream())
            {
                using (var writer = new ResourceWriter(stream))
                {
                    // 出力を安定させるため ID 順に追加する
                    foreach (KeyValuePair<string, string> entry in strings.OrderBy(e => e.Key, StringComparer.Ordinal))
                    {
                        writer.AddResource(entry.Key, entry.Value);
                    }

                    writer.Generate();
                }

                return stream.ToArray();
            }
        }

        /// <summary>バイト列の内容から決まる GUID を作る（SHA-256 の先頭 16 バイト）。</summary>
        private static Guid CreateDeterministicGuid(byte[] content)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(content);
                var guidBytes = new byte[16];
                Buffer.BlockCopy(hash, 0, guidBytes, 0, 16);
                return new Guid(guidBytes);
            }
        }
    }

    /// <summary>生成するサテライトアセンブリの仕様。不変。</summary>
    public sealed class SatelliteAssemblySpec
    {
        /// <summary>全項目を指定して作成する。</summary>
        /// <param name="assemblyName">アセンブリ名（例: RogueLegacy.resources）。</param>
        /// <param name="assemblyVersion">アセンブリバージョン（本体の exe と同じ値にする）。</param>
        /// <param name="culture">カルチャ名（例: zh）。</param>
        /// <param name="resourceName">埋め込むリソース名（例: RogueCastle.Resources.LocStrings.zh.resources）。</param>
        public SatelliteAssemblySpec(string assemblyName, Version assemblyVersion, string culture, string resourceName)
        {
            AssemblyName = assemblyName ?? throw new ArgumentNullException(nameof(assemblyName));
            AssemblyVersion = assemblyVersion ?? throw new ArgumentNullException(nameof(assemblyVersion));
            Culture = culture ?? throw new ArgumentNullException(nameof(culture));
            ResourceName = resourceName ?? throw new ArgumentNullException(nameof(resourceName));
        }

        /// <summary>アセンブリ名。</summary>
        public string AssemblyName { get; }

        /// <summary>アセンブリバージョン。</summary>
        public Version AssemblyVersion { get; }

        /// <summary>カルチャ名。</summary>
        public string Culture { get; }

        /// <summary>埋め込むリソース名。</summary>
        public string ResourceName { get; }
    }
}
