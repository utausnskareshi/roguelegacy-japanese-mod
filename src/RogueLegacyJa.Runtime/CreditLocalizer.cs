namespace RogueLegacyJa.Runtime
{
    /// <summary>
    /// スタッフロールの表記を補正する。
    ///
    /// ゲームはスタッフロールで、中国語版の翻訳担当者の名前に「言語名（中国語）」の文字列を付けて表示する。
    /// 日本語化では中国語スロットの言語名を「日本語」に置き換えているため、そのままでは
    /// 中国語版の翻訳担当者が日本語版を担当したかのような誤った表示になってしまう。
    /// これを防ぐため、日本語表示（中国語スロット）のときだけ言語名を「中国語」に差し替える。
    /// 副作用のない純粋関数。
    /// </summary>
    public static class CreditLocalizer
    {
        /// <summary>日本語表示のときに中国語版クレジットへ付ける言語名。</summary>
        internal const string ChineseLanguageNameInJapanese = "中国語";

        /// <summary>ゲーム内の言語番号のうち、中国語（簡体字）スロット（＝日本語表示）を表す値。</summary>
        internal const int ChineseLanguageValue = 7;

        /// <summary>
        /// 中国語版翻訳担当者のクレジットに付ける言語名を返す。
        /// </summary>
        /// <param name="localizedName">ゲームのリソースから取得した、現在の言語での「中国語」の表記。</param>
        /// <param name="languageType">現在の言語番号（ゲームの LanguageType の値）。</param>
        /// <returns>日本語表示のときは「中国語」、それ以外の言語ではリソースの表記そのもの。</returns>
        public static string ChineseLanguageName(string localizedName, int languageType)
        {
            return languageType == ChineseLanguageValue ? ChineseLanguageNameInJapanese : localizedName;
        }
    }
}
