namespace GroupTimer
{
    using System;
    using System.Drawing;
    using System.Threading;
    using System.Windows.Forms;

    internal sealed partial class TimerForm
    {
        private static Form Popup(string title, int height)
        {
            Form f = new Form();
            f.Text = title;
            f.AutoScaleDimensions = new SizeF(96, 96);
            f.AutoScaleMode = AutoScaleMode.Dpi;
            f.ClientSize = new Size(548, height);
            f.Font = Face(10, false);
            f.BackColor = Color.White;
            f.StartPosition = FormStartPosition.CenterParent;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MaximizeBox = false;
            f.MinimizeBox = false;
            f.AutoScroll = true;
            f.Shown += delegate
            {
                Rectangle area = Screen.FromControl(f).WorkingArea;
                if (f.Width > area.Width || f.Height > area.Height)
                {
                    f.AutoScrollMinSize = f.ClientSize;
                    f.Size = new Size(Math.Min(area.Width, f.Width + 20), Math.Min(area.Height, f.Height + 20));
                    f.Location = new Point(area.Left + (area.Width - f.Width) / 2, area.Top + (area.Height - f.Height) / 2);
                }
            };
            return f;
        }

        private static void Details(Form f, Plan job, DateTime slot, bool confirm)
        {
            Caption(f, confirm ? "核对定时发送计划" : "到了提醒时间", 22, 12, 500, 38, 16, Ink, true);
            Caption(f, "备注", 24, 56, 62, 26, 10, Muted, false);
            TextBox to = Box(f, 88, 55, 436, 45, true);
            to.ReadOnly = true;
            to.BorderStyle = BorderStyle.None;
            to.BackColor = Color.White;
            to.Text = job.Group;
            to.TabStop = false;
            Caption(f, "时间", 24, 106, 62, 28, 10, Muted, false);
            Caption(f, Plan.Stamp(slot) + "    " + job.Repeat(), 88, 106, 436, 28, 10.5f, Ink, true);
            Caption(f, confirm ? "首次发送的正文" : "待发送的正文", 24, 144, 494, 25, 10, Muted, false);
            TextBox message = Box(f, 24, 175, 500, 127, true);
            message.Text = job.Render(slot).Replace("\n", "\r\n");
            message.ReadOnly = true;
            message.BackColor = Paper;
            message.TabStop = !confirm;
            if (!confirm) f.Shown += delegate { message.Focus(); message.SelectAll(); };
        }

        private Webhook Confirm(Plan job, DateTime first)
        {
            using (Form f = Popup("启动前核对", 576))
            {
                Details(f, job, first, true);
                Caption(f, "企业微信群机器人 Webhook 地址", 24, 312, 496, 26, 10, Ink, true);
                TextBox url = Box(f, 24, 345, 500, 30, false);
                url.UseSystemPasswordChar = true;
                url.AccessibleName = "机器人地址";
                Caption(f, "请从目标群复制地址。群聊备注不能验证群身份。\n仅发送正文。地址不会保存，取消或关闭后不会启动。", 24, 380, 505, 56, 10, Caution, false);
                CheckBox accept = new CheckBox();
                accept.Text = "我已核对目标群、机器人地址和正文，并有权发送";
                accept.Font = Face(10, false);
                Place(f, accept, 24, 441, 500, 36);
                Button back = ActionButton(f, "取消", 215, 507, 100, 41, false);
                Button ok = ActionButton(f, "启动定时发送", 327, 507, 197, 41, true);
                back.DialogResult = DialogResult.Cancel;
                ok.DialogResult = DialogResult.OK;
                ok.Enabled = false;
                ok.BackColor = ok.FlatAppearance.BorderColor = Line;
                EventHandler update = delegate
                {
                    ok.Enabled = accept.Checked && url.TextLength > 0;
                    ok.BackColor = ok.FlatAppearance.BorderColor = ok.Enabled ? Green : Line;
                };
                accept.CheckedChanged += update;
                url.TextChanged += delegate { accept.Checked = false; update(null, EventArgs.Empty); };
                f.CancelButton = back;
                f.ActiveControl = url;
                if (f.ShowDialog(this) != DialogResult.OK || !accept.Checked) return null;
                return new Webhook(url.Text);
            }
        }

        private void ShowReminder(Plan job, DateTime slot)
        {
            Form f = Popup("群聊消息提醒", 396);
            f.StartPosition = FormStartPosition.CenterScreen;
            Details(f, job, slot, false);
            Caption(f, "仅提醒。可按 Ctrl+C 复制上方正文。", 24, 326, 358, 42, 10, Green, false);
            Button close = ActionButton(f, "知道了", 397, 326, 127, 42, true);
            close.Click += delegate { f.Close(); };
            f.CancelButton = close;
            f.Show();
            f.Activate();
            try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
        }
    }

    public static class DesktopApp
    {
        public static void Run()
        {
            if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                throw new InvalidOperationException("请使用 Windows PowerShell -STA 启动。");
            using (Mutex gate = new Mutex(false, @"Local\WeComReminder_v1"))
            {
                bool mine;
                try { mine = gate.WaitOne(0); }
                catch (AbandonedMutexException) { mine = true; }
                if (!mine) throw new InvalidOperationException("已有一个定时窗口正在运行。请切回原窗口。");
                try
                {
                    Application.EnableVisualStyles();
                    using (TimerForm main = new TimerForm(Files.ForUser(new UserProtection()), new RobotTransport())) Application.Run(main);
                }
                finally { gate.ReleaseMutex(); }
            }
        }
    }
}
