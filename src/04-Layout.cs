namespace GroupTimer
{
    using System;
    using System.Drawing;
    using System.Windows.Forms;

    internal sealed partial class TimerForm : Form
    {
        private static readonly Color Ink = Color.FromArgb(24, 47, 52);
        private static readonly Color Muted = Color.FromArgb(80, 103, 112);
        private static readonly Color Green = Color.FromArgb(0, 111, 84);
        private static readonly Color GreenTint = Color.FromArgb(226, 245, 237);
        private static readonly Color Paper = Color.FromArgb(241, 245, 246);
        private static readonly Color Line = Color.FromArgb(208, 220, 223);
        private static readonly Color Caution = Color.FromArgb(156, 66, 12);
        private const int W = 890, H = 620;
        private readonly System.Windows.Forms.Timer ticker = new System.Windows.Forms.Timer();
        private TextBox group, body, preview;
        private Label chip, clock, next, calendar, tip, note, length, remaining, state, previewTitle;
        private ComboBox recurrence, mode;
        private DateTimePicker startDate, time;
        private readonly CheckBox[] week = new CheckBox[7];
        private Button launch, stop, demo, save, dates;
        private Panel editor;
        private bool updating;
        private static readonly string FontName = Environment.OSVersion.Platform == PlatformID.Win32NT
                                              ? "Microsoft YaHei UI" : "Noto Sans CJK SC";

        private static Font Face(float pt, bool bold)
        {
            return new Font(FontName, pt, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
        }

        private static T Place<T>(Control parent, T item, int x, int y, int w, int h) where T : Control
        {
            item.SetBounds(x, y, w, h);
            parent.Controls.Add(item);
            return item;
        }

        private static Label Caption(Control on, string text, int x, int y, int w, int h, float size, Color color, bool bold)
        {
            Label item = new Label();
            item.Text = text;
            item.AutoSize = false;
            item.UseMnemonic = false;
            item.Font = Face(size, bold);
            item.ForeColor = color;
            item.TextAlign = ContentAlignment.MiddleLeft;
            return Place(on, item, x, y, w, h);
        }

        // Use explicit line breaks for Chinese labels on text renderers that wrap only at spaces.
        private static string Wrap(string text, int columns)
        {
            System.Text.StringBuilder lines = new System.Text.StringBuilder();
            int used = 0;
            foreach (char c in text)
            {
                if (c == '\r') continue;
                if (c == '\n') { lines.AppendLine(); used = 0; continue; }
                int len = c < 128 ? 1 : 2;
                if (used + len > columns * 2) { lines.AppendLine(); used = 0; }
                lines.Append(c);
                used += len;
            }
            return lines.ToString();
        }

        private static Button ActionButton(Control on, string text, int x, int y, int w, int h, bool primary)
        {
            Button item = new Button();
            item.Text = text;
            item.UseMnemonic = false;
            item.UseVisualStyleBackColor = false;
            item.FlatStyle = FlatStyle.Flat;
            item.FlatAppearance.BorderColor = primary ? Green : Line;
            item.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0,90,66) : GreenTint;
            item.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(0,71,55) : Line;
            item.ForeColor = primary ? Color.White : Ink;
            item.BackColor = primary ? Green : Color.White;
            item.Cursor = Cursors.Hand;
            item.Font = Face(9.6f, primary);
            return Place(on, item, x, y, w, h);
        }

        private static TextBox Box(Control on, int x, int y, int w, int h, bool multiline)
        {
            TextBox t = new TextBox();
            t.Multiline = multiline;
            t.AcceptsReturn = multiline;
            t.ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None;
            t.BorderStyle = BorderStyle.FixedSingle;
            t.Font = Face(10.5f, false);
            t.ForeColor = Ink;
            t.BackColor = Color.White;
            return Place(on, t, x, y, w, h);
        }

        private static ComboBox Choice(Control on, int x, int y, int w, params string[] items)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.Items.AddRange(items);
            c.SelectedIndex = 0;
            return Place(on, c, x, y, w, 29);
        }

        private static DateTimePicker Picker(Control on, int x, int y, int w, string format, bool up)
        {
            DateTimePicker d = new DateTimePicker();
            d.Format = DateTimePickerFormat.Custom;
            d.CustomFormat = format;
            d.ShowUpDown = up;
            return Place(on, d, x, y, w, 29);
        }

        private static Panel Card(Control on, int x, int y, int w, int h)
        {
            Panel p = new Panel();
            p.BackColor = Color.White;
            return Place(on, p, x, y, w, h);
        }

        private void LayoutEditor()
        {
            SuspendLayout();
            Text = "群消息定时助手";
            BackColor = Paper;
            ForeColor = Ink;
            Font = Face(10, false);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScroll = true;
            ClientSize = new Size(W, H);
            Caption(this, "群消息定时助手", 22, 14, 258, 42, 18, Ink, true);
            chip = Caption(this, "未启动", 284, 22, 112, 29, 9.5f, Muted, true);
            chip.TextAlign = ContentAlignment.MiddleCenter;
            clock = Caption(this, "", 430, 19, 436, 34, 10.5f, Muted, false);
            clock.TextAlign = ContentAlignment.MiddleRight;
            editor = Card(this, 24, 70, 500, 472);
            Caption(editor, "群聊备注", 20, 12, 220, 26, 10, Ink, true);
            group = Box(editor, 20, 44, 460, 30, false);
            group.AccessibleName = "群聊备注";
            Caption(editor, "备注仅供自己识别。自动发送的目标由机器人地址决定。", 20, 77, 460, 24, 9.5f, Muted, false);
            Caption(editor, "重复方式", 20, 110, 146, 24, 10, Ink, true);
            Caption(editor, "起始日期", 190, 110, 148, 24, 10, Ink, true);
            Caption(editor, "执行时间", 355, 110, 126, 24, 10, Ink, true);
            recurrence = Choice(editor, 20, 141, 156, "仅一次", "每天", "周一至周五", "自选星期");
            recurrence.AccessibleName = "重复方式";
            startDate = Picker(editor, 190, 141, 150, "yyyy-MM-dd", false);
            startDate.AccessibleName = "起始日期";
            time = Picker(editor, 355, 141, 125, "HH:mm:ss", true);
            time.AccessibleName = "本机执行时间";
            for (int i = 0; i < 7; ++i)
            {
                CheckBox d = new CheckBox();
                d.Appearance = Appearance.Button;
                d.FlatStyle = FlatStyle.Flat;
                d.FlatAppearance.BorderColor = Line;
                d.FlatAppearance.CheckedBackColor = GreenTint;
                d.FlatAppearance.MouseOverBackColor = Paper;
                d.TextAlign = ContentAlignment.MiddleCenter;
                d.BackColor = Color.White;
                d.Font = Face(9.5f, false);
                d.Cursor = Cursors.Hand;
                d.Text = "周" + Plan.DayNames[i];
                week[i] = Place(editor, d, 20 + i * 67, 180, 58, 31);
                d.CheckedChanged += delegate
                {
                    if (updating) return;
                    updating = true;
                    recurrence.SelectedIndex = 3;
                    updating = false;
                    ShowDraft();
                };
            }
            Caption(editor, "消息内容", 20, 223, 92, 30, 10, Ink, true);
            length = Caption(editor, "", 112, 223, 112, 30, 9, Muted, false);
            int n = 0;
            foreach (string v in new string[] { "{日期}", "{星期}", "{时间}" })
            {
                Button b = ActionButton(editor, v, 247 + 80 * n++, 224, 73, 28, false);
                b.Font = Face(9, false);
                b.ForeColor = Green;
                b.Click += delegate { body.SelectedText = b.Text; body.Focus(); };
            }
            body = Box(editor, 20, 260, 460, 94, true);
            body.AccessibleName = "消息正文";
            Caption(editor, "执行方式", 20, 370, 92, 28, 10, Ink, true);
            mode = Choice(editor, 117, 370, 363, "仅提醒，手动发送", "企业微信群机器人，定时发送");
            mode.AccessibleName = "执行方式";
            tip = Caption(editor, "", 20, 405, 460, 56, 9.5f, Muted, false);
            tip.TextAlign = ContentAlignment.MiddleLeft;

            Panel review = Card(this, 540, 70, 326, 304);
            previewTitle = Caption(review, "下次执行", 18, 12, 145, 26, 10, Ink, true);
            remaining = Caption(review, "", 163, 12, 144, 26, 9.5f, Green, true);
            remaining.TextAlign = ContentAlignment.MiddleRight;
            next = Caption(review, "", 16, 40, 292, 58, 29, Green, true);
            calendar = Caption(review, "", 20, 99, 290, 27, 10, Muted, false);
            Panel divider = Card(review, 20, 137, 286, 1);
            divider.BackColor = Line;
            Caption(review, "正文预览", 20, 146, 180, 26, 10, Ink, true);
            preview = Box(review, 20, 178, 286, 108, true);
            preview.ReadOnly = true;
            preview.TabStop = false;
            preview.BorderStyle = BorderStyle.None;
            preview.BackColor = Color.White;
            preview.AccessibleName = "正文预览";

            Panel output = Card(this, 540, 390, 326, 152);
            state = Caption(output, "", 20, 12, 286, 29, 10, Ink, true);
            note = Caption(output, "", 20, 48, 286, 94, 9.5f, Muted, false);
            note.TextAlign = ContentAlignment.TopLeft;

            save = ActionButton(this, "加密保存", 24, 561, 115, 40, false);
            demo = ActionButton(this, "5 秒试跑", 151, 561, 118, 40, false);
            dates = ActionButton(this, "预览执行日期", 281, 561, 144, 40, false);
            stop = ActionButton(this, "停止", 540, 561, 95, 40, false);
            launch = ActionButton(this, "启动提醒", 647, 561, 219, 40, true);
            stop.ForeColor = Caution;

            recurrence.SelectedIndexChanged += delegate
            {
                if (updating) return;
                int selected = recurrence.SelectedIndex;
                if (selected != 3) SetMask(selected == 0 ? 0 : selected == 1 ? 127 : 31);
                ShowDraft();
            };
            mode.SelectedIndexChanged += delegate { SetMode(); ShowDraft(); };
            group.TextChanged += delegate { ShowDraft(); };
            body.TextChanged += delegate { ShowDraft(); };
            startDate.ValueChanged += delegate { ShowDraft(); };
            time.ValueChanged += delegate { ShowDraft(); };
            dates.Click += delegate { Guard(ShowDates); };
            save.Click += delegate { Guard(SavePlan); };
            demo.Click += delegate { Guard(StartDemo); };
            launch.Click += delegate { Guard(StartRequested); };
            stop.Click += delegate { Guard(StopPlan); };
            ticker.Interval = 200;
            ticker.Tick += delegate { Guard(Tick); };
            Shown += delegate
            {
                Rectangle work = Screen.FromControl(this).WorkingArea;
                if (Width > work.Width || Height > work.Height)
                {
                    AutoScrollMinSize = ClientSize;
                    Size = new Size(Math.Min(work.Width, Width + 20), Math.Min(work.Height, Height + 20));
                    CenterToScreen();
                }
                group.Focus();
                ticker.Start();
            };
            FormClosing += delegate { ticker.Stop(); if (pendingCancel != null) pendingCancel.Cancel(); };
            FormClosed += delegate { ticker.Dispose(); };
            ResumeLayout(true);
        }
    }
}
