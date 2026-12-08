#Requires -Version 5.1
<#
.SYNOPSIS
    Rogue Legacy 日本語化パッチの配布物（フォルダーと ZIP）を作る。

.DESCRIPTION
    次の順に処理する。途中で失敗したら、その時点で理由を表示して止める（失敗を無視して先へ進まない）。

      1. 素材の生成に使うフォント（SIL Open Font License）を build\fonts に取得し、SHA-256 を照合する。
         取得済みのファイルは照合だけ行う。
      2. ソリューションを Release 構成でビルドする。
      3. AssetBuilder で、日本語フォントの文字画像（build\font）と見出し画像（build\headings）を生成する。
      4. dist\RogueLegacyJa-<版>\ に配布物を組み立て、ZIP にする。

    配布物にはゲームのファイル（exe・DLL・画像・原文）を一切含めない。
    ゲームのファイルは、利用者の PC 上でパッチツールが読み込んで加工する。

    このファイルは日本語を含むため、Windows PowerShell 5.1 でも正しく読めるよう UTF-8（BOM 付き）で保存する。

.PARAMETER NoPackage
    動作確認用。プログラムと data フォルダーだけを組み立て、文書の同梱と ZIP の作成を省く。

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
#>
[CmdletBinding()]
param(
    [switch]$NoPackage
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# Invoke-WebRequest の進捗表示は PowerShell 5.1 では処理が極端に遅くなるため出さない
$ProgressPreference = 'SilentlyContinue'

# ---------------------------------------------------------------------------
# 場所と設定
# ---------------------------------------------------------------------------

$Root = $PSScriptRoot
$Solution = Join-Path $Root 'RogueLegacyJa.sln'
$BuildDir = Join-Path $Root 'build'
$DistDir = Join-Path $Root 'dist'
$FontDir = Join-Path $BuildDir 'fonts'
$FontOut = Join-Path $BuildDir 'font'
$HeadingOut = Join-Path $BuildDir 'headings'
$HeadingSpec = Join-Path $Root 'assets\headings\headings.json'
$TranslationDir = Join-Path $Root 'assets\translation'
$NameTable = Join-Path $Root 'assets\heronames.tsv'

$AssetBuilderExe = Join-Path $Root 'src\RogueLegacyJa.AssetBuilder\bin\Release\net9.0\RogueLegacyJa.AssetBuilder.exe'
$PatcherBin = Join-Path $Root 'src\RogueLegacyJa.Patcher\bin\Release\net48'
$RuntimeDll = Join-Path $Root 'src\RogueLegacyJa.Runtime\bin\Release\net40\RogueLegacyJa.Runtime.dll'

$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$Utf8Bom = New-Object System.Text.UTF8Encoding($true)

# 素材の生成に使うフォントとそのライセンス文書。
# 版を固定したタグの URL から取得し、SHA-256 で内容が想定どおりかを確認する（取得元が変わっても気付けるようにする）。
# フォントファイルそのものは配布物に含めない（生成した文字画像・見出し画像だけを含める）。
$NotoSansBase = 'https://raw.githubusercontent.com/notofonts/noto-cjk/Sans2.004/Sans'
$NotoSerifBase = 'https://raw.githubusercontent.com/notofonts/noto-cjk/Serif2.003/Serif'
$SourceSansBase = 'https://raw.githubusercontent.com/adobe-fonts/source-sans/3.052R'
$FontFiles = @(
    # 本文用の日本語フォント（フォントの文字画像に使う）
    [pscustomobject]@{ Name = 'NotoSansJP-Medium.otf'; Url = "$NotoSansBase/SubsetOTF/JP/NotoSansJP-Medium.otf"; Sha256 = 'F396A3B57256E4515BE9CB41F7AAC54766D654890082A9F1B5C2451B5C093D8A' }
    # 見出し画像用（鍛冶屋の「新着」マーク）
    [pscustomobject]@{ Name = 'NotoSansJP-Black.otf'; Url = "$NotoSansBase/SubsetOTF/JP/NotoSansJP-Black.otf"; Sha256 = '3AA30B0956510F4205F759AB3079A5B658310EBCDA2577F290466EA51C948819' }
    # 見出し画像用（明朝体）
    [pscustomobject]@{ Name = 'NotoSerifJP-Black.otf'; Url = "$NotoSerifBase/SubsetOTF/JP/NotoSerifJP-Black.otf"; Sha256 = 'B7197366B775CCB6CD3473B7B09F2C5759A2FDFDBFEDF975029203828D0AD386' }
    [pscustomobject]@{ Name = 'NotoSerifJP-Bold.otf'; Url = "$NotoSerifBase/SubsetOTF/JP/NotoSerifJP-Bold.otf"; Sha256 = '1E03488A0D5E819F07FCD74F54703A7961BA466D3AE900F8A2A730541E6D4543' }
    # 欧文・キリル文字用（日本語フォントにない文字を補う。スタッフロールの人名など）
    [pscustomobject]@{ Name = 'SourceSans3-Medium.otf'; Url = "$SourceSansBase/OTF/SourceSans3-Medium.otf"; Sha256 = '02607DC31274D1589A996B8A78E71F256F56D1633A797FE8103DBD8FA9893DB6' }
    # ライセンス文書（配布物の licenses フォルダーに同梱する）
    [pscustomobject]@{ Name = 'LICENSE-NotoSansJP.txt'; Url = "$NotoSansBase/LICENSE"; Sha256 = '6A73F9541C2DE74158C0E7CF6B0A58EF774F5A780BF191F2D7EC9CC53EFE2BF2' }
    [pscustomobject]@{ Name = 'LICENSE-NotoSerifJP.txt'; Url = "$NotoSerifBase/LICENSE"; Sha256 = '6A73F9541C2DE74158C0E7CF6B0A58EF774F5A780BF191F2D7EC9CC53EFE2BF2' }
    [pscustomobject]@{ Name = 'LICENSE-SourceSans3.md'; Url = "$SourceSansBase/LICENSE.md"; Sha256 = '89AD2C4F66DD29127527493E729C31E731F111CF10FAF5774C3DB9275ED0C22C' }
)

# 配布物に同梱する文書（-NoPackage のときは省く）。Source はリポジトリ内のパス、Target は配布物の中のパス。
# 利用者がメモ帳などでそのまま開けるよう、すべて .txt（UTF-8 BOM 付き、改行 CRLF）にそろえて同梱する。
$Documents = @(
    # 利用者向けの説明書・ライセンス・権利表記
    [pscustomobject]@{ Source = 'package\README.txt'; Target = 'README.txt' }
    [pscustomobject]@{ Source = 'LICENSE'; Target = 'LICENSE.txt' }
    [pscustomobject]@{ Source = 'NOTICE.md'; Target = 'NOTICE.txt' }
    # 訳文の元になったローカライズ文字列のライセンス（配布物から通知を取り除いてはならない条件があるため同梱する）
    [pscustomobject]@{ Source = 'licenses\RogueLegacy1-LICENSE.md'; Target = 'licenses\RogueLegacy1-LICENSE.txt' }
    # 同梱しているライブラリのライセンス
    [pscustomobject]@{ Source = 'licenses\Mono.Cecil-LICENSE.txt'; Target = 'licenses\Mono.Cecil-LICENSE.txt' }
    # 文字画像・見出し画像の生成に使ったフォントのライセンス（取得時に SHA-256 を照合済み）
    [pscustomobject]@{ Source = 'build\fonts\LICENSE-NotoSansJP.txt'; Target = 'licenses\NotoSansJP-OFL.txt' }
    [pscustomobject]@{ Source = 'build\fonts\LICENSE-NotoSerifJP.txt'; Target = 'licenses\NotoSerifJP-OFL.txt' }
    [pscustomobject]@{ Source = 'build\fonts\LICENSE-SourceSans3.md'; Target = 'licenses\SourceSans3-OFL.txt' }
)

# 配布物に絶対に入れてはいけないゲームのファイル（誤って混入していないかを最後に確認する）
$ForbiddenPatterns = @('RogueLegacy.exe', 'RogueLegacy.resources.dll', 'DS2DEngine.dll', 'FNA.dll', 'InputSystem.dll', 'SpriteSystem.dll', 'Tweener.dll', '*.xnb')

# ---------------------------------------------------------------------------
# 補助関数
# ---------------------------------------------------------------------------

# 処理の区切りを表示する
function Write-Step {
    param([Parameter(Mandatory)] [string]$Message)
    Write-Host ''
    Write-Host "==> $Message" -ForegroundColor Cyan
}

# 外部コマンドを実行し、失敗（終了コードが 0 以外）なら例外にする
function Invoke-Tool {
    param(
        [Parameter(Mandatory)] [string]$FilePath,
        [Parameter(Mandatory)] [string[]]$Arguments
    )

    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$([IO.Path]::GetFileName($FilePath)) $($Arguments[0]) が失敗しました（終了コード $LASTEXITCODE）。上に表示された内容を確認してください。"
    }
}

