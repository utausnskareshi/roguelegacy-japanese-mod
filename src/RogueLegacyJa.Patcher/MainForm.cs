using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using RogueLegacyJa.Core;
using RogueLegacyJa.Core.Install;
using RogueLegacyJa.Core.Patching;

namespace RogueLegacyJa.Patcher
{
    /// <summary>
    /// パッチツールのメイン画面。
    ///
    /// ゲームフォルダーの状態を確認し、日本語化されていなければ「日本語化する」、
    /// 日本語化されていれば「元に戻す」としてボタンを表示する。
    /// 時間のかかる処理（状態の確認・適用・復元）は別スレッドで行い、その間は画面を閉じられないようにする。
    /// </summary>
    internal sealed class MainForm : Form
    {
        private const string ApplyButtonText = "日本語化する";
        private const string RestoreButtonText = "元に戻す";

        private readonly IReadOnlyList<GameInstallation> installations;
        private readonly PatchPayload payload;
        private readonly string toolVersion;

        /// <summary>
        /// ゲームの言語設定（%APPDATA% の GameConfig.ini）を変更してよいか。
        /// ゲームを遊ぶ人とは別のアカウントとして実行している場合は false（その人の設定ではないため触れない）。
        /// </summary>
        private readonly bool canChangeLanguageSetting;

        private readonly ComboBox folderComboBox;
        private readonly Label statusLabel;
        private readonly TextBox detailsTextBox;
        private readonly Label progressLabel;
        private readonly ProgressBar progressBar;
        private readonly Button actionButton;

        /// <summary>最後に確認した状態（確認できなかった場合は null）。</summary>
        private InstallationStatus? currentStatus;

        /// <summary>処理中かどうか。</summary>
        private bool busy;

        /// <summary>画面を作成する。</summary>
        /// <param name="installations">見つかったインストール（1 件以上）。</param>
        /// <param name="payload">同梱の素材。</param>
        /// <param name="toolVersion">パッチツールのバージョン。</param>
        /// <param name="canChangeLanguageSetting">ゲームの言語設定を変更してよいか（別のアカウントとして実行している場合は false）。</param>
        public MainForm(IReadOnlyList<GameInstallation> installations, PatchPayload payload, string toolVersion, bool canChangeLanguageSetting)
        {
            if (installations == null || installations.Count == 0)
            {
                throw new ArgumentException("インストールを 1 件以上指定してください。", nameof(installations));
            }

            this.installations = installations;
            this.payload = payload ?? throw new ArgumentNullException(nameof(payload));
            this.toolVersion = toolVersion ?? throw new ArgumentNullException(nameof(toolVersion));
            this.canChangeLanguageSetting = canChangeLanguageSetting;

            Text = Program.ApplicationTitle;
            Font = SystemFonts.MessageBoxFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Font;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            float scale = DeviceDpi / 96f;
            int contentWidth = (int)(520 * scale);

            var layout = new TableLayoutPanel
            {
                ColumnCount = 1,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding((int)(16 * scale)),
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, contentWidth));

            var titleLabel = CreateLabel(Program.ApplicationTitle, contentWidth);
            titleLabel.Font = new Font(Font.FontFamily, Font.Size * 1.5f, FontStyle.Bold);
            layout.Controls.Add(titleLabel);

            layout.Controls.Add(CreateLabel(
                "Epic Games 版 Rogue Legacy の画面の文字を日本語で表示できるようにします。" +
                "「元に戻す」で、いつでも日本語化する前の状態に戻せます。",
                contentWidth));

            var folderLabel = CreateLabel("ゲームのフォルダー:", contentWidth);
            folderLabel.Margin = new Padding(3, (int)(12 * scale), 3, 3); // 説明文と詰まって見えないよう間を空ける
            layout.Controls.Add(folderLabel);
            folderComboBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = contentWidth,
                Enabled = installations.Count > 1, // 1 件だけなら選ぶ必要がないので表示のみ
            };
            folderComboBox.Items.AddRange(installations.Select(i => (object)new InstallationItem(i)).ToArray());
            folderComboBox.SelectedIndex = 0;
            folderComboBox.SelectedIndexChanged += async (sender, e) => await RefreshStatusAsync();
            layout.Controls.Add(folderComboBox);

