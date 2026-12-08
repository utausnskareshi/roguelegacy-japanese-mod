using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace RogueLegacyJa.Core.Il
{
    /// <summary>
    /// DS2DEngine.dll（ゲームの描画エンジン）の修正。
    ///
    /// 次の 2 つのメソッドの先頭に分岐を 1 つずつ追加し、日本語の文字列だけを補助 DLL の処理へ回す。
    /// それ以外の文字列（英語など他言語）は、元の処理がそのまま実行される。
    ///   ・文字列の折り返し <c>TextObj.WordWrap(int)</c> … 禁則処理つきの折り返し（JaWordWrap）
    ///   ・特性「失読症」の文字の入れ替え <c>TextObj.RandomizeSentence(bool)</c> … 文字種ごとに区切った単語の中だけを
    ///     入れ替える（JaSentenceRandomizer。元の処理は空白のない日本語では数字や英字まで仮名と混ぜてしまう）
    /// </summary>
    public static class EngineAssemblyPatcher
    {
        private const string TextObjTypeName = "DS2DEngine.TextObj";
        private const string GameObjTypeName = "DS2DEngine.GameObj";
        private const string WordWrapTypeName = "RogueLegacyJa.Runtime.JaWordWrap";
        private const string SentenceRandomizerTypeName = "RogueLegacyJa.Runtime.JaSentenceRandomizer";

        /// <summary>追加する計測用メソッドの名前（適用済みかどうかの目印にもなる）。</summary>
        internal const string MeasureMethodName = "RogueLegacyJa_MeasureWidth";

        /// <summary>
        /// DS2DEngine.dll を修正したバイト列を返す。入力は変更しない。
        /// </summary>
        /// <param name="originalDll">元の DS2DEngine.dll。</param>
        /// <param name="runtimeDll">補助 DLL（RogueLegacyJa.Runtime.dll）。呼び出し先の定義を取り込むために読む。</param>
        /// <param name="referenceDirectory">参照先の DLL（FNA.dll など）があるフォルダー（通常はゲームのフォルダー）。</param>
        /// <exception cref="PatchException">構造が想定と異なる場合（未対応のバージョン、適用済みなど）。</exception>
        public static byte[] Patch(byte[] originalDll, byte[] runtimeDll, string referenceDirectory)
        {
            if (originalDll == null)
            {
                throw new ArgumentNullException(nameof(originalDll));
            }

            if (runtimeDll == null)
            {
                throw new ArgumentNullException(nameof(runtimeDll));
            }

            using (var resolver = new GameAssemblyResolver(referenceDirectory))
            using (AssemblyDefinition runtime = CecilHelpers.Read(runtimeDll, resolver))
            using (AssemblyDefinition assembly = CecilHelpers.Read(originalDll, resolver))
            {
                ModuleDefinition module = assembly.MainModule;
                TypeDefinition textObj = CecilHelpers.RequireType(module, TextObjTypeName);
                TypeDefinition gameObj = CecilHelpers.RequireType(module, GameObjTypeName);

                if (textObj.Methods.Any(m => m.Name == MeasureMethodName))
                {
                    throw new PatchException(module.Name + " はすでに日本語化の修正が適用されています。");
                }

                MethodDefinition wordWrap = CecilHelpers.RequireMethod(textObj, "WordWrap", "System.Int32");

                // 元の WordWrap が使っているメンバーを集める（同じものを追加コードでも使う）
                MethodDefinition getIsLogographic = CecilHelpers.RequireMethod(textObj, "get_isLogographic");
                MethodDefinition getText = CecilHelpers.RequireMethod(textObj, "get_Text");
                MethodDefinition setText = CecilHelpers.RequireMethod(textObj, "set_Text", "System.String");
                MethodDefinition getFont = CecilHelpers.RequireMethod(textObj, "get_Font");
                MethodDefinition getWidth = CecilHelpers.RequireMethod(gameObj, "get_Width");
                MethodDefinition getScaleX = CecilHelpers.RequireMethod(gameObj, "get_ScaleX");
                FieldDefinition fontSizeScale = CecilHelpers.RequireField(textObj, "m_internalFontSizeScale");
                MethodReference measureString = CecilHelpers.RequireCalledMethod(
                    wordWrap, "Microsoft.Xna.Framework.Graphics.SpriteFont", "MeasureString");
                FieldReference vectorX = CecilHelpers.RequireAccessedField(
                    wordWrap, "Microsoft.Xna.Framework.Vector2", "X");

                MethodReference shouldHandle = CecilHelpers.ImportRuntimeMethod(module, runtime, WordWrapTypeName, "ShouldHandle");
                MethodReference wrap = CecilHelpers.ImportRuntimeMethod(module, runtime, WordWrapTypeName, "Wrap");
                MethodReference funcConstructor = module.ImportReference(
                    typeof(Func<string, float>).GetConstructor(new[] { typeof(object), typeof(IntPtr) }));

                // 失読症の文字の入れ替え（構造の確認を書き換えより先に済ませ、途中で失敗して半端に書き換えないようにする）
                MethodDefinition randomizeSentence = CecilHelpers.RequireMethod(textObj, "RandomizeSentence", "System.Boolean");
                MethodReference randomize = CecilHelpers.ImportRuntimeMethod(module, runtime, SentenceRandomizerTypeName, "Randomize");

                MethodDefinition measureWidth = AddMeasureMethod(textObj, getFont, measureString, vectorX);
                InsertWordWrapPrefix(
                    wordWrap, getIsLogographic, getText, setText, getWidth, getScaleX,
                    fontSizeScale, vectorX, measureWidth, funcConstructor, shouldHandle, wrap);
                InsertRandomizeSentencePrefix(randomizeSentence, getIsLogographic, getText, setText, shouldHandle, randomize);

                return CecilHelpers.Write(assembly);
            }
        }

        /// <summary>
        /// 文字列の幅（拡大率を掛ける前）を返すインスタンスメソッドを TextObj に追加する。
        /// C# で書くと <c>float RogueLegacyJa_MeasureWidth(string text) => Font.MeasureString(text).X;</c> に相当する。
        /// </summary>
        private static MethodDefinition AddMeasureMethod(
            TypeDefinition textObj, MethodDefinition getFont, MethodReference measureString, FieldReference vectorX)
        {
            ModuleDefinition module = textObj.Module;
            var method = new MethodDefinition(
                MeasureMethodName,
                MethodAttributes.Private | MethodAttributes.HideBySig,
                module.TypeSystem.Single);
            method.Parameters.Add(new ParameterDefinition("text", ParameterAttributes.None, module.TypeSystem.String));

            ILProcessor il = method.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, getFont);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Callvirt, measureString);
            il.Emit(OpCodes.Ldfld, vectorX);
            il.Emit(OpCodes.Ret);

            textObj.Methods.Add(method);
            return method;
        }

        /// <summary>
        /// WordWrap の先頭に次の処理を挿入する（C# 相当）:
        /// <code>
        /// if (JaWordWrap.ShouldHandle(isLogographic, Text))
        /// {
        ///     if (Width &lt;= width) return;
        ///     Text = JaWordWrap.Wrap(Text, RogueLegacyJa_MeasureWidth, ScaleX * m_internalFontSizeScale.X, width);
        ///     return;
        /// }
        /// // ここから下は元の処理（変更なし）
        /// </code>
        /// </summary>
        private static void InsertWordWrapPrefix(
            MethodDefinition wordWrap,
            MethodDefinition getIsLogographic,
            MethodDefinition getText,
            MethodDefinition setText,
            MethodDefinition getWidth,
            MethodDefinition getScaleX,
            FieldDefinition fontSizeScale,
            FieldReference vectorX,
            MethodDefinition measureWidth,
            MethodReference funcConstructor,
            MethodReference shouldHandle,
            MethodReference wrap)
        {
            ILProcessor il = wordWrap.Body.GetILProcessor();
            Instruction originalStart = wordWrap.Body.Instructions[0];
            Instruction earlyReturn = il.Create(OpCodes.Ret);

            Instruction[] prefix =
            {
                // if (!JaWordWrap.ShouldHandle(isLogographic, Text)) goto 元の処理;
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Call, getIsLogographic),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Callvirt, getText),
                il.Create(OpCodes.Call, shouldHandle),
                il.Create(OpCodes.Brfalse, originalStart),

                // if (Width <= width) return;
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Callvirt, getWidth),
                il.Create(OpCodes.Ldarg_1),
                il.Create(OpCodes.Ble, earlyReturn),

                // Text = JaWordWrap.Wrap(Text, 計測関数, ScaleX * m_internalFontSizeScale.X, width);
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Callvirt, getText),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldftn, measureWidth),
                il.Create(OpCodes.Newobj, funcConstructor),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Callvirt, getScaleX),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldflda, fontSizeScale),
                il.Create(OpCodes.Ldfld, vectorX),
                il.Create(OpCodes.Mul),
                il.Create(OpCodes.Ldarg_1),
                il.Create(OpCodes.Call, wrap),
                il.Create(OpCodes.Callvirt, setText),
                earlyReturn,
            };

            foreach (Instruction instruction in prefix)
            {
                il.InsertBefore(originalStart, instruction);
            }
        }

        /// <summary>
        /// RandomizeSentence の先頭に次の処理を挿入する（C# 相当）:
        /// <code>
        /// if (JaWordWrap.ShouldHandle(isLogographic, Text))
        /// {
        ///     string original = Text;
        ///     string result = JaSentenceRandomizer.Randomize(original, randomizeNumbers);
        ///     if ((object)result != (object)original) Text = result;
        ///     return;
        /// }
        /// // ここから下は元の処理（変更なし）
        /// </code>
        /// 対象にする文字列は折り返しと同じ判定（日本語の文字列）にする。
        /// 何も入れ替わらなかったときに Text を設定し直さないのは、元の処理と同じく、
        /// 設定し直すとキー画像つきの文字列（KeyIconTextObj）の画像が消えるため。
        /// </summary>
        private static void InsertRandomizeSentencePrefix(
            MethodDefinition randomizeSentence,
            MethodDefinition getIsLogographic,
            MethodDefinition getText,
            MethodDefinition setText,
            MethodReference shouldHandle,
            MethodReference randomize)
        {
            TypeReference stringType = randomizeSentence.Module.TypeSystem.String;
            var original = new VariableDefinition(stringType);
            var result = new VariableDefinition(stringType);
            randomizeSentence.Body.Variables.Add(original);
            randomizeSentence.Body.Variables.Add(result);

            ILProcessor il = randomizeSentence.Body.GetILProcessor();
            Instruction originalStart = randomizeSentence.Body.Instructions[0];
            Instruction earlyReturn = il.Create(OpCodes.Ret);

            Instruction[] prefix =
            {
                // if (!JaWordWrap.ShouldHandle(isLogographic, Text)) goto 元の処理;
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Call, getIsLogographic),
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Callvirt, getText),
                il.Create(OpCodes.Call, shouldHandle),
                il.Create(OpCodes.Brfalse, originalStart),

                // string original = Text;
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Callvirt, getText),
                il.Create(OpCodes.Stloc, original),

                // string result = JaSentenceRandomizer.Randomize(original, randomizeNumbers);
                il.Create(OpCodes.Ldloc, original),
                il.Create(OpCodes.Ldarg_1),
                il.Create(OpCodes.Call, randomize),
                il.Create(OpCodes.Stloc, result),

                // if ((object)result == (object)original) return;
                il.Create(OpCodes.Ldloc, result),
                il.Create(OpCodes.Ldloc, original),
                il.Create(OpCodes.Beq, earlyReturn),

                // Text = result;
                il.Create(OpCodes.Ldarg_0),
                il.Create(OpCodes.Ldloc, result),
                il.Create(OpCodes.Callvirt, setText),
                earlyReturn,
            };

            foreach (Instruction instruction in prefix)
            {
                il.InsertBefore(originalStart, instruction);
            }
        }
    }
}
