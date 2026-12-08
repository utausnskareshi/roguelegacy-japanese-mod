using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;

namespace RogueLegacyJa.Core.Patching
{
    /// <summary>ゲームフォルダーの状態。</summary>
    public enum InstallationStatus
    {
        /// <summary>日本語化されていない（対応バージョンの元のファイルのまま）。日本語化できる。</summary>
        NotPatched,

        /// <summary>日本語化されている。元に戻せる。</summary>
        Patched,

        /// <summary>日本語化の途中で中断された、または日本語化後にファイルが変更された。「元に戻す」が必要。</summary>
        NeedsRestore,

        /// <summary>対応していないバージョン、またはほかの改造が加えられている。何もできない。</summary>
        Unsupported,
    }

    /// <summary>ゲームフォルダーの状態の確認結果。不変。</summary>
    public sealed class InspectionResult
    {
        /// <summary>結果を指定して作成する。</summary>
        public InspectionResult(InstallationStatus status, IEnumerable<string> details)
        {
            Status = status;
            Details = (details ?? throw new ArgumentNullException(nameof(details))).ToList();
        }

        /// <summary>状態。</summary>
        public InstallationStatus Status { get; }

        /// <summary>状態の理由や、問題のあるファイルの説明（画面に表示する日本語の文）。</summary>
        public IReadOnlyList<string> Details { get; }
    }

    /// <summary>適用・復元の結果。不変。</summary>
    public sealed class PatchResult
    {
        /// <summary>結果を指定して作成する。</summary>
        public PatchResult(IEnumerable<string> warnings)
        {
            Warnings = (warnings ?? throw new ArgumentNullException(nameof(warnings))).ToList();
        }

        /// <summary>処理は完了したが、利用者に伝えるべき注意点（言語設定を変えられなかった等）。</summary>
        public IReadOnlyList<string> Warnings { get; }
    }

    /// <summary>
    /// 日本語化パッチの適用と、元に戻す処理の本体。
    ///
    /// 安全のための方針:
    ///   ・対応バージョンの元のファイル（SHA-256 で確認）にしか適用しない。
    ///   ・書き換える前に元のファイルをバックアップし、バックアップの内容も SHA-256 で確認する。
    ///   ・処理の段階を状態ファイルに記録してから書き換える。途中で失敗したら、その場で元に戻す。
    ///     強制終了などで中断した場合も、次回起動時に状態ファイルから検出して元に戻せる。
    ///   ・元に戻すときは、バックアップが元の内容と一致する場合だけ書き戻す。
    ///     日本語化の後にゲームの更新などで変わったファイルは上書きしない。
    ///   ・ファイルの書き込みは、一時ファイルに書いてから入れ替える（書きかけのファイルを残さない）。
    /// </summary>
    public sealed class PatchEngine
    {
        /// <summary>
        /// 設定ファイルを扱えない（別のアカウントで実行している）ときの警告の書き出し。
        /// 「管理者として起動し直すときに、別のアカウント（管理者）の資格情報を入力した場合」に当たる。
        /// </summary>
        private const string OtherAccountReason = "ゲームを遊ぶアカウントとは別のアカウント（管理者）として実行しているため、";

        private readonly string gameDirectory;
        private readonly string? configPath;
        private readonly GameFileSet fileSet;
        private readonly string toolVersion;
        private readonly Func<bool> isGameRunning;

        /// <summary>
        /// 対象を指定して作成する。
        /// </summary>
        /// <param name="gameDirectory">ゲームのフォルダー（RogueLegacy.exe のあるフォルダー）。</param>
        /// <param name="configPath">
        /// ゲームの設定ファイル（GameConfig.ini）のパス。ゲームを遊ぶ人とは別のアカウントで実行している
        /// （管理者として起動し直すときに別の管理者の資格情報が入力された）ため、遊ぶ人の設定ファイルが分からない場合は null。
        /// null のときは言語設定に一切触れず、ゲームのオプションで言語を選ぶよう警告で伝える。
        /// </param>
        /// <param name="fileSet">対応バージョンのファイル一覧。</param>
        /// <param name="toolVersion">状態ファイルに記録するパッチツールのバージョン。</param>
        /// <param name="isGameRunning">ゲームが起動中かどうかを返す関数。</param>
        public PatchEngine(string gameDirectory, string? configPath, GameFileSet fileSet, string toolVersion, Func<bool> isGameRunning)
        {
            if (string.IsNullOrEmpty(gameDirectory))
            {
                throw new ArgumentException("ゲームのフォルダーを指定してください。", nameof(gameDirectory));
            }

            if (configPath != null && configPath.Length == 0)
            {
                throw new ArgumentException("設定ファイルのパスを指定してください（扱わない場合は null）。", nameof(configPath));
            }

            this.gameDirectory = Path.GetFullPath(gameDirectory);
            this.configPath = configPath;
            this.fileSet = fileSet ?? throw new ArgumentNullException(nameof(fileSet));
            this.toolVersion = toolVersion ?? throw new ArgumentNullException(nameof(toolVersion));
            this.isGameRunning = isGameRunning ?? throw new ArgumentNullException(nameof(isGameRunning));
        }

