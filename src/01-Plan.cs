namespace GroupTimer
{
    using System;
    using System.IO;
    using System.Globalization;
    using System.Security.Cryptography;
    using System.Text;
    using System.Xml;

    internal sealed class Halt : Exception
    {
        internal Halt(string reason) : base(reason) {}
    }

    internal enum Route { Reminder, Robot }

    // Each active plan is a snapshot. Day mask bit 0 = Monday, bit 6 = Sunday.
    internal sealed class Plan
    {
        internal readonly string Group, Text;
        internal readonly DateTime First;
        internal readonly int Days;  // 0 = once
        internal readonly Route Mode;
        internal static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        internal const string DateFormat = "yyyy-MM-dd HH:mm:ss";
        internal const int AllowSeconds = 60;
        internal const int MaxLength = 1900;
        internal const string DayNames = "一二三四五六日";

        internal Plan(string group, string text, DateTime start, int days, Route mode)
        {
            if (String.IsNullOrWhiteSpace(group) || group.Length > 200 ||
                group.Trim() != group || group.IndexOfAny(new char[]{'\r','\n','\t','\0'}) >= 0)
                throw new Halt("请填写群聊备注，去掉首尾空格。");
            if (String.IsNullOrWhiteSpace(text)) throw new Halt("请填写要发送的文字。");
            if (days < 0 || days > 127 || !Enum.IsDefined(typeof(Route), mode))
                throw new Halt("请检查重复方式。");
            if (start.Year < 2000 || start.Year > 9899)
                throw new Halt("起始日期应在 2000 至 9899 年间。");
            Group = group;
            Text = Lines(text);
            if (Text.IndexOf('\uFFFC') >= 0) throw new Halt("消息中含有非文字对象，请改用纯文本。");
            try { XmlConvert.VerifyXmlChars(Group); XmlConvert.VerifyXmlChars(Text); }
            catch (XmlException) { throw new Halt("群聊备注或正文中含有不支持的控制字符。"); }
            First = DateTime.SpecifyKind(start.AddTicks(-(start.Ticks % TimeSpan.TicksPerSecond)), DateTimeKind.Unspecified);
            Days = days;
            Mode = mode;
            if (mode == Route.Robot && Encoding.UTF8.GetByteCount(Render(First)) > 2048)
                throw new Halt("企业微信正文展开后超过 2048 个 UTF-8 字节。请缩短正文。");
            if (Render(First).Length > MaxLength)
                throw new Halt("变量展开后的正文过长，最多 1900 个 UTF-16 单元，请缩短消息。");
        }

        internal static string Lines(string value)
        {
            return value == null ? null : value.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        internal static DateTime Wall(DateTime t) { return DateTime.SpecifyKind(t, DateTimeKind.Unspecified); }
        internal static int Index(DateTime d) { return ((int)d.DayOfWeek + 6) % 7; }

        internal string Render(DateTime slot)
        {
            return Text.Replace("{日期}", slot.ToString("yyyy-MM-dd", Inv))
                       .Replace("{时间}", slot.ToString("HH:mm:ss", Inv))
                       .Replace("{星期}", "星期" + DayNames[Index(slot)]);
        }

        internal string Repeat()
        {
            if (Days == 0) return "仅一次";
            if (Days == 127) return "每天";
            if (Days == 31) return "周一至周五";
            string result = "每周";
            for (int i = 0; i < 7; ++i) if ((Days & (1 << i)) != 0) result += DayNames[i] + " ";
            return result.TrimEnd();
        }

        // Strictly future, including on restart. Invalid DST wall times are skipped.
        internal DateTime? After(DateTime now, TimeZoneInfo zone)
        {
            now = Wall(now);
            if (Days == 0) return First > now && !zone.IsInvalidTime(First) ? (DateTime?)First : null;
            DateTime day = (now.Date < First.Date ? First.Date : now.Date) + First.TimeOfDay;
            for (int n = 0; n <= 14; ++n, day = day.AddDays(1))
                if (day > now && (Days & (1 << Index(day))) != 0 && !zone.IsInvalidTime(day))
                    return day;
            return null;
        }

        internal DateTime[] Preview(DateTime now, TimeZoneInfo zone)
        {
            var slots = new System.Collections.Generic.List<DateTime>();
            while (slots.Count < 5)
            {
                DateTime? next = After(now, zone);
                if (!next.HasValue) break;
                slots.Add(next.Value);
                now = next.Value;
            }
            return slots.ToArray();
        }

        internal static bool InTime(DateTime now, DateTime target)
        {
            double delta = (Wall(now) - Wall(target)).TotalSeconds;
            return delta >= 0 && delta < AllowSeconds;
        }

        internal static string Stamp(DateTime slot) { return slot.ToString(DateFormat, Inv); }
    }

    internal sealed class Timeline
    {
        internal readonly Plan Job;
        internal readonly TimeZoneInfo Zone;
        internal DateTime? Next { get; private set; }

        internal Timeline(Plan job, DateTime now, TimeZoneInfo zone)
        {
            Job = job;
            Zone = zone;
            Next = job.After(now, zone);
            if (!Next.HasValue) throw new Halt("没有将来的执行时间。请把日期和时间设在未来，并检查夏令时。");
        }

        // Move past this slot before dispatch. Even a clock rollback cannot reuse it.
        internal DateTime? Take(DateTime now, out bool missed)
        {
            missed = false;
            if (!Next.HasValue || Plan.Wall(now) < Next.Value) return null;
            DateTime due = Next.Value;
            // A machine may wake after multiple days, just inside today's window.
            // Select at most one current slot, never replay an expired backlog.
            if (!Plan.InTime(now, due) && Job.Days != 0)
            {
                DateTime? recent = Job.After(Plan.Wall(now).AddSeconds(-Plan.AllowSeconds), Zone);
                if (recent.HasValue && recent.Value >= due && recent.Value <= Plan.Wall(now)) due = recent.Value;
            }
            missed = !Plan.InTime(now, due);
            Next = Job.After(now, Zone);
            return due;
        }
    }

    internal interface IPlanProtection
    {
        byte[] Protect(byte[] plain);
        byte[] Unprotect(byte[] data);
    }

    internal sealed class Files
    {
        internal readonly string Folder;
        internal string Settings { get { return Path.Combine(Folder, "plan.xml"); } }
        internal string LogPath { get { return Path.Combine(Folder, "events.log"); } }
        private readonly IPlanProtection protection;
        internal bool Legacy { get; private set; }
        internal Files(string path, IPlanProtection provider = null)
        {
            Folder = path;
            protection = provider;
        }
        internal static Files ForUser(IPlanProtection provider)
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrWhiteSpace(root)) throw new Halt("无法定位当前用户的本地数据目录。");
            return new Files(Path.Combine(root, "WeComReminder", "v1"), provider);
        }

        internal static string Digest(string value)
        {
            using (SHA256 h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
        }

        // Never put a group name, room id, message or raw exception into event records.
        internal void Record(DateTime slot, string code)
        {
            Directory.CreateDirectory(Folder);
            using (FileStream f = new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                byte[] row = Encoding.UTF8.GetBytes(Plan.Stamp(DateTime.Now) + "\t" + Plan.Stamp(slot) + "\t" + code + "\r\n");
                f.Write(row, 0, row.Length);
                f.Flush(true);
            }
        }

        internal bool Reserve(string stableGroup, DateTime slot)
        {
            string parent = Path.Combine(Folder, "attempts", slot.ToString("yyyy-MM", Plan.Inv));
            Directory.CreateDirectory(parent);
            string path = Path.Combine(parent, Digest(stableGroup + "\n" + Plan.Stamp(slot)) + ".once");
            // CreateNew is atomic across processes and persists even if the caller crashes.
            FileStream f;
            try { f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException)
            {
                if (File.Exists(path)) return false;
                throw;
            }
            using (f)
            {
                byte[] stamp = Encoding.ASCII.GetBytes(Plan.Stamp(slot));
                f.Write(stamp, 0, stamp.Length);
                f.Flush(true);
            }
            return true;
        }

        // Only explicit Save persists the text. On load we always start in Reminder mode.
        internal void Save(Plan job)
        {
            if (protection == null) throw new Halt("无法加密，计划未保存。");
            Directory.CreateDirectory(Folder);
            string temp = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                XmlWriterSettings settings = new XmlWriterSettings();
                settings.Encoding = new UTF8Encoding(false, true);
                settings.Indent = true;
                settings.NewLineHandling = NewLineHandling.Entitize;
                using (MemoryStream plain = new MemoryStream())
                {
                    using (XmlWriter x = XmlWriter.Create(plain, settings))
                    {
                        x.WriteStartElement("timer");
                        x.WriteAttributeString("version", "1");
                        x.WriteElementString("group", job.Group);
                        x.WriteElementString("start", Plan.Stamp(job.First));
                        x.WriteElementString("weekdays", job.Days.ToString(Plan.Inv));
                        x.WriteElementString("message", job.Text);
                        x.WriteEndElement();
                    }
                    byte[] data = protection.Protect(plain.ToArray());
                    if (data == null || data.Length == 0) throw new Halt("无法加密，计划未保存。");
                    using (FileStream stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        using (XmlWriter x = XmlWriter.Create(stream, settings))
                        {
                            x.WriteStartElement("protectedPlan");
                            x.WriteAttributeString("version", "2");
                            x.WriteBase64(data, 0, data.Length);
                            x.WriteEndElement();
                        }
                        stream.Flush(true);
                    }
                }
                if (File.Exists(Settings)) File.Replace(temp, Settings, null);
                else File.Move(temp, Settings);
                Legacy = false;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal Plan Load()
        {
            XmlReaderSettings options = new XmlReaderSettings();
            options.DtdProcessing = DtdProcessing.Prohibit;
            options.XmlResolver = null;
            options.MaxCharactersInDocument = 32000;
            options.IgnoreWhitespace = false;
            using (XmlReader outer = XmlReader.Create(Settings, options))
            {
                outer.MoveToContent();
                if (outer.Name == "timer")
                {
                    Plan old = ReadPlan(outer);
                    Legacy = true;
                    return old;
                }
                if (outer.Name != "protectedPlan" || outer.GetAttribute("version") != "2" || protection == null)
                    throw new Halt("无法识别或解密保存的计划。");
                byte[] data = Convert.FromBase64String(outer.ReadElementContentAsString("protectedPlan", ""));
                if (outer.MoveToContent() != XmlNodeType.None) throw new Halt("计划末尾有未知内容。");
                using (MemoryStream plain = new MemoryStream(protection.Unprotect(data)))
                using (XmlReader inner = XmlReader.Create(plain, options))
                {
                    Plan plan = ReadPlan(inner);
                    Legacy = false;
                    return plan;
                }
            }
        }

        private static Plan ReadPlan(XmlReader x)
        {
            x.MoveToContent();
            if (x.Name != "timer" || x.GetAttribute("version") != "1")
                throw new Halt("无法识别保存的计划版本。");
            x.ReadStartElement("timer");
            x.MoveToContent(); string group = x.ReadElementContentAsString("group", "");
            x.MoveToContent(); string start = x.ReadElementContentAsString("start", "");
            x.MoveToContent(); int days = x.ReadElementContentAsInt("weekdays", "");
            x.MoveToContent(); string msg = x.ReadElementContentAsString("message", "");
            x.MoveToContent(); x.ReadEndElement();
            if (x.MoveToContent() != XmlNodeType.None) throw new Halt("计划末尾有未知内容。");
            DateTime first = DateTime.ParseExact(start, Plan.DateFormat, Plan.Inv, DateTimeStyles.None);
            return new Plan(group, msg, first, days, Route.Reminder);
        }
    }
}
