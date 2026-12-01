using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace WorkBridge
{
    internal static class UiScaleTest
    {
        private static int passed;

        private static void Check(bool cond, string label)
        {
            if (!cond) throw new Exception("FAIL: " + label);
            passed++;
            Console.WriteLine("PASS " + label);
        }

        private static Form CreateSampleMainLikeForm(out GroupBox grp, out TextBox txt, out Button btnRight, out ListBox lst, out Label lblBottom)
        {
            Form f = new Form
            {
                Text = "Sample",
                ClientSize = new Size(560, 804),
                FormBorderStyle = FormBorderStyle.FixedSingle,
                MaximizeBox = false,
                StartPosition = FormStartPosition.Manual,
                Opacity = 0,
                ShowInTaskbar = false
            };
            Font fN = new Font("맑은 고딕", 9f);
            Font fS = new Font("맑은 고딕", 8f);

            txt = new TextBox { Location = new Point(70, 71), Size = new Size(330, 24), Font = fN, Text = "http://192.168.0.10:5900" };
            btnRight = new Button { Location = new Point(406, 70), Size = new Size(62, 28), Font = fS, Text = "복사" };
            f.Controls.Add(txt);
            f.Controls.Add(btnRight);

            grp = new GroupBox { Location = new Point(16, 164), Size = new Size(524, 156), Font = fN, Text = "설정" };
            grp.Controls.Add(new Label { Location = new Point(14, 28), Text = "포트", Font = fS, AutoSize = true });
            grp.Controls.Add(new NumericUpDown { Location = new Point(70, 25), Size = new Size(80, 24), Font = fN, Minimum = 1, Maximum = 65535, Value = 5900 });
            grp.Controls.Add(new Button { Location = new Point(356, 22), Size = new Size(70, 28), Font = fN, Text = "적용" });
            grp.Controls.Add(new Button { Location = new Point(436, 22), Size = new Size(70, 28), Font = fN, Text = "중지" });
            f.Controls.Add(grp);

            lst = new ListBox { Location = new Point(16, 640), Size = new Size(524, 120), Font = new Font("Consolas", 8.5f) };
            f.Controls.Add(lst);

            lblBottom = new Label { Location = new Point(16, 773), Size = new Size(358, 20), Font = fS, Text = "화면 정보" };
            f.Controls.Add(lblBottom);
            return f;
        }

        [STAThread]
        public static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            GroupBox grp; TextBox txt; Button btnRight; ListBox lst; Label lblBottom;
            using (Form f = CreateSampleMainLikeForm(out grp, out txt, out btnRight, out lst, out lblBottom))
            {
                UiScaler scaler = UiScaler.Attach(f);
                scaler.MarkStretchX(txt, grp, lst, lblBottom);
                scaler.MarkAnchorRight(btnRight);
                scaler.MarkStretchY(lst);
                scaler.MarkAnchorBottom(lblBottom);

                f.Show();
                Application.DoEvents();

                Check(f.FormBorderStyle == FormBorderStyle.Sizable && f.MaximizeBox && f.AutoScroll,
                    "UiScaler enables Sizable, MaximizeBox, and AutoScroll");

                // 4K / High-DPI / Windows 접근성 글자크기 매트릭스 검증
                object[][] matrix = new object[][] {
                    new object[] { 96,  1.00f, 1.00f, new Rectangle(0, 0, 1920, 1040), "FHD 100%" },
                    new object[] { 144, 1.00f, 1.00f, new Rectangle(0, 0, 3840, 2100), "4K 150%" },
                    new object[] { 192, 1.00f, 1.00f, new Rectangle(0, 0, 3840, 2100), "4K 200%" },
                    new object[] { 192, 1.50f, 1.00f, new Rectangle(0, 0, 3840, 2100), "4K 200% + Text 150%" },
                    new object[] { 240, 1.25f, 1.00f, new Rectangle(0, 0, 3840, 2100), "4K 250% + Text 125%" },
                    new object[] { 192, 1.00f, 1.30f, new Rectangle(0, 0, 3840, 2100), "4K 200% + Zoom 130%" },
                    new object[] { 288, 2.00f, 1.00f, new Rectangle(0, 0, 1920, 1040), "Extreme 300% + Text 200% on FHD" }
                };

                foreach (object[] row in matrix)
                {
                    int dpi = (int)row[0];
                    float textScale = (float)row[1];
                    float zoom = (float)row[2];
                    Rectangle work = (Rectangle)row[3];
                    string name = (string)row[4];

                    scaler.SetDisplayMetrics(dpi, textScale, zoom, work);
                    Application.DoEvents();

                    Check(f.Width <= work.Width && f.Height <= work.Height,
                        name + ": window fits inside working area (" + f.Width + "x" + f.Height + ")");
                    Check(txt.Right < btnRight.Left,
                        name + ": address box does not overlap copy button (" + txt.Right + " < " + btnRight.Left + ")");
                    Check(btnRight.Height >= btnRight.Font.Height,
                        name + ": button height fits scaled font (" + btnRight.Height + " >= " + btnRight.Font.Height + ")");
                    Check(lst.Bottom < lblBottom.Top,
                        name + ": log box stays above bottom display bar");
                    Check(f.AutoScrollMinSize.Width >= grp.Right && f.AutoScrollMinSize.Height >= lblBottom.Bottom,
                        name + ": AutoScrollMinSize covers all content");
                }

                // 창 크기 수동 확대 시 가로/세로 확장 및 우측/하단 앵커 동작 확인
                // (실제 테스트 PC 모니터 해상도 상한에 걸리지 않도록 96 DPI 기본 창 크기에서 확대 검증)
                scaler.SetDisplayMetrics(96, 1.0f, 1.0f, new Rectangle(0, 0, 1920, 1040));
                Application.DoEvents();
                int beforeTxtW = txt.Width;
                int beforeBtnL = btnRight.Left;
                int beforeLstH = lst.Height;
                int beforeLblY = lblBottom.Top;

                f.Size = new Size(f.Width + 200, f.Height + 120);
                Application.DoEvents();

                Check(txt.Width > beforeTxtW + 160, "manual resize stretches horizontal inputs");
                Check(btnRight.Left > beforeBtnL + 160, "manual resize anchors right-aligned buttons");
                Check(lst.Height > beforeLstH + 80, "manual resize stretches log viewer vertically");
                Check(lblBottom.Top > beforeLblY + 80, "manual resize keeps display bar anchored to bottom");

                scaler.SetDisplayMetrics(192, 1.25f, 1.0f, new Rectangle(0, 0, 3840, 2100));
                string summary = scaler.FormatDisplaySummary();
                Check(summary.Contains("DPI 200%") && summary.Contains("글자 125%"),
                    "display summary reports resolution, DPI%, and text scale%: " + summary);
            }

            // ListView 컬럼 너비 스케일링 및 다중 창(자식 대화상자) 4K 200% + 글자 150% 검증
            using (Form child = new Form { Text = "Dialog", ClientSize = new Size(520, 360), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, Opacity = 0, ShowInTaskbar = false })
            {
                ListView lv = new ListView { View = View.Details, Location = new Point(14, 14), Size = new Size(490, 260), Font = new Font("맑은 고딕", 9f) };
                lv.Columns.Add("이름", 140);
                lv.Columns.Add("주소", 220);
                lv.Columns.Add("상태", 110);
                child.Controls.Add(lv);
                Button ok = new Button { Text = "확인", Location = new Point(414, 300), Size = new Size(90, 30), Font = new Font("맑은 고딕", 9f) };
                child.Controls.Add(ok);

                UiScaler cs = UiScaler.Attach(child);
                child.Show();
                Application.DoEvents();
                cs.SetDisplayMetrics(192, 1.5f, 1.0f, new Rectangle(0, 0, 3840, 2100));
                Application.DoEvents();

                Check(child.FormBorderStyle == FormBorderStyle.Sizable && child.MaximizeBox && child.AutoScroll,
                    "Child dialog upgraded to Sizable + MaximizeBox + AutoScroll");
                Check(lv.Columns[0].Width == 420 && lv.Columns[1].Width == 660,
                    "ListView columns scale proportionally at 4K 200% + Text 150% (" + lv.Columns[0].Width + ", " + lv.Columns[1].Width + ")");
                Check(ok.Height >= ok.Font.Height && ok.Top > lv.Bottom,
                    "Dialog button does not clip or overlap ListView");
            }

            Console.WriteLine("ALL " + passed + " 4K / HIGH-DPI UI SCALE CHECKS PASSED");
            return 0;
        }
    }
}