# ファイルの SHA-256（16 進数の大文字）
function Get-Sha256 {
    param([Parameter(Mandatory)] [string]$Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToUpperInvariant()
}

# フォントなどを取得し（取得済みなら省略）、SHA-256 を照合する
function Get-VerifiedFile {
    param(
        [Parameter(Mandatory)] [pscustomobject]$File,
        [Parameter(Mandatory)] [string]$Directory
    )

    $path = Join-Path $Directory $File.Name
    if (Test-Path -LiteralPath $path) {
        $actual = Get-Sha256 $path
        if ($actual -ne $File.Sha256) {
            throw "$path の内容が想定と異なります（SHA-256: $actual）。このファイルを削除してから、もう一度実行してください（自動で取得し直します）。"
        }

        Write-Host "    確認済み: $($File.Name)"
        return
    }

    # 取得途中のファイルが正式な名前で残らないよう、一時的な名前で受け取ってから照合し、名前を変える
    $temp = "$path.download"
    Write-Host "    取得: $($File.Url)"
    try {
        Invoke-WebRequest -UseBasicParsing -Uri $File.Url -OutFile $temp
    }
    catch {
        throw "$($File.Name) を取得できませんでした（$($File.Url)）: $($_.Exception.Message)"
    }

    $downloaded = Get-Sha256 $temp
    if ($downloaded -ne $File.Sha256) {
        Remove-Item -LiteralPath $temp
        throw "取得した $($File.Name) の内容が想定と異なります（SHA-256: $downloaded）。取得元のファイルが変更された可能性があります。"
    }

    Move-Item -LiteralPath $temp -Destination $path
}

# 生成物のフォルダーを空の状態で作り直す。
# 誤って別の場所を消さないよう、build / dist の下以外は対象にしない。
function Reset-Directory {
    param([Parameter(Mandatory)] [string]$Path)

    $full = [IO.Path]::GetFullPath($Path)
    $allowedRoots = @($BuildDir, $DistDir) | ForEach-Object { [IO.Path]::GetFullPath($_).TrimEnd('\') + '\' }
    $isAllowed = @($allowedRoots | Where-Object { $full.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0
    if (-not $isAllowed) {
        throw "内部エラー: 生成物の置き場所（build / dist）以外のフォルダーを作り直そうとしました: $full"
    }

    if (Test-Path -LiteralPath $full) {
        Remove-Item -LiteralPath $full -Recurse -Force
    }

    New-Item -ItemType Directory -Path $full | Out-Null
}

# ファイルが存在することを確かめる（ビルドの出力漏れなどを早めに見つける）
function Assert-File {
    param([Parameter(Mandatory)] [string]$Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "必要なファイルがありません: $Path"
    }
}

# ファイルをコピーする（コピー先のフォルダーがなければ作る）
function Copy-File {
    param(
        [Parameter(Mandatory)] [string]$Source,
        [Parameter(Mandatory)] [string]$Destination
    )

    Assert-File $Source
    $parent = Split-Path -Parent $Destination
    if (-not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent | Out-Null
    }

    Copy-Item -LiteralPath $Source -Destination $Destination
}

# 文書を、メモ帳などで確実に読める形（UTF-8 BOM 付き、改行 CRLF）にしてコピーする
function Copy-TextDocument {
    param(
        [Parameter(Mandatory)] [string]$Source,
        [Parameter(Mandatory)] [string]$Destination
    )

    Assert-File $Source
    $parent = Split-Path -Parent $Destination
    if (-not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent | Out-Null
    }

    # ReadAllText は先頭の BOM を取り除いて読む
    $text = [IO.File]::ReadAllText($Source, $Utf8NoBom)
    $crlf = ($text -replace "`r`n", "`n") -replace "`n", "`r`n"
    [IO.File]::WriteAllText($Destination, $crlf, $Utf8Bom)
}

# Directory.Build.props から製品のバージョン（例: 1.0.0）を読む
function Get-ProductVersion {
    $props = Join-Path $Root 'Directory.Build.props'
    $node = Select-Xml -LiteralPath $props -XPath '/Project/PropertyGroup/Version' | Select-Object -First 1
    if ($null -eq $node) {
        throw "Directory.Build.props にバージョン（<Version>）がありません。"
    }

    $version = $node.Node.InnerText.Trim()
    if ($version -notmatch '^\d+\.\d+\.\d+$') {
        throw "Directory.Build.props のバージョンの書式が正しくありません（例: 1.0.0）: $version"
    }

    return $version
}

# 訳文ファイル（拡張子がちょうど .tsv のもの）をファイル名順に返す。
# -Filter '*.tsv' は 8.3 形式の短い名前とも照合されるため、エディターのバックアップ（ui.tsv~）や ui.tsvx も拾ってしまう。
# それらを配布物に入れるとパッチツールの読み込みと食い違うので、拡張子を比べ直して除く（パッチツールと同じ規則）
function Get-TranslationFiles {
    return @(Get-ChildItem -LiteralPath $TranslationDir -File -Filter '*.tsv' | Where-Object { $_.Extension -eq '.tsv' } | Sort-Object Name)
}

# 見出し一覧（headings.tsv）から、配布物に入れる画像のファイル名を読む
function Get-HeadingImageNames {
    param([Parameter(Mandatory)] [string]$ManifestPath)

    $names = foreach ($line in [IO.File]::ReadAllLines($ManifestPath, $Utf8NoBom)) {
        if ($line.Length -eq 0 -or $line.StartsWith('#')) {
            continue
        }

        $columns = $line.Split("`t")
        if ($columns.Length -lt 3) {
            throw "見出し一覧の書式が正しくありません（$ManifestPath）: $line"
        }

        $columns[2]
    }

    return @($names | Sort-Object -Unique)
}

# ---------------------------------------------------------------------------
# 本体
# ---------------------------------------------------------------------------

$Version = Get-ProductVersion
$PackageName = "RogueLegacyJa-$Version"
$PackageDir = Join-Path $DistDir $PackageName
$DataDir = Join-Path $PackageDir 'data'

Write-Host "Rogue Legacy 日本語化パッチ $Version の配布物を作成します。"

# --- 1. フォントの取得と照合 ------------------------------------------------
Write-Step 'フォントを確認しています'
if (-not (Test-Path -LiteralPath $FontDir)) {
    New-Item -ItemType Directory -Path $FontDir | Out-Null
}

# PowerShell 5.1 の既定では TLS 1.2 が無効な場合があるため有効にする
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
foreach ($file in $FontFiles) {
    Get-VerifiedFile -File $file -Directory $FontDir
}

# --- 2. ビルド --------------------------------------------------------------
Write-Step 'ソリューションをビルドしています（Release）'
Invoke-Tool 'dotnet' @('build', $Solution, '--configuration', 'Release', '--nologo', '--verbosity', 'minimal')

# --- 3. 素材の生成 ----------------------------------------------------------
Assert-File $AssetBuilderExe

Write-Step 'フォントの文字画像を生成しています'
# 訳文と名前の対応表で使っている文字を、フォントに必ず収録する
$TextFiles = @(Get-TranslationFiles | ForEach-Object { $_.FullName }) + @($NameTable)
if ($TextFiles.Count -lt 2) {
    throw "訳文ファイル（$TranslationDir\*.tsv）が見つかりません。"
}

Reset-Directory $FontOut
$fontArguments = @(
    'font',
    '--jp-font', (Join-Path $FontDir 'NotoSansJP-Medium.otf'),
    '--fallback-font', (Join-Path $FontDir 'SourceSans3-Medium.otf'),
    '--out-png', (Join-Path $FontOut 'font.png'),
    '--out-metrics', (Join-Path $FontOut 'font.tsv')
)
foreach ($textFile in $TextFiles) {
    $fontArguments += @('--text', $textFile)
}
Invoke-Tool $AssetBuilderExe $fontArguments

Write-Step '見出し画像を生成しています'
Reset-Directory $HeadingOut
Invoke-Tool $AssetBuilderExe @('headings', '--spec', $HeadingSpec, '--fonts', $FontDir, '--out', $HeadingOut)

# --- 4. 配布物の組み立て ----------------------------------------------------
Write-Step "配布物を組み立てています（$PackageDir）"
# 前回の ZIP が残っていると、作り直した配布フォルダーと中身の違う ZIP を配ってしまうおそれがあるため、先に消す
# （-NoPackage のときや、この後の処理で失敗したときにも、古い ZIP が残らないようにする）
$zipPath = Join-Path $DistDir "$PackageName.zip"
if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath
}
Reset-Directory $PackageDir

# パッチツール本体（exe・設定ファイル・ライブラリ）。.NET Framework 4.8 以外の実行環境は不要
Copy-File (Join-Path $PatcherBin 'RogueLegacyJa.exe') (Join-Path $PackageDir 'RogueLegacyJa.exe')
Copy-File (Join-Path $PatcherBin 'RogueLegacyJa.exe.config') (Join-Path $PackageDir 'RogueLegacyJa.exe.config')
$libraries = @(Get-ChildItem -LiteralPath $PatcherBin -Filter '*.dll')
if ($libraries.Count -eq 0) {
    throw "パッチツールのライブラリ（$PatcherBin\*.dll）が見つかりません。"
}
foreach ($library in $libraries) {
    Copy-File $library.FullName (Join-Path $PackageDir $library.Name)
}

# 日本語化に使う素材（すべてこのプロジェクトで作成したもの）
foreach ($textFile in (Get-TranslationFiles)) {
    Copy-File $textFile.FullName (Join-Path $DataDir "translation\$($textFile.Name)")
}
Copy-File $NameTable (Join-Path $DataDir 'names.tsv')
Copy-File (Join-Path $FontOut 'font.png') (Join-Path $DataDir 'font\font.png')
Copy-File (Join-Path $FontOut 'font.tsv') (Join-Path $DataDir 'font\font.tsv')
$headingManifest = Join-Path $HeadingOut 'headings.tsv'
Copy-File $headingManifest (Join-Path $DataDir 'headings\headings.tsv')
foreach ($image in (Get-HeadingImageNames $headingManifest)) {
    Copy-File (Join-Path $HeadingOut $image) (Join-Path $DataDir "headings\$image")
}
Copy-File $RuntimeDll (Join-Path $DataDir 'RogueLegacyJa.Runtime.dll')

if (-not $NoPackage) {
    foreach ($document in $Documents) {
        Copy-TextDocument (Join-Path $Root $document.Source) (Join-Path $PackageDir $document.Target)
    }
}

# ゲームのファイルが混入していないこと、ZIP で文字化けしないよう名前が ASCII だけであることを確かめる
$packagedFiles = @(Get-ChildItem -LiteralPath $PackageDir -Recurse -File)
foreach ($pattern in $ForbiddenPatterns) {
    $found = @($packagedFiles | Where-Object { $_.Name -like $pattern })
    if ($found.Count -gt 0) {
        throw "配布物にゲームのファイルが含まれています（配布できません）: $($found[0].FullName)"
    }
}
foreach ($file in $packagedFiles) {
    # 確かめるのは ZIP のエントリー名になる部分（パッケージ名 + 配布フォルダーからの相対パス）だけ。
    # リポジトリを置いたフォルダーのパスに日本語などが含まれていても、ZIP の中身には影響しない
    $entryName = $PackageName + '\' + $file.FullName.Substring($PackageDir.Length).TrimStart('\')
    if ($entryName -match '[^\x20-\x7E]') {
        throw "配布物のファイル名に ASCII 以外の文字が含まれています（ZIP の展開時に文字化けするおそれがあります）: $entryName"
    }
}

$totalBytes = ($packagedFiles | Measure-Object -Property Length -Sum).Sum
Write-Host ("    {0} 個のファイル、合計 {1:N1} MB" -f $packagedFiles.Count, ($totalBytes / 1MB))

if ($NoPackage) {
    Write-Step '文書の同梱と ZIP の作成を省きました（-NoPackage）'
    Write-Host "完了: $PackageDir"
    return
}

# --- 5. ZIP の作成 ----------------------------------------------------------
Write-Step 'ZIP を作成しています'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

# 書きかけの ZIP が正式な名前で残らないよう、一時的な名前で作り終えてから名前を変える（失敗したら一時ファイルを消す）
$partialZipPath = "$zipPath.partial"
if (Test-Path -LiteralPath $partialZipPath) {
    Remove-Item -LiteralPath $partialZipPath
}

# 展開すると RogueLegacyJa-<版> フォルダーが 1 つできるよう、エントリー名の先頭にフォルダー名を付ける。
# ZIP の仕様どおり区切り文字を「/」にするため、エントリーを 1 つずつ作る
# （Windows PowerShell 5.1 の ZipFile.CreateFromDirectory は区切り文字に「\」を使い、展開ツールによってはフォルダーが作られない）。
# 並び順をパス順に固定して、同じ内容なら同じ順序の ZIP になるようにする。
try {
    $zipStream = [IO.File]::Open($partialZipPath, [IO.FileMode]::CreateNew)
    try {
        $archive = New-Object System.IO.Compression.ZipArchive($zipStream, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in ($packagedFiles | Sort-Object FullName)) {
                $relative = $file.FullName.Substring($PackageDir.Length).TrimStart('\').Replace('\', '/')
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, "$PackageName/$relative", [IO.Compression.CompressionLevel]::Optimal)
            }
        }
        finally {
            $archive.Dispose()
        }
    }
    finally {
        $zipStream.Dispose()
    }
}
catch {
    if (Test-Path -LiteralPath $partialZipPath) {
        Remove-Item -LiteralPath $partialZipPath
    }
    throw
}

Move-Item -LiteralPath $partialZipPath -Destination $zipPath

$zip = Get-Item -LiteralPath $zipPath
Write-Host ("    {0}（{1:N1} MB）" -f $zip.FullName, ($zip.Length / 1MB))
Write-Host "    SHA-256: $(Get-Sha256 $zip.FullName)"
Write-Host ''
Write-Host '完了しました。'