        /// <summary>
        /// ゲームフォルダーの状態を確認する（ファイルは変更しない）。
        /// </summary>
        public InspectionResult Inspect()
        {
            if (!File.Exists(GamePath(PatchLayout.GameExecutable)))
            {
                return new InspectionResult(InstallationStatus.Unsupported, new[] { "ゲームのフォルダーに " + PatchLayout.GameExecutable + " が見つかりません。" });
            }

            StateFileContent stateFile = ReadStateFile();
            if (!stateFile.Exists)
            {
                return InspectWithoutState();
            }

            PatchState? state = stateFile.State;
            if (state == null)
            {
                return new InspectionResult(
                    InstallationStatus.NeedsRestore,
                    new[] { "日本語化の状態を記録したファイル（" + PatchLayout.StateFile + "）を読み取れません: " + stateFile.Error });
            }

            switch (state.Phase)
            {
                case PatchPhase.Applying:
                    return new InspectionResult(InstallationStatus.NeedsRestore, new[] { "前回の日本語化が途中で中断されています。" });
                case PatchPhase.Restoring:
                    return new InspectionResult(InstallationStatus.NeedsRestore, new[] { "前回の「元に戻す」処理が途中で中断されています。" });
                default:
                    return InspectAppliedState(state);
            }
        }

        /// <summary>
        /// 日本語化する。失敗した場合は変更を取り消してから例外を投げる。
        /// </summary>
        /// <param name="builder">書き込むファイルを作る処理。</param>
        /// <param name="progress">進行状況の通知先。</param>
        /// <exception cref="PatchException">日本語化できない状態、または処理に失敗した場合（メッセージは画面表示用）。</exception>
        public PatchResult Apply(IPatchOutputBuilder builder, IProgress<string> progress)
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (progress == null)
            {
                throw new ArgumentNullException(nameof(progress));
            }

            EnsureGameNotRunning();

            progress.Report("ゲームのファイルを確認しています…");
            InspectionResult inspection = Inspect();
            if (inspection.Status != InstallationStatus.NotPatched)
            {
                throw new PatchException("現在の状態では日本語化できません。" + Environment.NewLine + string.Join(Environment.NewLine, inspection.Details));
            }

            // 書き込む内容をすべてメモリー上で作ってから、ゲームフォルダーの書き換えを始める
            PatchOutput output = builder.Build(gameDirectory, progress);

            // 作成には数十秒かかるため、その間にゲームが起動されていないか、書き換えを始める前にもう一度確かめる
            // （起動されていると書き込みが共有違反で失敗し、取り消しのメッセージに英語のシステムの文が出てしまう）
            EnsureGameNotRunning();

            Dictionary<string, string> expectedHashes = output.Files.ToDictionary(
                f => f.RelativePath, f => FileHash.OfBytes(f.Content), StringComparer.OrdinalIgnoreCase);
            List<PatchedFileRecord> records = CreateRecords(output, expectedHashes);
            List<string> addedFiles = output.Files.Where(f => fileSet.IsAddedFile(f.RelativePath)).Select(f => f.RelativePath).ToList();

            var state = new PatchState(toolVersion, fileSet.VersionName, PatchPhase.Applying, records, addedFiles, config: null);
            BeginApplying(state);

            try
            {
                progress.Report("元のファイルをバックアップしています…");
                foreach (PatchedFileRecord record in records)
                {
                    BackUp(record);
                }

                progress.Report("ゲームのファイルを書き換えています…");
                foreach (PatchOutputFile file in output.Files)
                {
                    SafeFile.WriteAtomically(GamePath(file.RelativePath), file.Content, overwriteReadOnly: true);
                }

                progress.Report("書き換えたファイルを確認しています…");
                foreach (PatchOutputFile file in output.Files)
                {
                    if (!string.Equals(FileHash.OfFile(GamePath(file.RelativePath)), expectedHashes[file.RelativePath], StringComparison.Ordinal))
                    {
                        throw new PatchException(file.RelativePath + " を正しく書き込めませんでした。");
                    }
                }

                progress.Report("ゲームの言語設定を日本語にしています…");
                var warnings = new List<string>();
                ConfigPlan plan = PlanConfigLanguage(warnings);
                // 設定を書き換える前に、元に戻すための記録を状態ファイルへ残す
                state = state.WithConfig(plan.Record);
                WriteState(state);
                ApplyConfigPlan(plan, warnings);

                state = state.WithPhase(PatchPhase.Applied);
                WriteState(state);
                return new PatchResult(warnings);
            }
            catch (Exception failure)
            {
                // 例外の種類を問わず、ゲームフォルダーを元の状態へ戻してから、原因を含めた例外として伝える
                progress.Report("失敗したため、変更を取り消しています…");
                throw RollBack(state, failure, progress);
            }
        }

