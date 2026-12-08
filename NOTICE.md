# 権利表記（NOTICE）

## ライセンスの区分

このリポジトリと配布物には、ライセンスの異なる次の 3 種類のものが含まれています。

1. プログラム
   - 対象: src/、build.ps1 などのソースコードと、そこからビルドしたプログラム（RogueLegacyJa.exe、RogueLegacyJa.Core.dll、RogueLegacyJa.Runtime.dll）
   - ライセンス: MIT License（Copyright (c) 2026 歌うＬＩＮＥ彼氏。全文は LICENSE。配布 ZIP では LICENSE.txt）
2. 日本語訳データ
   - 対象: assets/ 以下の訳文・名前の対応表・見出し画像の定義と、そこから生成した配布物の data フォルダーの訳文（translation）・名前の対応表（names.tsv）・見出し画像（headings）
   - ライセンス: Rogue Legacy 1 のソースコードに含まれるローカライズ文字列を翻訳した改変物のため、Rogue Legacy Source Code License v1.0（licenses/RogueLegacy1-LICENSE.md）の条件に従います。営利目的での利用・再配布（販売、広告の同梱を含む）はできません。
3. 日本語フォントの文字画像
   - 対象: 配布物の data/font フォルダー（Noto Sans JP と Source Sans 3 の文字を描画した画像と文字情報）
   - ライセンス: SIL Open Font License 1.1（配布物の licenses フォルダーに全文を同梱）

## Rogue Legacy と Epic Games について

- Rogue Legacy は Cellar Door Games Inc. の商標です。
- Epic Games は、米国およびその他の国における Epic Games, Inc. の商標または登録商標です。
- RogueLegacyJa は有志による非公式の日本語化パッチです。Cellar Door Games とも Epic Games, Inc. とも関係がなく、両社の承認・保証を受けたものではありません。
- 配布物には Rogue Legacy のプログラム・画像・音楽・原文を含めていません。日本語化に必要な加工は、利用者の PC 上で、利用者が持っているゲームのファイルに対して行います。

## Rogue Legacy 1 のソースコードに基づく部分

本パッチの日本語訳は、Rogue Legacy 1 のソースコード（https://github.com/flibitijibibo/RogueLegacy1 ）に含まれるローカライズ文字列を翻訳した改変物です。

- Rogue Legacy 1 のソースコードとローカライズ文字列は Cellar Door Games の著作物です（Copyright (c) 2013-2024 Cellar Door Games）。本パッチの日本語訳はこれに基づいています。
- 本パッチの日本語訳は公式の翻訳ではなく、改変版（非公式の日本語訳）です。
- Rogue Legacy Source Code License v1.0 の条件に従い、営利目的での利用・再配布（販売、広告の同梱を含む）はできません。
- ライセンス本文: licenses/RogueLegacy1-LICENSE.md（配布 ZIP では licenses\RogueLegacy1-LICENSE.txt）

## 第三者のソフトウェア

- Mono.Cecil 0.11.6（https://github.com/jbevain/cecil ）
  - 用途: ゲームの exe / DLL の修正（配布物に DLL を同梱）
  - Copyright (c) 2008 - 2015 Jb Evain / Copyright (c) 2008 - 2011 Novell, Inc.
  - MIT License: licenses/Mono.Cecil-LICENSE.txt

## フォント

フォントファイルそのものは配布物に含めていません。次のフォントから生成した画像（日本語フォントの文字画像、見出し画像）を含めています。

- Noto Sans JP 2.004（https://github.com/notofonts/noto-cjk ）
  - © 2014-2021 Adobe (http://www.adobe.com/).
  - 用途: 本文の文字画像、見出し画像
  - SIL Open Font License 1.1: licenses\NotoSansJP-OFL.txt（配布 ZIP に同梱）
- Noto Serif JP 2.003（https://github.com/notofonts/noto-cjk ）
  - © 2017-2024 Adobe (http://www.adobe.com/).
  - 用途: 見出し画像
  - SIL Open Font License 1.1: licenses\NotoSerifJP-OFL.txt（配布 ZIP に同梱）
- Source Sans 3 3.052（https://github.com/adobe-fonts/source-sans ）
  - Copyright 2010-2022 Adobe (http://www.adobe.com/), with Reserved Font Name 'Source'.
  - 用途: 欧文・キリル文字の文字画像（スタッフロールの人名など）
  - SIL Open Font License 1.1: licenses\SourceSans3-OFL.txt（配布 ZIP に同梱）

Noto は Google Inc. の商標です。Source は米国およびその他の国における Adobe の商標です。

リポジトリにはフォントとそのライセンス文書を含めていません。build.ps1 が版を固定した URL から build/fonts に取得します。

## ビルド時のみ使用するもの（配布物には含まれません）

- SkiaSharp（MIT License）: 文字画像・見出し画像の生成
