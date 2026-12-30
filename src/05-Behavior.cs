namespace GroupTimer
{
    using System;
    using System.IO;
    using System.Drawing;
    using System.Diagnostics;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    internal sealed partial class TimerForm
    {
        private readonly Files files;
        private readonly ITransport transport;
        private Timeline active;
        private Webhook bound;
        private bool isDemo;
        private bool dialogOpen;
        private Task<Action> pending;
        private CancellationTokenSource pendingCancel;
        private Stopwatch elapsed;
        private string cancelReason;
        private DateTime? previewDue;
        private DateTime lastZoneCheck = DateTime.MinValue;

        internal TimerForm(Files data, ITransport adapter)
        {
            files = data;
            transport = adapter;
            LayoutEditor();
            updating = true;
            DateTime soon = DateTime.Now.AddMinutes(5);
            soon = soon.Date.AddHours(soon.Hour).AddMinutes(soon.Minute);
            startDate.Value = time.Value = soon;
            Status("尚未启动", "点“5 秒试跑”可验证计时。\n默认仅提醒，试跑不会联网。", false);
            if (File.Exists(data.Settings))
            {
                try
                {
                    Plan p = data.Load();
                    group.Text = p.Group;
                    body.Text = p.Text.Replace("\n", "\r\n");
                    startDate.Value = time.Value = p.First;
                    recurrence.SelectedIndex = p.Days == 0 ? 0 : p.Days == 127 ? 1 : p.Days == 31 ? 2 : 3;
                    SetMask(p.Days);
                    if (data.Legacy)
                        Status("已加载旧版明文计划", "点“加密保存”可替换明文文件。当前仅提醒，尚未启动。", true);
                    else Status("已加载上次保存的计划", "当前仍是仅提醒，尚未开始。如需自动发送，请重新选择执行方式并核对。", false);
                }
                catch { Status("计划读取失败", "请用原 Windows 账户打开，或检查 plan.xml。重新保存会替换原文件。", true); }
            }
            updating = false;
            SetMode();
            SetControls();
            ShowDraft();
            Tick();
        }

        private void SetMode()
        {
            if (mode.SelectedIndex == 0)
            {
                tip.Text = "到点弹出本地提醒，可选中文字手动复制。此模式无需联网。";
                launch.Text = "启动提醒";
            }
            else
            {
                tip.Text = "启动时输入机器人 Webhook。请核对所属群。\r\n地址仅本次使用，不写入计划或日志。";
                launch.Text = "核对并启动发送";
            }
        }

        private void SetMask(int mask)
        {
            bool old = updating;
            updating = true;
            for (int i = 0; i < 7; i++) week[i].Checked = (mask & (1 << i)) != 0;
            updating = old;
        }

        private int DayMask()
        {
            if (recurrence.SelectedIndex == 0) return 0;
            int mask = 0;
            for (int i = 0; i < 7; i++) if (week[i].Checked) mask |= 1 << i;
            if (mask == 0) throw new Halt("自选星期至少需要选一天，也可以改为仅一次。");
            return mask;
        }

        private Plan ReadForm(bool sketch)
        {
            string target = sketch && String.IsNullOrWhiteSpace(group.Text) ? "示例群" : group.Text;
            string text = sketch && String.IsNullOrWhiteSpace(body.Text) ? "输入消息后可在这里预览。" : body.Text;
            return new Plan(target, text, startDate.Value.Date + time.Value.TimeOfDay, DayMask(), (Route)mode.SelectedIndex);
        }

        private void ShowDraft()
        {
            if (updating || active != null || pending != null) return;
            for (int i = 0; i < week.Length; i++)
            {
                week[i].ForeColor = week[i].Checked ? Green : Muted;
                week[i].BackColor = week[i].Checked ? GreenTint : Color.White;
                week[i].FlatAppearance.BorderColor = week[i].Checked ? Green : Line;
            }
            previewDue = null;
            remaining.Text = "";
            previewTitle.Text = "执行时间预览";
            length.Text = Plan.Lines(body.Text).Length + " / " + Plan.MaxLength;
            try
            {
                Plan p = ReadForm(true);
                DateTime? when = p.After(DateTime.Now, TimeZoneInfo.Local);
                previewDue = when;
                ShowSlot(p, when ?? p.First);
                preview.ForeColor = String.IsNullOrWhiteSpace(body.Text) ? Muted : Ink;
                if (!String.IsNullOrWhiteSpace(body.Text))
                    length.Text = p.Mode == Route.Robot ?
                        System.Text.Encoding.UTF8.GetByteCount(p.Render(when ?? p.First)) + " / 2048 B" :
                        p.Render(when ?? p.First).Length + " / " + Plan.MaxLength;
                if (!when.HasValue) remaining.Text = "请调整时间";
                remaining.ForeColor = when.HasValue ? Green : Caution;
            }
            catch (Halt err)
            {
                preview.ForeColor = Caution;
                preview.Text = err.Message;
                if (mode.SelectedIndex == 1) length.Text = "请核对正文";
                next.Text = "--:--:--";
                calendar.Text = "请检查计划";
            }
        }

        private void ShowSlot(Plan job, DateTime slot)
        {
            next.Text = slot.ToString("HH:mm:ss", Plan.Inv);
            calendar.Text = slot.ToString("yyyy-MM-dd", Plan.Inv) + "   周" + Plan.DayNames[Plan.Index(slot)] + "   ·   " + job.Repeat();
            preview.ForeColor = Ink;
            preview.Text = job.Render(slot).Replace("\n", "\r\n");
        }

        private void Guard(Action work)
        {
            try { work(); }
            catch (Exception err)
            {
                if (pendingCancel != null) pendingCancel.Cancel();
                active = null;
                bound = null;
                isDemo = false;
                Status("未启动或已暂停", Failure(err), true);
                SetControls();
            }
        }

        private static string Failure(Exception error)
        {
            if (error is Halt) return error.Message;
            if (error is System.Security.Cryptography.CryptographicException)
                return "当前 Windows 账户加密失败，未保存明文。";
            if (error is IOException || error is UnauthorizedAccessException)
                return "无法读写本地文件。请检查当前账户的本地数据目录及磁盘空间。";
            return "当前操作未完成，请检查输入。错误类型 " + error.GetType().Name;
        }

        private void Status(string title, string text, bool error)
        {
            state.Text = title;
            state.ForeColor = error ? Caution : Green;
            note.Text = Wrap(text, 19);
        }

        private void SetControls()
        {
            bool idle = active == null && pending == null;
            editor.Enabled = dates.Enabled = save.Enabled = demo.Enabled = launch.Enabled = idle;
            stop.Enabled = !idle && (pendingCancel == null || !pendingCancel.IsCancellationRequested);
            launch.BackColor = idle ? Green : Line;
            launch.FlatAppearance.BorderColor = launch.BackColor;
            chip.Text = pending != null ? (pendingCancel.IsCancellationRequested ? "停止中" : active != null ? "正在发送" : "检查中") :
                idle ? "未启动" : isDemo ? "正在试跑" : active.Job.Mode == Route.Reminder ? "提醒中" : "定时发送中";
            chip.BackColor = idle ? Color.White : GreenTint;
            chip.ForeColor = idle ? Muted : Green;
            if (idle) remaining.Text = "";
        }

        private void SavePlan()
        {
            Plan p = ReadForm(false);
            string detail = "使用当前 Windows 账户加密保存群聊备注、时间和正文。同一账户下的应用也可能解密。重开时仅提醒且不启动。\r\n\r\n" + files.Settings +
                (File.Exists(files.Settings) ? "\r\n\r\n将替换已有计划，是否继续？" : "\r\n\r\n是否保存？");
            if (MessageBox.Show(this, detail, "保存到当前 Windows 账户", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            files.Save(p);
            Status("已加密保存计划", "启动状态和自动发送方式不会被保留。要执行本次计划，请点击右下角的启动按钮。", false);
        }

        private void ShowDates()
        {
            Plan p = ReadForm(true);
            DateTime[] slots = p.Preview(DateTime.Now, TimeZoneInfo.Local);
            if (slots.Length == 0) throw new Halt("没有未来的执行时间，请调整日期或时间。");
            var lines = new System.Text.StringBuilder();
            foreach (DateTime when in slots)
                lines.AppendLine(Plan.Stamp(when) + "    星期" + Plan.DayNames[Plan.Index(when)]);
            MessageBox.Show(this, lines.ToString() + "\r\n按本机时间计算。预览不会启动任务。",
                "接下来的执行时间 · " + p.Repeat(), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void StartDemo()
        {
            DateTime now = DateTime.Now;
            DateTime soon = now.AddSeconds(5).AddTicks(TimeSpan.TicksPerSecond - 1);
            Plan p = new Plan(String.IsNullOrWhiteSpace(group.Text) ? "示例群" : group.Text,
                String.IsNullOrWhiteSpace(body.Text) ? "现在是 {时间}，本地试跑完成。" : body.Text,
                soon, 0, Route.Reminder);
            Arm(new Timeline(p, DateTime.Now, TimeZoneInfo.Local), null, true);
            Status("正在本地试跑", "约 5 秒后模拟触发一次。\n不联网，不影响原计划。", false);
        }

        private void StartRequested()
        {
            Plan job = ReadForm(false);
            Timeline schedule = new Timeline(job, DateTime.Now, TimeZoneInfo.Local);
            if (job.Mode == Route.Reminder)
            {
                Arm(schedule, null, false);
                Status("提醒已启动", "请保持脚本运行。到点会弹出提醒，文字需要你手动发送。", false);
            }
            else
            {
                Webhook hook;
                dialogOpen = true;
                try { hook = Confirm(job, schedule.Next.Value); }
                finally { dialogOpen = false; }
                if (hook == null) { Status("已取消", "没有启动自动发送。", false); return; }
                if (Plan.Wall(DateTime.Now) >= schedule.Next.Value) throw new Halt("核对期间已过执行时间。请重新设置。");
                Arm(schedule, hook, false);
                Status("定时发送已启动", "到点将向企业微信提交文字。请保持电脑唤醒、网络可用。", false);
            }
        }

        private void Arm(Timeline schedule, Webhook binding, bool trial)
        {
            active = schedule;
            isDemo = trial;
            bound = binding;
            previewTitle.Text = trial ? "试跑触发时间" : "下次执行";
            remaining.ForeColor = Green;
            ShowSlot(active.Job, active.Next.Value);
            lastZoneCheck = DateTime.MinValue;
            SetControls();
        }

        private void EndPlan()
        {
            active = null;
            bound = null;
            isDemo = false;
            SetControls();
            ShowDraft();
        }

        private void StopPlan()
        {
            if (pendingCancel != null)
            {
                cancelReason = "停止请求已提交。已调用的发送动作无法撤回，请核对群消息。";
                pendingCancel.Cancel();
                SetControls();
                Status("正在停止", cancelReason, true);
                return;
            }
            EndPlan();
            Status("计划已停止", "后续时间不会再触发。可修改计划并重新启动。", false);
        }

        // Polling completion on the UI thread keeps all forms calls on their owning STA.
        private void Work(Func<CancellationToken, Action> work)
        {
            if (pending != null) throw new Halt("上一次操作尚未完成。");
            pendingCancel = new CancellationTokenSource();
            CancellationToken token = pendingCancel.Token;
            cancelReason = "";
            elapsed = Stopwatch.StartNew();
            pending = Task.Factory.StartNew<Action>(delegate
            {
                try { return work(token); }
                catch (Exception err)
                {
                    string why = Failure(err);
                    return delegate { EndPlan(); Status("操作已停止", why, true); };
                }
            }, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default);
            SetControls();
        }

        private void Tick()
        {
            DateTime now = DateTime.Now;
            clock.Text = "本机时间   " + Plan.Stamp(now);
            if (dialogOpen) return;
            if (pending != null)
            {
                if (!pending.IsCompleted)
                {
                    if (elapsed.Elapsed.TotalSeconds >= 15 && !pendingCancel.IsCancellationRequested)
                    {
                        cancelReason = "企业微信响应超时。已取消后续操作，不能确认已经请求的发送。请检查群消息。";
                        pendingCancel.Cancel();
                        Status("等待企业微信响应超时", cancelReason, true);
                        SetControls();
                    }
                    return;
                }
                Action complete = pending.GetAwaiter().GetResult();
                bool cancelled = pendingCancel.IsCancellationRequested;
                pendingCancel.Dispose();
                pendingCancel = null;
                pending = null;
                if (cancelled) { EndPlan(); Status("已停止", cancelReason, true); }
                else { SetControls(); complete(); }
                return;
            }
            if (active == null || !active.Next.HasValue)
            {
                if (previewDue.HasValue && previewDue.Value <= Plan.Wall(now)) ShowDraft();
                return;
            }
            if (Math.Abs((now - lastZoneCheck).TotalSeconds) > 20)
            {
                lastZoneCheck = now;
                TimeZoneInfo.ClearCachedData();
                if (!active.Zone.Equals(TimeZoneInfo.Local))
                    throw new Halt("系统时区发生变化，计划已暂停。请核对新时间后重新启动。");
                now = DateTime.Now;
            }
            TimeSpan left = active.Next.Value - Plan.Wall(now);
            remaining.Text = left.TotalDays >= 1 ? "还有 " + (int)left.TotalDays + " 天" :
                left.TotalHours >= 1 ? "还有 " + left.Hours + " 时 " + left.Minutes + " 分" :
                left.TotalMinutes >= 1 ? "还有 " + (int)left.TotalMinutes + " 分钟" :
                "还有 " + Math.Max(0, (int)Math.Ceiling(left.TotalSeconds)) + " 秒";
            bool missed;
            DateTime? due = active.Take(now, out missed);
            if (!due.HasValue) return;
            DateTime slot = due.Value;
            if (missed)
            {
                bool real = !isDemo && active.Job.Mode != Route.Reminder;
                if (real) files.Record(slot, "MISSED");
                Status("已跳过过期任务", "超过了 60 秒容许时间，本次不补发。", true);
                Advance();
                return;
            }
            if (isDemo)
            {
                EndPlan();
                Status("试跑完成", Plan.Stamp(now) + "\n已模拟触发一次。没有联网，原计划尚未启动。", false);
                return;
            }
            Plan job = active.Job;
            if (job.Mode == Route.Reminder)
            {
                ShowReminder(job, slot);
                Status("已弹出本地提醒", Plan.Stamp(now) + "  未联网，请自行发送。", false);
                Advance();
                return;
            }
            Webhook target = bound;
            Status("正在执行", "正在向企业微信提交消息。", false);
            Work(delegate(CancellationToken token)
            {
                Result result = Delivery.Send(job, slot, target, transport, files, delegate { return DateTime.Now; }, token);
                return delegate
                {
                    if (result.Submitted) Advance(); else EndPlan();
                    Status(result.Submitted ? "接口已接受" : "已停止，请核对", Plan.Stamp(slot) + "  " + result.Message, !result.Submitted);
                };
            });
        }

        private void Advance()
        {
            if (active == null || !active.Next.HasValue)
            {
                EndPlan();
                previewTitle.Text = "本次计划时间";
                remaining.Text = "已结束";
                remaining.ForeColor = Green;
                return;
            }
            ShowSlot(active.Job, active.Next.Value);
            SetControls();
        }
    }
}
