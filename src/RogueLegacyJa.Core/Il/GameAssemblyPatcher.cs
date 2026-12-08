using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace RogueLegacyJa.Core.Il
{
    /// <summary>
    /// RogueLegacy.exe（ゲーム本体）の修正。修正は次の 3 点だけ。
    ///
    /// 1. 主人公の名前リスト: 中国語スロットでは exe に埋め込まれた専用の名前が使われるが、
    ///    これを他の言語と同じ「Content フォルダーの名前ファイル（英字）」から読むようにする。
    ///    セーブデータには英字の名前が保存されるため、日本語化を元に戻してもセーブデータは安全に使える。
    ///
    /// 2. 名前の表示: 中国語スロット（＝日本語）のときだけ、表示直前に補助 DLL で
    ///    英字の名前をカタカナに置き換える。
    ///
    /// 3. スタッフロール: 中国語版翻訳担当者のクレジットに付く言語名を、日本語表示のときだけ
    ///    「中国語」にする（言語選択肢の「中国語」を「日本語」と訳したことによる誤表示を防ぐ）。
    /// </summary>
    public static class GameAssemblyPatcher
    {
        private const string GameTypeName = "RogueCastle.Game";
        private const string LocaleBuilderTypeName = "RogueCastle.LocaleBuilder";
        private const string CreditsScreenTypeName = "RogueCastle.CreditsScreen";
        private const string NameLocalizerTypeName = "RogueLegacyJa.Runtime.NameLocalizer";
        private const string CreditLocalizerTypeName = "RogueLegacyJa.Runtime.CreditLocalizer";
        private const string RuntimeAssemblyName = "RogueLegacyJa.Runtime";

        /// <summary>スタッフロールで中国語版翻訳担当者の言語名を取得している文字列 ID。</summary>
        private const string ChineseLanguageNameId = "LOC_ID_OPTIONS_LANGUAGE_CHINESE";

        /// <summary>文字列 ID の読み込みから getResourceString 呼び出しまでの最大命令数（ID、省略可能引数、呼び出し）。</summary>
        private const int MaxInstructionsToResourceCall = 3;

        /// <summary>ゲーム内の言語番号のうち、中国語（簡体字）スロットを表す値。</summary>
        private const int ChineseLanguageValue = 7;

        /// <summary>どの言語にも一致しない値。名前リストの「中国語かどうか」の判定を常に偽にするために使う。</summary>
        private const int NoLanguageValue = 255;

        /// <summary>名前リストの初期化メソッド 1 つあたりの、言語判定の想定箇所数。</summary>
        private const int ExpectedChecksPerNameMethod = 3;

        /// <summary>
        /// RogueLegacy.exe を修正したバイト列を返す。入力は変更しない。
        /// </summary>
        /// <param name="originalExe">元の RogueLegacy.exe。</param>
        /// <param name="runtimeDll">補助 DLL（RogueLegacyJa.Runtime.dll）。呼び出し先の定義を取り込むために読む。</param>
        /// <param name="referenceDirectory">参照先の DLL（FNA.dll など）があるフォルダー（通常はゲームのフォルダー）。</param>
        /// <exception cref="PatchException">構造が想定と異なる場合（未対応のバージョン、適用済みなど）。</exception>
        public static byte[] Patch(byte[] originalExe, byte[] runtimeDll, string referenceDirectory)
        {
            if (originalExe == null)
            {
                throw new ArgumentNullException(nameof(originalExe));
            }

            if (runtimeDll == null)
            {
                throw new ArgumentNullException(nameof(runtimeDll));
            }

            using (var resolver = new GameAssemblyResolver(referenceDirectory))
            using (AssemblyDefinition runtime = CecilHelpers.Read(runtimeDll, resolver))
            using (AssemblyDefinition assembly = CecilHelpers.Read(originalExe, resolver))
            {
                ModuleDefinition module = assembly.MainModule;
                if (module.AssemblyReferences.Any(r => r.Name == RuntimeAssemblyName))
                {
                    throw new PatchException(module.Name + " はすでに日本語化の修正が適用されています。");
                }

                TypeDefinition game = CecilHelpers.RequireType(module, GameTypeName);
                TypeDefinition localeBuilder = CecilHelpers.RequireType(module, LocaleBuilderTypeName);
                MethodDefinition getLanguageType = CecilHelpers.RequireMethod(localeBuilder, "get_languageType");

                RedirectNameListToNameFile(CecilHelpers.RequireMethod(game, "InitializeMaleNameArray", "System.Boolean"), getLanguageType);
                RedirectNameListToNameFile(CecilHelpers.RequireMethod(game, "InitializeFemaleNameArray", "System.Boolean"), getLanguageType);

                MethodReference toDisplayName = CecilHelpers.ImportRuntimeMethod(module, runtime, NameLocalizerTypeName, "ToDisplayName");
                MethodDefinition nameHelper = CecilHelpers.RequireMethod(
                    game, "NameHelper", "System.String", "System.String", "System.Boolean", "System.Boolean");
                InsertDisplayNameConversion(nameHelper, getLanguageType, toDisplayName);

                TypeDefinition creditsScreen = CecilHelpers.RequireType(module, CreditsScreenTypeName);
                MethodReference chineseLanguageName = CecilHelpers.ImportRuntimeMethod(
                    module, runtime, CreditLocalizerTypeName, "ChineseLanguageName");
                FixChineseCreditLanguageName(
                    CecilHelpers.RequireMethod(creditsScreen, "InitializeCredits"), getLanguageType, chineseLanguageName);

                return CecilHelpers.Write(assembly);
            }
        }

        /// <summary>
        /// スタッフロールの「中国語版翻訳担当者（言語名）」の言語名を、補助 DLL を通して取得するよう変える（C# 相当）:
        /// <code>
        /// // 変更前
        /// "Virtualname (" + LocaleBuilder.getResourceString("LOC_ID_OPTIONS_LANGUAGE_CHINESE") + ")"
        /// // 変更後
        /// "Virtualname (" + CreditLocalizer.ChineseLanguageName(
        ///     LocaleBuilder.getResourceString("LOC_ID_OPTIONS_LANGUAGE_CHINESE"), (int)LocaleBuilder.languageType) + ")"
        /// </code>
        /// 取得した文字列を受け取って文字列を返すだけなので、スタック上の型は変わらず、前後の命令はそのまま使える。
        /// </summary>
        private static void FixChineseCreditLanguageName(
            MethodDefinition initializeCredits, MethodDefinition getLanguageType, MethodReference chineseLanguageName)
        {
            MethodBody body = initializeCredits.Body;
            body.SimplifyMacros();

            // 文字列 ID の読み込みの直後（省略可能引数の定数をはさむ）にある getResourceString 呼び出しを探す
            var resourceCalls = new List<Instruction>();
            for (int i = 0; i < body.Instructions.Count; i++)
            {
                Instruction load = body.Instructions[i];
                if (load.OpCode != OpCodes.Ldstr || !string.Equals(load.Operand as string, ChineseLanguageNameId, StringComparison.Ordinal))
                {
                    continue;
                }

                for (int j = i + 1; j < body.Instructions.Count && j <= i + MaxInstructionsToResourceCall; j++)
                {
                    Instruction candidate = body.Instructions[j];
                    if (candidate.OpCode == OpCodes.Call
                        && candidate.Operand is MethodReference called
                        && called.Name == "getResourceString"
                        && called.DeclaringType.FullName == LocaleBuilderTypeName
                        && called.ReturnType.FullName == "System.String")
                    {
                        resourceCalls.Add(candidate);
                        break;
                    }
                }
            }

            if (resourceCalls.Count != 1)
            {
                throw CecilHelpers.Unsupported(
                    initializeCredits.Module,
                    initializeCredits.Name + " 内の中国語の言語名の取得が " + resourceCalls.Count + " か所でした（想定は 1 か所）");
            }

            // getResourceString の戻り値（文字列）の後ろに「現在の言語番号」を積み、補助 DLL で言語名を差し替える
            ILProcessor il = body.GetILProcessor();
            Instruction pushLanguage = il.Create(OpCodes.Call, getLanguageType);
            Instruction replaceName = il.Create(OpCodes.Call, chineseLanguageName);
            il.InsertAfter(resourceCalls[0], pushLanguage);
            il.InsertAfter(pushLanguage, replaceName);

            body.OptimizeMacros();
        }

        /// <summary>
        /// 名前リストの初期化メソッドにある「現在の言語 == 中国語」の比較値を、どの言語にも一致しない値へ変える。
        /// これにより常に「中国語以外」の経路（名前ファイルからの読み込み）が実行される。
        /// </summary>
        private static void RedirectNameListToNameFile(MethodDefinition method, MethodDefinition getLanguageType)
        {
            MethodBody body = method.Body;
            body.SimplifyMacros(); // 短縮形の命令を通常形にそろえ、定数の置き換えで分岐先がずれないようにする

            List<Instruction> comparisons = FindLanguageComparisons(body, getLanguageType);
            if (comparisons.Count != ExpectedChecksPerNameMethod)
            {
                throw CecilHelpers.Unsupported(
                    method.Module,
                    method.Name + " 内の言語判定が " + comparisons.Count + " か所でした（想定は " + ExpectedChecksPerNameMethod + " か所）");
            }

            foreach (Instruction constant in comparisons)
            {
                constant.Operand = NoLanguageValue;
            }

            body.OptimizeMacros();
        }

        /// <summary>
        /// NameHelper の「名前の書式変換が終わった直後」に、表示名への変換を挿入する（C# 相当）:
        /// <code>
        /// if (LocaleBuilder.languageType == LanguageType.Chinese_Simp)
        /// {
        ///     playerName = NameLocalizer.ToDisplayName(playerName);
        /// }
        /// </code>
        /// </summary>
        private static void InsertDisplayNameConversion(MethodDefinition nameHelper, MethodDefinition getLanguageType, MethodReference toDisplayName)
        {
            MethodBody body = nameHelper.Body;
            body.SimplifyMacros();

            ParameterDefinition playerName = nameHelper.Parameters[0];
            ParameterDefinition isFemale = nameHelper.Parameters[2];

            // 挿入位置: 旧形式の名前を変換する ConvertPlayerNameFormat の呼び出しより後で、
            // 最初に isFemale を読み込んでいる命令（＝性別による分岐の入口）。
            int conversionCall = IndexOf(body, i => i.OpCode == OpCodes.Call && (i.Operand as MethodReference)?.Name == "ConvertPlayerNameFormat");
            if (conversionCall < 0)
            {
                throw CecilHelpers.Unsupported(nameHelper.Module, "NameHelper 内に ConvertPlayerNameFormat の呼び出しが見つかりません");
            }

            int anchorIndex = IndexOf(body, i => i.OpCode == OpCodes.Ldarg && ReferenceEquals(i.Operand, isFemale), conversionCall + 1);
            if (anchorIndex < 0)
            {
                throw CecilHelpers.Unsupported(nameHelper.Module, "NameHelper 内に性別による分岐が見つかりません");
            }

            // 分岐先として参照されている命令オブジェクトはそのまま残し、中身だけを新しい処理の先頭に書き換える。
            // こうすると、この位置へ飛んでくる既存の分岐がすべて新しい処理を通るようになる。
            Instruction anchor = body.Instructions[anchorIndex];
            ILProcessor il = body.GetILProcessor();
            Instruction originalLoad = il.Create(OpCodes.Ldarg, isFemale);

            anchor.OpCode = OpCodes.Call;
            anchor.Operand = getLanguageType;

            Instruction[] inserted =
            {
                il.Create(OpCodes.Ldc_I4, ChineseLanguageValue),
                il.Create(OpCodes.Bne_Un, originalLoad),
                il.Create(OpCodes.Ldarg, playerName),
                il.Create(OpCodes.Call, toDisplayName),
                il.Create(OpCodes.Starg, playerName),
                originalLoad,
            };

            Instruction previous = anchor;
            foreach (Instruction instruction in inserted)
            {
                il.InsertAfter(previous, instruction);
                previous = instruction;
            }

            body.OptimizeMacros();
        }

        /// <summary>「言語の取得」の直後に中国語スロットの値を読み込んでいる定数命令を列挙する。</summary>
        private static List<Instruction> FindLanguageComparisons(MethodBody body, MethodDefinition getLanguageType)
        {
            var result = new List<Instruction>();
            for (int i = 0; i + 1 < body.Instructions.Count; i++)
            {
                Instruction call = body.Instructions[i];
                Instruction constant = body.Instructions[i + 1];
                bool isLanguageGetter = call.OpCode == OpCodes.Call
                    && call.Operand is MethodReference reference
                    && reference.Name == getLanguageType.Name
                    && reference.DeclaringType.FullName == getLanguageType.DeclaringType.FullName;
                if (isLanguageGetter && constant.OpCode == OpCodes.Ldc_I4 && constant.Operand is int value && value == ChineseLanguageValue)
                {
                    result.Add(constant);
                }
            }

            return result;
        }

        /// <summary>startIndex 以降で条件に合う最初の命令の位置を返す。見つからなければ -1。</summary>
        private static int IndexOf(MethodBody body, Func<Instruction, bool> predicate, int startIndex = 0)
        {
            for (int i = startIndex; i < body.Instructions.Count; i++)
            {
                if (predicate(body.Instructions[i]))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