        /// <summary>
        /// 日本語化する前の状態に戻す（中断された処理の後始末を含む）。
        /// </summary>
        /// <param name="progress">進行状況の通知先。</param>
        /// <exception cref="PatchException">元に戻せないファイルがある場合など（メッセージは画面表示用）。</exception>
        public PatchResult Restore(IProgress<string> progress)
        {
            if (progress == null)
            {
                throw new ArgumentNullException(nameof(progress));
            }

            EnsureGameNotRunning();

            try
            {
                StateFileContent stateFile = ReadStateFile();
                if (!stateFile.Exists && !fileSet.Targets.Any(HasValidBackup))
                {
                    throw new PatchException("日本語化されていないため、元に戻す必要はありません。");
                }

                return RestoreCore(stateFile.State, progress);
            }
            catch (Exception ex) when (IsFileSystemError(ex))
            {
                // ファイルを開いているほかのプログラムなどで書き換えに失敗した。英語のシステムの文だけを見せずに、対処の方法を添える。
                // 状態ファイルとバックアップは最後に消すため残っており、原因を取り除いてからやり直せば続きから元に戻せる
                throw new PatchException(
                    "元に戻す処理を最後まで行えませんでした。" + Environment.NewLine +
                    "原因: " + Describe(ex) + Environment.NewLine + Environment.NewLine +
                    "ゲームや、ゲームのファイルを開いているほかのプログラム（ウイルス対策ソフトなど）を終了してから、" +
                    "もう一度「元に戻す」を実行してください。途中まで戻した状態から続けて元に戻せます。",
                    ex);
            }
        }

        /// <summary>例外を、画面に表示する短い説明にする。</summary>
        internal static string Describe(Exception exception)
        {
            switch (exception)
            {
                case PatchException _:
                    return exception.Message;
                case UnauthorizedAccessException _:
                case SecurityException _:
                    return "ファイルを書き換える権限がありません（" + exception.Message + "）";
                case IOException _:
                    return exception.Message;
                default:
                    return exception.GetType().FullName + ": " + exception.Message;
            }
        }

        /// <summary>状態ファイルがないとき: 元のファイルのままかどうかを確かめる。</summary>
        private InspectionResult InspectWithoutState()
        {
            var mismatches = new List<string>();
            foreach (GameFile target in fileSet.Targets)
            {
                string path = GamePath(target.RelativePath);
                if (!File.Exists(path))
                {
                    mismatches.Add(target.RelativePath + "（見つかりません）");
                }
                else if (!IsOriginal(path, target))
                {
                    mismatches.Add(target.RelativePath + "（内容が異なります）");
                }
            }

            if (mismatches.Count == 0)
            {
                return new InspectionResult(InstallationStatus.NotPatched, new[] { "日本語化されていません。" });
            }

            if (fileSet.Targets.Any(HasValidBackup))
            {
                // 状態ファイルだけが失われた場合。バックアップから元に戻せる
                return new InspectionResult(
                    InstallationStatus.NeedsRestore,
                    new[] { "日本語化の状態を記録したファイルがありませんが、元のファイルのバックアップが残っています。" });
            }

            var details = new List<string>
            {
                "ゲームのファイルが、このパッチが対応しているバージョン（" + fileSet.VersionName + "）と一致しません。",
                "ゲームが更新されたか、ほかの改造が加えられている可能性があります。",
            };
            details.AddRange(mismatches.Select(m => "・" + m));
            details.Add("Epic Games Launcher でゲームのファイルの検証（修復）を行うと、適用できるようになる場合があります。");
            return new InspectionResult(InstallationStatus.Unsupported, details);
        }

        /// <summary>適用済みの状態ファイルがあるとき: 記録どおりの内容かどうかを確かめる。</summary>
        private InspectionResult InspectAppliedState(PatchState state)
        {
            var problems = new List<string>();
            foreach (PatchedFileRecord record in state.Files)
            {
                string? current = FileHash.OfFileIfExists(GamePath(record.RelativePath));
                if (current == null)
                {
                    problems.Add(record.RelativePath + " が見つかりません。");
                }
                else if (!string.Equals(current, record.PatchedSha256, StringComparison.Ordinal))
                {
                    problems.Add(record.RelativePath + (string.Equals(current, record.OriginalSha256, StringComparison.Ordinal)
                        ? " が日本語化する前の内容に戻っています。"
                        : " が日本語化した後に変更されています。"));
                }

                if (!File.Exists(BackupPath(record.RelativePath)))
                {
                    problems.Add(record.RelativePath + " のバックアップが見つかりません。");
                }
            }

            problems.AddRange(state.AddedFiles.Where(added => !File.Exists(GamePath(added))).Select(added => added + " が見つかりません。"));
            if (problems.Count == 0)
            {
                return new InspectionResult(InstallationStatus.Patched, new[] { "日本語化されています。" });
            }

            var details = new List<string>
            {
                "日本語化した後にゲームのファイルが変更されています。",
                "ゲームの更新や、Epic Games Launcher によるファイルの検証（修復）が行われた可能性があります。",
            };
            details.AddRange(problems.Select(p => "・" + p));
            return new InspectionResult(InstallationStatus.NeedsRestore, details);
        }