            statusLabel = CreateLabel(string.Empty, contentWidth);
            statusLabel.Font = new Font(Font.FontFamily, Font.Size * 1.2f, FontStyle.Bold);
            statusLabel.Margin = new Padding(3, (int)(12 * scale), 3, 3);
            layout.Controls.Add(statusLabel);

            detailsTextBox = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Width = contentWidth,
                Height = (int)(110 * scale),
                Visible = false,
                TabStop = false,
            };
            layout.Controls.Add(detailsTextBox);

            progressLabel = CreateLabel(string.Empty, contentWidth);
            progressLabel.Margin = new Padding(3, (int)(8 * scale), 3, 3);
            layout.Controls.Add(progressLabel);

            progressBar = new ProgressBar
            {
                Style = ProgressBarStyle.Marquee,
                MarqueeAnimationSpeed = 30,
                Width = contentWidth,
                Height = (int)(16 * scale),
                Visible = false,
            };
            layout.Controls.Add(progressBar);

            actionButton = new Button
            {
                Text = ApplyButtonText,
                Width = (int)(200 * scale),
                Height = (int)(40 * scale),
                Anchor = AnchorStyles.None,
                Margin = new Padding(3, (int)(12 * scale), 3, (int)(12 * scale)),
                Enabled = false,
            };
            actionButton.Font = new Font(Font.FontFamily, Font.Size * 1.2f, FontStyle.Bold);
            actionButton.Click += OnActionButtonClick;
            layout.Controls.Add(actionButton);

            var footerLabel = CreateLabel(
                "非公式の日本語化パッチです（Cellar Door Games とは関係ありません）。  バージョン " + toolVersion,
                contentWidth);
            footerLabel.ForeColor = SystemColors.GrayText;
            layout.Controls.Add(footerLabel);

            Controls.Add(layout);
            // Enter キーでの誤操作を避けるため、AcceptButton は設定しない（ボタンはクリックかスペースキーで押す）
            Shown += async (sender, e) => await RefreshStatusAsync();
        }

        /// <inheritdoc />
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 書き換えの途中で終了すると中途半端な状態になるため、処理中は閉じさせない
            if (busy && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                MessageBox.Show(this, "処理が終わるまでお待ちください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }

            base.OnFormClosing(e);
        }

        private string SelectedDirectory => ((InstallationItem)folderComboBox.SelectedItem).Installation.Directory;

        /// <summary>
        /// 選んでいるゲームフォルダーを対象にした、日本語化・元に戻す処理を作る。
        /// 言語設定を変更してはいけない場合は設定ファイルを渡さない（処理側で、言語を手で選ぶよう案内する）。
        /// </summary>
        private PatchEngine CreateEngine()
        {
            return new PatchEngine(
                SelectedDirectory,
                canChangeLanguageSetting ? GameConfigDocument.GetDefaultPath() : null,
                GameFileSet.EpicVersion141e,
                toolVersion,
                GameProcess.IsRunning);
        }

        /// <summary>ゲームフォルダーの状態を確認して、表示とボタンを更新する。</summary>
        private async Task RefreshStatusAsync()
        {
            if (busy)
            {
                return;
            }

            SetBusy(true, "ゲームのファイルを確認しています…");
            try
            {
                PatchEngine engine = CreateEngine();
                InspectionResult result = await Task.Run(() => engine.Inspect());
                ShowInspection(result);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                currentStatus = null;
                statusLabel.Text = "ゲームのファイルを確認できませんでした。";
                SetDetails(new[] { PatchEngineMessage(ex) });
            }
            finally
            {
                SetBusy(false, string.Empty);
            }
        }

        /// <summary>確認結果を画面に反映する。</summary>
        private void ShowInspection(InspectionResult result)
        {
            currentStatus = result.Status;
            switch (result.Status)
            {
                case InstallationStatus.NotPatched:
                    statusLabel.Text = "日本語化されていません。";
                    SetDetails(Array.Empty<string>());
                    break;
                case InstallationStatus.Patched:
                    statusLabel.Text = "日本語化されています。";
                    SetDetails(Array.Empty<string>());
                    break;
                case InstallationStatus.NeedsRestore:
                    statusLabel.Text = "日本語化の状態に問題があります。「元に戻す」を実行してください。";
                    SetDetails(result.Details);
                    break;
                default:
                    statusLabel.Text = "このゲームには日本語化を適用できません。";
                    SetDetails(result.Details);
                    break;
            }
        }

        /// <summary>「日本語化する」「元に戻す」ボタンが押されたとき。</summary>
        private async void OnActionButtonClick(object? sender, EventArgs e)
        {
            if (busy || currentStatus == null || currentStatus == InstallationStatus.Unsupported)
            {
                return;
            }

            bool restore = currentStatus == InstallationStatus.Patched || currentStatus == InstallationStatus.NeedsRestore;
            string directory = SelectedDirectory;
            if (!EnsureWritable(directory))
            {
                return;
            }

            var progress = new Progress<string>(message => progressLabel.Text = message);
            SetBusy(true, restore ? "元に戻しています…" : "日本語化しています…");
            try
            {
                PatchEngine engine = CreateEngine();
                PatchResult result = restore
                    ? await Task.Run(() => engine.Restore(progress))
                    : await Task.Run(() => engine.Apply(new PatchOutputBuilder(payload), progress));
                ShowCompletion(restore, result);
            }
            catch (Exception ex)
            {
                // 失敗の内容はすべて利用者に伝える（想定外の例外は調査用に詳細も表示する）
                MessageBox.Show(this, DescribeFailure(ex), Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false, string.Empty);
            }

            await RefreshStatusAsync();
        }

        /// <summary>
        /// ゲームフォルダーに書き込めるか確かめる。書き込めなければ管理者として起動し直すかを尋ねる。
        /// </summary>
        /// <returns>このまま処理を続けてよければ true。</returns>
        private bool EnsureWritable(string directory)
        {
            bool writable;
            try
            {
                writable = Elevation.CanWrite(directory);
            }
            catch (IOException ex)
            {
                MessageBox.Show(this, "ゲームのフォルダーに書き込めるか確認できませんでした。" + Environment.NewLine + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            if (writable)
            {
                return true;
            }

            if (Elevation.IsElevated())
            {
                MessageBox.Show(this, "管理者として実行していますが、ゲームのフォルダーに書き込めません。" + Environment.NewLine + directory, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            DialogResult answer = MessageBox.Show(
                this,
                "ゲームのフォルダーに書き込むには管理者の権限が必要です。" + Environment.NewLine + directory + Environment.NewLine + Environment.NewLine +
                "パッチツールを管理者として起動し直しますか？",
                Text,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (answer != DialogResult.Yes)
            {
                return false;
            }

            try
            {
                // Application.ExecutablePath は実行ファイルの場所を URI から求めるため、フォルダー名に %41 のような
                // 文字の並びがあると別の文字に読み替えてしまう。読み込んだファイルそのものの場所を使う
                if (Elevation.TryRestartElevated(typeof(MainForm).Assembly.Location, directory))
                {
                    Close();
                }
            }
            catch (Win32Exception ex)
            {
                MessageBox.Show(this, "管理者として起動し直せませんでした。" + Environment.NewLine + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            return false;
        }

        /// <summary>完了したことを伝える。</summary>
        private void ShowCompletion(bool restore, PatchResult result)
        {
            string message = restore
                ? "日本語化する前の状態に戻しました。"
                : "日本語化が完了しました。" + Environment.NewLine + Environment.NewLine +
                  "ゲームを起動すると日本語で表示されます。" + Environment.NewLine +
                  "（ゲームのオプションで言語を切り替えた場合は、言語の一覧で「日本語」を選んでください。" +
                  "英語などで表示しているときは「Chinese」と表示されています）";
            if (result.Warnings.Count > 0)
            {
                message += Environment.NewLine + Environment.NewLine + "注意:" + Environment.NewLine + string.Join(Environment.NewLine, result.Warnings);
            }

            MessageBox.Show(this, message, Text, MessageBoxButtons.OK, result.Warnings.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        /// <summary>失敗の内容を説明する文を作る。</summary>
        private static string DescribeFailure(Exception exception)
        {
            if (exception is PatchException)
            {
                // 想定外の例外が原因に含まれていれば、調査用に詳細を添える
                Exception? unexpected = FindUnexpectedCause(exception.InnerException);
                return unexpected == null
                    ? exception.Message
                    : exception.Message + Environment.NewLine + Environment.NewLine + "詳細:" + Environment.NewLine + unexpected;
            }

            if (exception is IOException || exception is UnauthorizedAccessException)
            {
                return PatchEngineMessage(exception);
            }

            return "予期しないエラーが発生しました。" + Environment.NewLine + Environment.NewLine + exception;
        }

        /// <summary>原因の例外のうち、ファイル操作の失敗など想定内のもの以外を探す。</summary>
        private static Exception? FindUnexpectedCause(Exception? exception)
        {
            switch (exception)
            {
                case null:
                    return null;
                case AggregateException aggregate:
                    return aggregate.InnerExceptions.Select(FindUnexpectedCause).FirstOrDefault(e => e != null);
                case PatchException patch:
                    return FindUnexpectedCause(patch.InnerException);
                case IOException _:
                case UnauthorizedAccessException _:
                    return null;
                default:
                    return exception;
            }
        }

        /// <summary>ファイルの入出力や権限の例外を、画面に表示する説明にする。</summary>
        private static string PatchEngineMessage(Exception exception)
        {
            return exception is UnauthorizedAccessException
                ? "ファイルにアクセスする権限がありません。" + Environment.NewLine + exception.Message
                : exception.Message;
        }

        /// <summary>処理中の表示に切り替える（または戻す）。</summary>
        private void SetBusy(bool value, string progressMessage)
        {
            busy = value;
            progressLabel.Text = progressMessage;
            progressBar.Visible = value;
            folderComboBox.Enabled = !value && installations.Count > 1;
            UseWaitCursor = value;
            UpdateActionButton();
        }

        /// <summary>状態に応じてボタンの文言と押せるかどうかを決める。</summary>
        private void UpdateActionButton()
        {
            bool restore = currentStatus == InstallationStatus.Patched || currentStatus == InstallationStatus.NeedsRestore;
            actionButton.Text = restore ? RestoreButtonText : ApplyButtonText;
            actionButton.Enabled = !busy && currentStatus != null && currentStatus != InstallationStatus.Unsupported;
        }

        /// <summary>詳細欄に行を表示する（行がなければ欄を隠す）。</summary>
        private void SetDetails(IReadOnlyList<string> lines)
        {
            detailsTextBox.Text = string.Join(Environment.NewLine, lines);
            detailsTextBox.Visible = lines.Count > 0;
        }

        /// <summary>指定した幅で折り返すラベルを作る。</summary>
        private static Label CreateLabel(string text, int width)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                MaximumSize = new Size(width, 0), // 幅を超える文は折り返す
            };
        }

        /// <summary>フォルダーの選択肢（表示はフォルダーのパス）。</summary>
        private sealed class InstallationItem
        {
            /// <summary>インストール先を指定して作る。</summary>
            public InstallationItem(GameInstallation installation)
            {
                Installation = installation;
            }

            /// <summary>インストール先。</summary>
            public GameInstallation Installation { get; }

            /// <summary>一覧に表示する文字列（ゲームフォルダーのパス）。</summary>
            public override string ToString()
            {
                return Installation.Directory;
            }
        }
    }
}
