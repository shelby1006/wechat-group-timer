using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Diagnostics;
using System.Drawing;

namespace GroupTimer
{
    internal sealed class LocalRobot : ITransport
    {
        internal int Calls;
        internal bool Failure;
        public byte[] Post(Uri url, byte[] data, CancellationToken token)
        {
            Calls++;
            if (Failure) throw new IOException("synthetic");
            return System.Text.Encoding.UTF8.GetBytes("{\"errcode\":0}");
        }
    }

    internal sealed partial class TimerForm
    {
        private int step;
        private readonly Stopwatch watch = Stopwatch.StartNew();

        private static void Require(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }

        private void Schedule(int route, int seconds)
        {
            mode.SelectedIndex = route;
            DateTime at = DateTime.Now.AddSeconds(seconds);
            startDate.Value = time.Value = at;
        }

        private void RunScenario(LocalRobot robot, string image)
        {
            var driver = new System.Windows.Forms.Timer { Interval = 100 };
            driver.Tick += delegate
            {
                try
                {
                    if (watch.Elapsed.TotalSeconds > 35) throw new Exception("Timeout at " + step + state.Text + note.Text);
                    Form dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(x => x.Text == "启动前核对");
                    switch (step)
                    {
                        case 0:
                            Require(mode.SelectedIndex == 0 && !stop.Enabled, "default reminder");
                            group.Text = "设计组 · 周会";
                            body.Text = "大家早上好！今天是{日期}，{星期}。\r\n请在 {时间} 前更新周报，谢谢。";
                            recurrence.SelectedIndex = 2;
                            Require(DayMask() == 31 && !preview.Text.Contains("{日期}"), "weekday preview");
                            Schedule(1, 600);
                            break;
                        case 1:
                            if (image != null)
                            {
                                using (var bmp = new Bitmap(Width, Height))
                                {
                                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(Location, Point.Empty, Size);
                                    bmp.Save(image);
                                }
                            }
                            demo.PerformClick();
                            Require(isDemo && !dates.Enabled && !launch.Enabled, "demo locks controls");
                            break;
                        case 2:
                            if (active != null) return;
                            Require(state.Text == "试跑完成" && robot.Calls == 0 && !Directory.Exists(files.Folder), "demo has no side effects");
                            Schedule(1, 30);
                            step++; BeginInvoke(new Action(launch.PerformClick)); return;
                        case 3:
                            if (dialog == null) return;
                            var ok = dialog.Controls.OfType<Button>().Single(x => x.DialogResult == DialogResult.OK);
                            Require(!ok.Enabled, "confirmation required");
                            step++; dialog.Close(); return;
                        case 4:
                            if (dialogOpen) return;
                            Require(active == null && robot.Calls == 0, "cancel prevents scheduling");
                            recurrence.SelectedIndex = 0;
                            Schedule(1, 4);
                            step++; BeginInvoke(new Action(launch.PerformClick)); return;
                        case 5:
                        case 7:
                            if (dialog == null) return;
                            var input = dialog.Controls.OfType<TextBox>().Single(x => !x.ReadOnly);
                            var accept = dialog.Controls.OfType<CheckBox>().Single();
                            var submit = dialog.Controls.OfType<Button>().Single(x => x.DialogResult == DialogResult.OK);
                            input.Text = "https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=demo_test_only_123456";
                            accept.Checked = true;
                            input.Text += "x";
                            Require(!submit.Enabled && input.UseSystemPasswordChar, "editing a masked address resets consent");
                            accept.Checked = true;
                            step++; submit.PerformClick(); return;
                        case 6:
                            if (dialogOpen || active != null || pending != null) return;
                            Require(robot.Calls == 1 && state.Text == "接口已接受" && bound == null, "one submission and binding released");
                            robot.Failure = true;
                            recurrence.SelectedIndex = 1;
                            Schedule(1, 4);
                            step++; BeginInvoke(new Action(launch.PerformClick)); return;
                        case 8:
                            if (dialogOpen || active != null || pending != null) return;
                            Require(robot.Calls == 2 && state.Text == "已停止，请核对", "unknown response stops daily schedule");
                            Schedule(0, 3);
                            launch.PerformClick(); break;
                        case 9:
                            var reminder = Application.OpenForms.Cast<Form>().FirstOrDefault(x => x.Text == "群聊消息提醒");
                            if (reminder == null) return;
                            reminder.Close();
                            Require(robot.Calls == 2, "reminder does not send");
                            stop.PerformClick();
                            Require(active == null && launch.Enabled, "stop releases editor");
                            driver.Stop(); Close(); return;
                    }
                    step++;
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); Environment.Exit(1); }
            };
            driver.Start();
        }
        [STAThread]
        public static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            var robot = new LocalRobot();
            string folder = Path.Combine(Path.GetTempPath(), "TimerTest-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var form = new TimerForm(new Files(folder), robot))
                {
                    form.Shown += delegate { form.RunScenario(robot, args.Length > 0 ? args[0] : null); };
                    Application.Run(form);
                }
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }
    }
}