        /// <summary>
        /// 元に戻す処理の本体。日本語化の失敗時の取り消しにも使う。
        /// </summary>
        /// <param name="state">状態ファイルの内容（読めなかった場合は null）。</param>
        /// <param name="progress">進行状況の通知先。</param>
        private PatchResult RestoreCore(PatchState? state, IProgress<string> progress)
        {
            // 適用済みでない（中断・取り消し・状態不明）場合は、記録と異なる内容のファイルも
            // このパッチが書きかけたものとみなしてバックアップから戻す
            bool interrupted = state == null || state.Phase != PatchPhase.Applied;
            if (state != null && state.Phase == PatchPhase.Applied)
            {
                // 「元に戻す途中」と記録してから書き換える。日本語化の後に（ゲームの更新などで）変わったファイルは
                // 触らずに残すため、その記録をここで外しておく。外さないと、途中で失敗してやり直したときに
                // 「中断された」扱いになり、更新されたファイルまでバックアップ（古い版）で上書きしてしまう
                WriteState(state.WithPhase(PatchPhase.Restoring).WithoutFiles(FindFilesChangedAfterPatch(state)));
            }

            // 適用中（日本語化の失敗時の取り消し・中断の後始末）と元に戻す途中の状態ファイルは、そのままで「中断された」ことを
            // 表すため書き直さない（書き直しに失敗したせいで、取り消しそのものが止まらないようにする）

            var warnings = new List<string>();
            var unrestored = new List<string>();
            progress.Report("元のファイルに戻しています…");
            foreach (GameFile target in fileSet.Targets)
            {
                RestoreFile(target, state, interrupted, warnings, unrestored);
            }

            progress.Report("ゲームの言語設定を元に戻しています…");
            if (configPath == null)
            {
                // 遊ぶ人の設定ファイルが分からないため確かめられない。日本語化のときに言語を変えた場合や、
                // 案内に従って利用者が「Chinese」を選んだ場合は、元に戻すとその枠は原文の中国語で表示されるため、選び直すよう伝える。
                // ただし日本語化が完了していない（適用中のまま＝失敗時の取り消しや中断の後始末）で、言語設定も変えていなければ、
                // 利用者が言語を選び直す理由はないため伝えない
                bool languageMayHaveChanged = state == null
                    || state.Phase != PatchPhase.Applying
                    || (state.Config != null && state.Config.Changed);
                if (languageMayHaveChanged)
                {
                    warnings.Add(OtherAccountReason + "ゲームの言語設定は元に戻していません。" +
                        "ゲームのオプションの言語で「Chinese」（日本語化後は「日本語」と表示）を選んでいた場合は、日本語化する前の言語を選び直してください。");
                }
            }
            else if (state == null)
            {
                // 状態ファイルが失われていると、元の言語も、言語を変えたのがパッチかどうかも分からない
                WarnIfLanguageIsJapaneseSlot(warnings);
            }
            else
            {
                RevertConfigLanguage(state.Config, warnings);
            }

            if (unrestored.Count > 0)
            {
                // 補助 DLL などを消すと、書き換えたままの exe が動かなくなるため、残したまま中断する
                throw new PatchException(
                    "次のファイルを元に戻せませんでした:" + Environment.NewLine +
                    string.Join(Environment.NewLine, unrestored.Select(u => "・" + u)) + Environment.NewLine + Environment.NewLine +
                    "Epic Games Launcher でゲームのファイルの検証（修復）を行ってから、もう一度「元に戻す」を実行してください。");
            }

            progress.Report("日本語化で追加したファイルを削除しています…");
            RemoveToolFiles();
            return new PatchResult(warnings);
        }

        /// <summary>ファイル 1 件をバックアップから元に戻す。</summary>
        private void RestoreFile(GameFile target, PatchState? state, bool interrupted, List<string> warnings, List<string> unrestored)
        {
            string path = GamePath(target.RelativePath);
            string? current = FileHash.OfFileIfExists(path);
            if (string.Equals(current, target.Sha256, StringComparison.Ordinal))
            {
                return; // 元の内容のまま（または復元済み）
            }

            PatchedFileRecord? record = state?.FindFile(target.RelativePath);
            if (state != null && record == null)
            {
                // 状態ファイルに記録がない＝このパッチは書き換えていない。関係のない変更なので触らない
                warnings.Add(target.RelativePath + " は日本語化とは関係なく変更されているため、そのままにしました。");
                return;
            }

            bool writtenByPatch = current == null
                || interrupted
                || (record != null && string.Equals(current, record.PatchedSha256, StringComparison.Ordinal));
            if (!writtenByPatch)
            {
                warnings.Add(target.RelativePath + " は日本語化した後に（ゲームの更新などで）変更されているため、そのままにしました。");
                return;
            }

            string backupPath = BackupPath(target.RelativePath);
            if (!File.Exists(backupPath))
            {
                unrestored.Add(target.RelativePath + "（バックアップが見つかりません）");
                return;
            }

            byte[] original = File.ReadAllBytes(backupPath);
            if (!string.Equals(FileHash.OfBytes(original), target.Sha256, StringComparison.Ordinal))
            {
                unrestored.Add(target.RelativePath + "（バックアップの内容が壊れています）");
                return;
            }

            SafeFile.WriteAtomically(path, original, overwriteReadOnly: true);
            if (!string.Equals(FileHash.OfFile(path), target.Sha256, StringComparison.Ordinal))
            {
                unrestored.Add(target.RelativePath + "（書き戻した内容を確認できません）");
            }
        }

