// GitHub Releases 무인 자동 업데이트 설정 창.
//
// 관리자 권한으로 열린 설정 창에서만 저장된다.
// 실제 다운로드·SHA-256 검증·무인 설치는 SYSTEM 서비스(Agent)가 접속자 0명일 때 수행한다.
using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace WorkBridge
{
    internal sealed class UpdateForm : Form
    {
        private readonly CheckBox chkEnabled;
        private readonly TextBox txtRepo;
        private readonly Label lblStatus;
        private readonly Button btnProbe, btnSave, btnClose;

        internal UpdateForm()
        {
            Text = "GitHub 자동 업데이트 설정";
            ClientSize = new Size(460, 290);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            AutoScroll = true;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(15, 23, 42);
            ForeColor = Color.FromArgb(226, 232, 240);

            Font fB = new Font("맑은 고딕", 9.5f, FontStyle.Bold);
            Font fN = new Font("맑은 고딕", 9f);
            Font fS = new Font("맑은 고딕", 8.2f);

            Controls.Add(new Label
            {
                Text = "현재 버전: v" + MainForm.Version + "  (무인 자동 업데이트 · 접속자 없을 때 적용)",
                Font = fB,
                ForeColor = Color.FromArgb(34, 211, 238),
                Location = new Point(18, 16),
                Size = new Size(424, 22)
            });

            chkEnabled = new CheckBox
            {
                Text = "GitHub Releases 무인 자동 업데이트 켜기",
                Checked = Config.Get(AutoUpdater.EnabledKey) == "1",
                Font = fN,
                ForeColor = Color.FromArgb(226, 232, 240),
                Location = new Point(18, 48),
                Size = new Size(420, 24),
                FlatStyle = FlatStyle.Flat
            };
            Controls.Add(chkEnabled);

            Controls.Add(new Label
            {
                Text = "GitHub 공개 저장소 (owner/repo)",
                Font = fS,
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(18, 82),
                AutoSize = true
            });

            txtRepo = new TextBox
            {
                Text = AutoUpdater.ConfiguredRepo,
                Font = new Font("Consolas", 9.5f),
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Location = new Point(18, 102),
                Size = new Size(300, 24)
            };
            Controls.Add(txtRepo);

            btnProbe = new Button
            {
                Text = "릴리즈 확인",
                Font = fS,
                BackColor = Color.FromArgb(51, 65, 85),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Location = new Point(326, 101),
                Size = new Size(116, 26),
                Cursor = Cursors.Hand
            };
            btnProbe.FlatAppearance.BorderSize = 0;
            btnProbe.Click += delegate { ProbeAsync(); };
            Controls.Add(btnProbe);

            Controls.Add(new Label
            {
                Text = "릴리즈에는 WorkBridge_Setup.exe와 SHA256SUMS.txt(또는 WorkBridge.build.json)가\n함께 올라가 있어야 하며, SHA-256 해시가 일치할 때만 무인 설치를 진행합니다.",
                Font = fS,
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(18, 136),
                Size = new Size(424, 34)
            });

            string last = AutoUpdater.LastStatus;
            lblStatus = new Label
            {
                Text = string.IsNullOrEmpty(last) ? "상태: 아직 확인 기록이 없습니다." : "최근 기록: " + last,
                Font = fS,
                ForeColor = Color.FromArgb(203, 213, 225),
                BackColor = Color.FromArgb(30, 41, 59),
                Location = new Point(18, 180),
                Size = new Size(424, 48),
                Padding = new Padding(8, 6, 8, 6)
            };
            Controls.Add(lblStatus);

            btnSave = new Button
            {
                Text = "저장",
                Font = fN,
                BackColor = Color.FromArgb(20, 130, 120),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Location = new Point(256, 244),
                Size = new Size(90, 30),
                Cursor = Cursors.Hand
            };
            btnSave.FlatAppearance.BorderSize = 0;
            btnSave.Click += delegate { SaveAndClose(); };
            Controls.Add(btnSave);

            btnClose = new Button
            {
                Text = "닫기",
                Font = fN,
                BackColor = Color.FromArgb(51, 65, 85),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Location = new Point(352, 244),
                Size = new Size(90, 30),
                Cursor = Cursors.Hand
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(btnClose);
        }

        private void ProbeAsync()
        {
            string repo = txtRepo.Text.Trim();
            if (!AutoUpdater.IsValidRepo(repo))
            {
                lblStatus.ForeColor = Color.FromArgb(248, 113, 113);
                lblStatus.Text = "저장소 형식을 확인하세요 (예: ontech/WorkBridge).";
                return;
            }
            btnProbe.Enabled = false;
            lblStatus.ForeColor = Color.FromArgb(203, 213, 225);
            lblStatus.Text = "GitHub 최신 릴리즈와 SHA-256 체크섬을 확인하는 중...";
            ThreadPool.QueueUserWorkItem(delegate
            {
                UpdateCheckResult res = AutoUpdater.ProbeRelease(repo);
                try
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke((Action)delegate
                        {
                            btnProbe.Enabled = true;
                            lblStatus.ForeColor = res.Outcome == UpdateCheckOutcome.Failed
                                ? Color.FromArgb(248, 113, 113)
                                : Color.FromArgb(52, 211, 153);
                            lblStatus.Text = res.Message;
                        });
                    }
                }
                catch { }
            });
        }

        private void SaveAndClose()
        {
            string repo = txtRepo.Text.Trim();
            if (chkEnabled.Checked && !AutoUpdater.IsValidRepo(repo))
            {
                MessageBox.Show(this, "자동 업데이트를 켜려면 올바른 GitHub 저장소(owner/repo)를 입력하세요.",
                    "WorkBridge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!string.IsNullOrEmpty(repo) && !AutoUpdater.IsValidRepo(repo))
            {
                MessageBox.Show(this, "저장소 이름은 owner/repo 형식이어야 합니다.",
                    "WorkBridge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            Config.SetMany(new System.Collections.Generic.Dictionary<string, string>
            {
                { AutoUpdater.EnabledKey, chkEnabled.Checked ? "1" : "0" },
                { AutoUpdater.RepoKey, repo }
            });
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