        /// <summary>
        /// 日本語化の後に（ゲームの更新などで）変更されたファイル＝「元に戻す」で触らずに残すファイルの相対パスを返す。
        /// 判定は、適用済みの状態から元に戻すときの <see cref="RestoreFile"/> と同じ
        /// （記録があり、ファイルがあって、元の内容でも書き換えた内容でもないもの）。
        /// </summary>
        private List<string> FindFilesChangedAfterPatch(PatchState state)
        {
            var changed = new List<string>();
            foreach (GameFile target in fileSet.Targets)
            {
                PatchedFileRecord? record = state.FindFile(target.RelativePath);
                if (record == null)
                {
                    continue; // 記録のないファイルは、もともと元に戻す対象にしない
                }

                string? current = FileHash.OfFileIfExists(GamePath(target.RelativePath));
                if (current != null
                    && !string.Equals(current, target.Sha256, StringComparison.Ordinal)
                    && !string.Equals(current, record.PatchedSha256, StringComparison.Ordinal))
                {
                    changed.Add(target.RelativePath);
                }
            }

            return changed;
        }

        /// <summary>
        /// パッチが追加したファイル・バックアップ・状態ファイルと、強制終了などで残った書き込み途中の一時ファイルを削除する。
        /// 状態ファイルは最後に消す（途中で失敗しても、次回「元に戻す」をやり直せるようにする）。
        /// </summary>
        private void RemoveToolFiles()
        {
            // 削除するのは、このパッチが追加するファイルとして決まっているものだけ
            // （状態ファイルに書かれたパスは使わない。改ざんされていてもゲームのファイルを消さないため）
            foreach (string added in fileSet.AddedFiles)
            {
                SafeFile.DeleteIfExists(GamePath(added));
            }

            SafeFile.DeleteIfExists(GamePath(PatchLayout.RuntimeErrorLog));

            foreach (string relativePath in fileSet.Targets.Select(t => t.RelativePath).Concat(fileSet.AddedFiles))
            {
                SafeFile.DeleteIfExists(GamePath(relativePath) + PatchLayout.TemporarySuffix);
                SafeFile.DeleteIfExists(BackupPath(relativePath) + PatchLayout.TemporarySuffix);

                // 入れ替えの途中で強制終了されたときに Windows が残す一時ファイル（中身は入れ替える前の古い内容）。
                // 対象のファイルはこの時点でバックアップから元に戻してあり、もう使わない
                SafeFile.DeleteReplaceLeftovers(GamePath(relativePath));
                SafeFile.DeleteReplaceLeftovers(BackupPath(relativePath));
            }

            foreach (GameFile target in fileSet.Targets)
            {
                SafeFile.DeleteIfExists(BackupPath(target.RelativePath));
            }

            SafeFile.DeleteEmptyDirectoriesRecursively(GamePath(PatchLayout.BackupDirectory));
            SafeFile.DeleteIfExists(GamePath(PatchLayout.StateFile) + PatchLayout.TemporarySuffix);
            SafeFile.DeleteReplaceLeftovers(GamePath(PatchLayout.StateFile));
            SafeFile.DeleteIfExists(GamePath(PatchLayout.StateFile));
            SafeFile.DeleteDirectoryIfEmpty(GamePath(PatchLayout.DataDirectory));
        }

        /// <summary>日本語化に失敗したとき、変更を取り消して、利用者に伝える例外を作る。</summary>
        private PatchException RollBack(PatchState state, Exception failure, IProgress<string> progress)
        {
            try
            {
                PatchResult result = RestoreCore(state, progress);
                string message = "日本語化に失敗したため、変更を取り消して元の状態に戻しました。" + Environment.NewLine + "原因: " + Describe(failure);
                if (result.Warnings.Count > 0)
                {
                    message += Environment.NewLine + string.Join(Environment.NewLine, result.Warnings);
                }

                return new PatchException(message, failure);
            }
            catch (Exception rollbackFailure)
            {
                return new PatchException(
                    "日本語化に失敗し、変更の取り消しも完了できませんでした。" + Environment.NewLine +
                    "原因: " + Describe(failure) + Environment.NewLine +
                    "取り消し時のエラー: " + Describe(rollbackFailure) + Environment.NewLine + Environment.NewLine +
                    "原因を取り除いてから（ゲームを終了する、ディスクの空き容量を増やすなど）このツールを起動し直し、「元に戻す」を実行してください。",
                    new AggregateException(failure, rollbackFailure));
            }
        }

        /// <summary>
        /// 適用を始める（状態ファイルを「適用中」で書く）。ここで失敗した場合はゲームのファイルを一切変更していない。
        /// </summary>
        private void BeginApplying(PatchState state)
        {
            try
            {
                WriteState(state);
            }
            catch (Exception ex) when (IsFileSystemError(ex))
            {
                string message = "ゲームのフォルダーに書き込めないため、日本語化できませんでした（ゲームのファイルは変更していません）。" +
                    Environment.NewLine + "原因: " + Describe(ex);
                try
                {
                    SafeFile.DeleteIfExists(GamePath(PatchLayout.StateFile) + PatchLayout.TemporarySuffix);
                    SafeFile.DeleteIfExists(GamePath(PatchLayout.StateFile));
                    SafeFile.DeleteDirectoryIfEmpty(GamePath(PatchLayout.DataDirectory));
                }
                catch (Exception cleanupFailure) when (IsFileSystemError(cleanupFailure))
                {
                    message += Environment.NewLine + "作業用ファイル（" + PatchLayout.DataDirectory + " フォルダー）を削除できませんでした: " + Describe(cleanupFailure);
                }

                throw new PatchException(message, ex);
            }
        }

        /// <summary>生成されたファイルを検証し、書き換えるファイルの記録を作る。</summary>
        private List<PatchedFileRecord> CreateRecords(PatchOutput output, IReadOnlyDictionary<string, string> expectedHashes)
        {
            var records = new List<PatchedFileRecord>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PatchOutputFile file in output.Files)
            {
                if (!seen.Add(file.RelativePath))
                {
                    throw new PatchException("内部エラー: " + file.RelativePath + " が二重に作成されました。");
                }

                if (file.Content.Length == 0)
                {
                    throw new PatchException("内部エラー: " + file.RelativePath + " の内容が空です。");
                }

                GameFile? target = fileSet.FindTarget(file.RelativePath);
                if (target != null)
                {
                    records.Add(new PatchedFileRecord(target.RelativePath, target.Sha256, expectedHashes[file.RelativePath]));
                }
                else if (!fileSet.IsAddedFile(file.RelativePath))
                {
                    throw new PatchException("内部エラー: 書き換えの対象外のファイル " + file.RelativePath + " が作成されました。");
                }
            }

            return records;
        }

        /// <summary>元のファイルをバックアップし、バックアップの内容を確認する。</summary>
        private void BackUp(PatchedFileRecord record)
        {
            byte[] content = File.ReadAllBytes(GamePath(record.RelativePath));
            if (!string.Equals(FileHash.OfBytes(content), record.OriginalSha256, StringComparison.Ordinal))
            {
                throw new PatchException(record.RelativePath + " が確認の後に変更されました。");
            }

            string backupPath = BackupPath(record.RelativePath);
            SafeFile.WriteAtomically(backupPath, content, overwriteReadOnly: true);
            if (!string.Equals(FileHash.OfFile(backupPath), record.OriginalSha256, StringComparison.Ordinal))
            {
                throw new PatchException(record.RelativePath + " のバックアップを正しく作成できませんでした。");
            }
        }

        /// <summary>言語設定の変更内容を決める（まだ書き込まない）。</summary>
        private ConfigPlan PlanConfigLanguage(List<string> warnings)
        {
            if (configPath == null)
            {
                // 遊ぶ人の設定ファイルが分からない（別のアカウントで実行している）。このアカウントの設定ファイルを
                // 書き換えても遊ぶ人には効かないため触らず、言語を手動で選ぶよう伝える。変更していないので元に戻す記録もない
                warnings.Add(ManualLanguageHint(OtherAccountReason + "ゲームの言語設定を変更できませんでした。"));
                return new ConfigPlan(new ConfigChangeRecord(changed: false, fileExisted: false, originalLanguage: null), null);
            }

            bool exists = File.Exists(configPath);
            try
            {
                GameConfigDocument document = exists ? GameConfigDocument.Parse(File.ReadAllBytes(configPath)) : GameConfigDocument.Empty;
                string? original = document.Language;
                if (string.Equals(original, GameConfigDocument.JapaneseSlotLanguage, StringComparison.Ordinal))
                {
                    // もともと中国語スロットが選ばれている（＝日本語化すれば日本語で表示される）ので変更不要
                    return new ConfigPlan(new ConfigChangeRecord(changed: false, exists, original), null);
                }

                return new ConfigPlan(
                    new ConfigChangeRecord(changed: true, exists, original),
                    document.WithLanguage(GameConfigDocument.JapaneseSlotLanguage).ToBytes());
            }
            catch (Exception ex) when (IsFileSystemError(ex) || ex is PatchException)
            {
                warnings.Add(ManualLanguageHint("ゲームの設定ファイルを読み取れなかったため、言語設定を変更できませんでした（" + Describe(ex) + "）。"));
                return new ConfigPlan(new ConfigChangeRecord(changed: false, exists, null), null);
            }
        }

        /// <summary>決めた内容で言語設定を書き換える。</summary>
        private void ApplyConfigPlan(ConfigPlan plan, List<string> warnings)
        {
            if (plan.NewContent == null || configPath == null)
            {
                return;
            }

            try
            {
                // 設定ファイルが読み取り専用なら、利用者が意図して設定を固定している場合があるため外さない（警告にとどめる）
                SafeFile.WriteAtomically(configPath, plan.NewContent, overwriteReadOnly: false);
            }
            catch (Exception ex) when (IsFileSystemError(ex))
            {
                warnings.Add(ManualLanguageHint("ゲームの設定ファイルに書き込めなかったため、言語設定を変更できませんでした（" + Describe(ex) + "）。"));
            }
        }

        /// <summary>
        /// 言語設定を元に戻す。日本語化の後に利用者が言語を変えていれば、その設定を尊重して何もしない。
        /// </summary>
        private void RevertConfigLanguage(ConfigChangeRecord? record, List<string> warnings)
        {
            // 設定ファイルを扱えない場合（configPath が null）は、呼び出し元の RestoreCore が警告を出している
            if (record == null || !record.Changed || configPath == null)
            {
                return;
            }

            try
            {
                SafeFile.DeleteIfExists(configPath + PatchLayout.TemporarySuffix);
                if (!File.Exists(configPath))
                {
                    return;
                }

                GameConfigDocument document = GameConfigDocument.Parse(File.ReadAllBytes(configPath));
                if (!string.Equals(document.Language, GameConfigDocument.JapaneseSlotLanguage, StringComparison.Ordinal))
                {
                    return;
                }

                if (record.OriginalLanguage != null && record.OriginalLanguage.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                {
                    // 改行コードの崩れた設定ファイル（単独の CR が残る行）から読んだ値などは、行として書き戻せない。
                    // 例外で中断すると「元に戻す」を何度実行しても完了しないため、警告にとどめて先へ進む
                    warnings.Add("元の言語の設定値に改行文字が含まれているため、ゲームの言語設定を元に戻せませんでした。ゲームのオプションで言語を選び直してください。");
                    return;
                }

                GameConfigDocument restored = record.OriginalLanguage != null
                    ? document.WithLanguage(record.OriginalLanguage)
                    : document.WithoutLanguage();
                if (!record.FileExisted && restored.IsBlank)
                {
                    // 日本語化のときに作った設定ファイルで、言語の行しかなかったもの。
                    // 設定フォルダーもパッチが作った（ゲームを一度も起動していない）場合があるため、空になったら消す。
                    // フォルダーはゲームが設定を保存するときに作り直すので、元から空だった場合に消しても支障はない
                    File.Delete(configPath);
                    DeleteConfigDirectoryIfEmpty(warnings);
                }
                else
                {
                    SafeFile.WriteAtomically(configPath, restored.ToBytes(), overwriteReadOnly: false);
                }
            }
            catch (Exception ex) when (IsFileSystemError(ex) || ex is PatchException)
            {
                warnings.Add("ゲームの言語設定を元に戻せませんでした（" + Describe(ex) + "）。ゲームのオプションで言語を選び直してください。");
            }
        }

        /// <summary>
        /// ゲームの設定フォルダーが空なら削除する。
        /// この時点で言語設定はすでに元に戻っているため、削除できなくても処理は続け、その旨だけを警告で伝える。
        /// </summary>
        private void DeleteConfigDirectoryIfEmpty(List<string> warnings)
        {
            if (configPath == null)
            {
                return; // 設定ファイルを扱っていない
            }

            string? directory = Path.GetDirectoryName(configPath);
            if (directory == null)
            {
                return;
            }

            try
            {
                SafeFile.DeleteDirectoryIfEmpty(directory);
            }
            catch (Exception ex) when (IsFileSystemError(ex))
            {
                warnings.Add("日本語化のときに作ったゲームの設定フォルダーを削除できませんでした（" + Describe(ex) + "）。空のフォルダーなので、残っていてもゲームに影響はありません。");
            }
        }

        /// <summary>
        /// 状態ファイルが失われて言語設定の変更記録がないときに、言語が日本語の枠（中国語（簡体字））のままなら選び直すよう警告する。
        /// 元の言語が分からないため、設定ファイルは書き換えない（元に戻した後は、その枠は原文の中国語で表示される）。
        /// </summary>
        private void WarnIfLanguageIsJapaneseSlot(List<string> warnings)
        {
            const string Reason = "日本語化の記録が失われていたため、ゲームの言語設定は元に戻していません。";
            if (configPath == null)
            {
                return; // 設定ファイルを扱えない場合は、呼び出し元の RestoreCore が警告を出している
            }

            try
            {
                if (!File.Exists(configPath))
                {
                    return;
                }

                GameConfigDocument document = GameConfigDocument.Parse(File.ReadAllBytes(configPath));
                if (string.Equals(document.Language, GameConfigDocument.JapaneseSlotLanguage, StringComparison.Ordinal))
                {
                    warnings.Add(Reason + "言語が中国語（簡体字）になっています。日本語化する前に別の言語で遊んでいた場合は、ゲームのオプションの言語でその言語を選び直してください。");
                }
            }
            catch (Exception ex) when (IsFileSystemError(ex) || ex is PatchException)
            {
                warnings.Add(Reason + "設定ファイルも読み取れませんでした（" + Describe(ex) + "）。ゲームが中国語（簡体字）で表示される場合は、オプションの言語で元の言語を選び直してください。");
            }
        }

        /// <summary>言語を手動で選ぶ方法を添えた注意文を作る。</summary>
        private static string ManualLanguageHint(string reason)
        {
            return reason + "ゲームを起動したら、オプションの言語で「Chinese」（日本語化後は「日本語」と表示）を選んでください。";
        }

        /// <summary>ゲームが起動していれば、ファイルを書き換えられないため PatchException にする。</summary>
        private void EnsureGameNotRunning()
        {
            if (isGameRunning())
            {
                throw new PatchException("Rogue Legacy が起動しています。ゲームを終了してから、もう一度お試しください。");
            }
        }

        /// <summary>状態ファイルを書き込む（途中で失敗しても書きかけのファイルが残らないよう、一時ファイルを経由する）。</summary>
        private void WriteState(PatchState state)
        {
            SafeFile.WriteAtomically(GamePath(PatchLayout.StateFile), PatchStateSerializer.Serialize(state), overwriteReadOnly: true);
        }

        /// <summary>状態ファイルを読む。ない場合と、壊れていて読めない場合とを区別して返す（壊れていても例外にはしない）。</summary>
        private StateFileContent ReadStateFile()
        {
            string path = GamePath(PatchLayout.StateFile);
            if (!File.Exists(path))
            {
                return new StateFileContent(false, null, null);
            }

            try
            {
                return new StateFileContent(true, PatchStateSerializer.Deserialize(File.ReadAllBytes(path)), null);
            }
            catch (PatchException ex)
            {
                // 壊れた状態ファイルは「元に戻す」で後始末できるよう、読めなかった理由とともに返す
                return new StateFileContent(true, null, ex.Message);
            }
        }

        /// <summary>対象ファイルのバックアップがあり、元のファイルと同じ内容（大きさと SHA-256 が一致）かどうか。</summary>
        private bool HasValidBackup(GameFile target)
        {
            string path = BackupPath(target.RelativePath);
            return File.Exists(path) && IsOriginal(path, target);
        }

        /// <summary>ファイルが元のファイルと同じ内容（大きさと SHA-256 が一致）かどうか。</summary>
        private static bool IsOriginal(string path, GameFile target)
        {
            return new FileInfo(path).Length == target.Size
                && string.Equals(FileHash.OfFile(path), target.Sha256, StringComparison.Ordinal);
        }

        /// <summary>ファイル操作で起こりうる例外（入出力・権限）かどうか。警告にとどめて処理を続けるかの判定に使う。</summary>
        private static bool IsFileSystemError(Exception exception)
        {
            return exception is IOException || exception is UnauthorizedAccessException || exception is SecurityException;
        }

        /// <summary>ゲームフォルダーからの相対パスを絶対パスにする。</summary>
        private string GamePath(string relativePath)
        {
            return Path.Combine(gameDirectory, relativePath);
        }

        /// <summary>ファイルのバックアップの絶対パスを返す。</summary>
        private string BackupPath(string relativePath)
        {
            return Path.Combine(gameDirectory, PatchLayout.BackupDirectory, relativePath);
        }

        /// <summary>状態ファイルの読み取り結果。</summary>
        private sealed class StateFileContent
        {
            /// <summary>読み取り結果を指定して作る。</summary>
            public StateFileContent(bool exists, PatchState? state, string? error)
            {
                Exists = exists;
                State = state;
                Error = error;
            }

            /// <summary>状態ファイルが存在するか。</summary>
            public bool Exists { get; }

            /// <summary>読み取れた状態（読めなかった場合は null）。</summary>
            public PatchState? State { get; }

            /// <summary>読めなかった理由。</summary>
            public string? Error { get; }
        }

        /// <summary>言語設定の変更内容（記録と、書き込む内容）。</summary>
        private sealed class ConfigPlan
        {
            /// <summary>状態ファイルに残す記録と、書き込む内容を指定して作る。</summary>
            public ConfigPlan(ConfigChangeRecord record, byte[]? newContent)
            {
                Record = record;
                NewContent = newContent;
            }

            /// <summary>状態ファイルに残す記録。</summary>
            public ConfigChangeRecord Record { get; }

            /// <summary>書き込む内容（変更不要なら null）。</summary>
            public byte[]? NewContent { get; }
        }
    }
}
