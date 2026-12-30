namespace GroupTimer
{
    using System;
    using System.IO;
    using System.Runtime.Serialization;
    using System.Runtime.Serialization.Json;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Xml;

    // All data is synthetic. The offline assembly has no network transport.
    public static class OfflineTests
    {
        private static readonly DateTime Mon = new DateTime(2026, 12, 14, 9, 30, 0);
        private const string Room = "自测群·A";
        private const string Body = "早上好，{日期} {星期}\r\n{时间} 开会 <&> 😀";
        private static Plan Make(int mask, Route mode)
        {
            return new Plan(Room, Body, Mon, mask, mode);
        }
        private static void Check(bool ok)
        {
            if (!ok) throw new Exception("断言失败");
        }
        private static void Reject(Action work)
        {
            try { work(); }
            catch (Halt) { return; }
            throw new Exception("本应拦截");
        }

        // In-memory test double. Windows storage is exercised separately by StorageTest.
        private sealed class MemoryProtection : IPlanProtection
        {
            private byte[] plain;
            internal bool Fail;
            public byte[] Protect(byte[] value)
            {
                if (Fail) throw new Halt("模拟加密失败");
                plain = value;
                return new byte[] { 42 };
            }
            public byte[] Unprotect(byte[] data)
            {
                if (data.Length != 1 || data[0] != 42 || plain == null) throw new Halt("模拟解密失败");
                return plain;
            }
        }

        private const string Example = "https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=demo_test_only_123456";
        [DataContract]
        private sealed class Envelope
        {
            [DataMember(IsRequired = true)] public string msgtype { get; set; }
            [DataMember(IsRequired = true)] public TextPayload text { get; set; }
        }
        [DataContract]
        private sealed class TextPayload
        {
            [DataMember(IsRequired = true)] public string content { get; set; }
        }

        private sealed class Fake : ITransport
        {
            internal string Response = "{\"errcode\":0}";
            internal int Calls;
            internal string Payload;
            public byte[] Post(Uri address, byte[] data, CancellationToken token)
            {
                Check(address.AbsoluteUri == Example);
                Calls++;
                Payload = Encoding.UTF8.GetString(data);
                if (Response == null) throw new IOException(Example);
                return Encoding.UTF8.GetBytes(Response);
            }
        }

        public static string Run()
        {
            string folder = Path.Combine(Path.GetTempPath(), "WxTimerCheck_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            StringBuilder report = new StringBuilder();
            int total = 0, failures = 0;
            Action<string, Action> test = delegate(string name, Action run)
            {
                total++;
                try { run(); report.AppendLine("PASS  " + name); }
                catch (Exception ex) { ++failures; report.AppendLine("FAIL  " + name + " / " + ex.GetType().Name + " " + ex.Message); }
            };
            TimeZoneInfo zone = TimeZoneInfo.Utc;
            try
            {
                test("单次任务仅触发一次", delegate
                {
                    Timeline t = new Timeline(Make(0, Route.Robot), Mon.AddSeconds(-2), zone);
                    bool miss;
                    Check(t.Take(Mon.AddTicks(-1), out miss) == null);
                    Check(t.Take(Mon, out miss) == Mon && !miss && !t.Next.HasValue);
                    Check(t.Take(Mon.AddSeconds(1), out miss) == null);
                });
                test("重启不补发已到点任务", delegate { Reject(delegate { new Timeline(Make(0, Route.Robot), Mon, zone); }); });
                test("每日跨日和首次日期", delegate
                {
                    Plan p = Make(127, Route.Reminder);
                    Check(p.After(Mon.AddMonths(-4), zone) == Mon && p.After(Mon, zone) == Mon.AddDays(1));
                });
                test("周一至周五跳过周末", delegate { Check(Make(31, Route.Robot).After(Mon.AddDays(4), zone) == Mon.AddDays(7)); });
                test("自定义星期与周日映射", delegate
                {
                    Plan p = Make(66, Route.Robot);
                    Check(p.After(Mon, zone) == Mon.AddDays(1) && p.After(Mon.AddDays(1), zone) == Mon.AddDays(6));
                });
                test("闰日和跨年", delegate
                {
                    Plan p = Make(127, Route.Reminder);
                    Check(p.After(new DateTime(2028, 2, 28, 23, 59, 59), zone).Value.Day == 29);
                    Check(p.After(new DateTime(2026, 12, 31, 23, 59, 59), zone).Value.Year == 2027);
                });
                test("全部 127 种星期组合与逐日对照", delegate
                {
                    for (int mask = 1; mask <= 127; ++mask)
                        for (int i = 0; i < 21; ++i)
                        {
                            DateTime x = Mon.AddDays(i);
                            DateTime expected = x.AddDays(1);
                            while ((mask & (1 << (((int)expected.DayOfWeek + 6) % 7))) == 0) expected = expected.AddDays(1);
                            Check(Make(mask, Route.Reminder).After(x, zone) == expected);
                        }
                });
                test("错过 60 秒跳过，唤醒无积压", delegate
                {
                    Timeline t = new Timeline(Make(127, Route.Reminder), Mon.AddSeconds(-1), zone);
                    bool miss;
                    Check(t.Take(Mon.AddDays(4).AddMinutes(1), out miss) == Mon && miss && t.Next == Mon.AddDays(5));
                });
                test("跨多日唤醒只执行仍在窗口内的最新一次", delegate
                {
                    Timeline t = new Timeline(Make(127, Route.Reminder), Mon.AddMinutes(-1), zone);
                    bool miss;
                    DateTime latest = Mon.AddDays(5);
                    Check(t.Take(latest.AddSeconds(3), out miss) == latest && !miss && t.Next == latest.AddDays(1));
                });
                test("跨午夜的 60 秒窗口仍属于前一天", delegate
                {
                    DateTime late = Mon.Date.AddHours(23).AddMinutes(59).AddSeconds(46);
                    Timeline t = new Timeline(new Plan(Room, Body, late, 127, Route.Robot), Mon, zone);
                    bool miss;
                    DateTime latest = late.AddDays(4);
                    Check(t.Take(latest.AddSeconds(35), out miss) == latest && !miss);
                    Check(t.Job.Render(latest).Contains("星期五"));
                });
                test("自选星期不可在未选日补发", delegate
                {
                    Timeline t = new Timeline(Make(1, Route.Robot), Mon.AddMinutes(-1), zone);
                    bool miss;
                    Check(t.Take(Mon.AddDays(1).AddSeconds(5), out miss) == Mon && miss && t.Next == Mon.AddDays(7));
                });
                test("迟到边界与回拨不重复", delegate
                {
                    Check(Plan.InTime(Mon.AddMilliseconds(59999), Mon) && !Plan.InTime(Mon.AddSeconds(60), Mon));
                    Timeline t = new Timeline(Make(127, Route.Robot), Mon.AddMinutes(-4), zone);
                    bool miss;
                    t.Take(Mon, out miss);
                    Check(!t.Take(Mon.AddHours(-1), out miss).HasValue && !t.Take(Mon, out miss).HasValue);
                });
                test("夏令时缺失时刻跳过，重复时刻执行一次", delegate
                {
                    TimeZoneInfo.TransitionTime a = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(
                        new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday);
                    TimeZoneInfo.TransitionTime b = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(
                        new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday);
                    TimeZoneInfo.AdjustmentRule ar = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                        new DateTime(2025,1,1), new DateTime(2030,12,31), TimeSpan.FromHours(1), a, b);
                    TimeZoneInfo z = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.Zero, "test", "STD", "DST", new TimeZoneInfo.AdjustmentRule[]{ar});
                    DateTime spring = new DateTime(2026,3,8,2,30,0), fall = new DateTime(2026,11,1,1,30,0);
                    Check(new Plan(Room, Body, spring, 127, Route.Reminder).After(spring.AddDays(-1), z) == spring.AddDays(1));
                    bool miss;
                    Timeline t = new Timeline(new Plan(Room, Body, fall, 127, Route.Robot), fall.AddMinutes(-1), z);
                    Check(t.Take(fall, out miss) == fall && t.Take(fall, out miss) == null);
                });
                test("变量使用计划时刻，保留多行和 Unicode", delegate
                {
                    Check(Make(127, Route.Robot).Render(Mon) == "早上好，2026-12-14 星期一\n09:30:00 开会 <&> 😀");
                });
                test("空名、空白正文、非法星期", delegate
                {
                    Reject(delegate { new Plan("", Body, Mon, 0, Route.Robot); });
                    Reject(delegate { new Plan(Room, " \r\n", Mon, 0, Route.Robot); });
                    Reject(delegate { Make(-1, Route.Robot); });
                    Reject(delegate { Make(128, Route.Robot); });
                });
                test("长度上限和非法字符", delegate
                {
                    new Plan(Room, new string('a', Plan.MaxLength), Mon, 0, Route.Robot);
                    Reject(delegate { new Plan(Room, new string('x', 1895) + "{日期}", Mon, 0, Route.Robot); });
                    Reject(delegate { new Plan(Room, "a\0b", Mon, 0, Route.Robot); });
                    Reject(delegate { new Plan(Room, "附件\uFFFC", Mon, 0, Route.Robot); });
                });
                test("保存、替换与加载都不恢复实发", delegate
                {
                    Files db = new Files(Path.Combine(folder, "plan"), new MemoryProtection());
                    db.Save(Make(127, Route.Robot));
                    db.Save(Make(31, Route.Robot));
                    Plan p = db.Load();
                    Check(p.First == Mon && p.Days == 31 && p.Mode == Route.Reminder && p.Group == Room && p.Text == Plan.Lines(Body));
                });
                test("单次日期预览和过期预览", delegate
                {
                    Plan p = Make(0, Route.Reminder);
                    Check(p.Preview(Mon.AddSeconds(-1), zone).Length == 1 && p.Preview(Mon, zone).Length == 0);
                });
                test("预览未来五个工作日，跳过周末", delegate
                {
                    DateTime[] days = Make(31, Route.Robot).Preview(Mon, zone);
                    Check(days.Length == 5 && days[0] == Mon.AddDays(1) && days[4] == Mon.AddDays(7));
                });
                test("旧版明文仅在主动保存后替换", delegate
                {
                    var provider = new MemoryProtection();
                    Files db = new Files(Path.Combine(folder, "legacy"), provider);
                    Directory.CreateDirectory(db.Folder);
                    string old = "<timer version='1'><group>本地群</group><start>2026-12-14 09:30:00</start>" +
                        "<weekdays>31</weekdays><message>本地正文</message></timer>";
                    File.WriteAllText(db.Settings, old);
                    Plan p = db.Load();
                    Check(db.Legacy && p.Mode == Route.Reminder && File.ReadAllText(db.Settings) == old);
                    db.Save(p);
                    Check(!db.Legacy && !File.ReadAllText(db.Settings).Contains("本地") && db.Load().Text == "本地正文");
                    Reject(delegate { new Files(db.Folder, new MemoryProtection()).Load(); });
                });
                test("加密失败保留旧文件，不产生明文临时文件", delegate
                {
                    var provider = new MemoryProtection();
                    Files db = new Files(Path.Combine(folder, "fail"), provider);
                    db.Save(Make(31, Route.Robot));
                    string before = File.ReadAllText(db.Settings);
                    provider.Fail = true;
                    Reject(delegate { db.Save(Make(127, Route.Robot)); });
                    Reject(delegate { new Files(db.Folder).Save(Make(0, Route.Robot)); });
                    Check(File.ReadAllText(db.Settings) == before && Directory.GetFiles(db.Folder).Length == 1);
                });
                test("拒绝含 DTD 的计划文件", delegate
                {
                    Files db = new Files(Path.Combine(folder, "bad"));
                    Directory.CreateDirectory(db.Folder);
                    File.WriteAllText(db.Settings, "<!DOCTYPE timer [<!ENTITY x 'bad'>]><timer version='1'/>");
                    bool rejected = false;
                    try { db.Load(); } catch (XmlException) { rejected = true; }
                    Check(rejected);
                });
                test("只允许官方 HTTPS 地址和单个 key 参数", delegate
                {
                    new Webhook(Example);
                    foreach (string bad in new string[] { null, "", Example.Replace("https:", "http:"),
                        Example.Replace(".com/", ".com.example/"), Example.Replace("qyapi", "other"),
                        Example + "&key=second", Example + "#suffix", Example + "\n", Example + "%20" })
                        Reject(delegate { new Webhook(bad); });
                });
                test("按 UTF-8 校验 2048 字节上限及变量展开", delegate
                {
                    new Plan(Room, new string('好',682) + "ab", Mon, 0, Route.Robot);
                    Reject(delegate { new Plan(Room, new string('好',683), Mon, 0, Route.Robot); });
                    Reject(delegate { new Plan(Room, new string('好',680) + "{日期}", Mon, 0, Route.Robot); });
                    new Plan(Room, new string('好',683), Mon, 0, Route.Reminder);
                });
                test("JSON 转义换行、引号与反斜杠", delegate
                {
                    // .NET Framework and modern .NET can encode the same control character differently.
                    const string sample = "a\nb\"c\\d\t中文 😀";
                    using (var encoded = new MemoryStream(Webhook.Body(sample)))
                    {
                        var reader = new DataContractJsonSerializer(typeof(Envelope));
                        var decoded = (Envelope)reader.ReadObject(encoded);
                        Check(decoded.msgtype == "text" && decoded.text.content == sample);
                    }
                });
                var fake = new Fake();
                var robot = new Webhook(Example);
                var job = Make(31, Route.Robot);
                var store = new Files(Path.Combine(folder, "attempt"));
                var cancel = new CancellationTokenSource();
                Func<DateTime> now = delegate { return Mon; };
                Func<Result> send = delegate { return Delivery.Send(job, Mon, robot, fake, store, now, cancel.Token); };
                test("同一机器人和时刻只提交一次，日志不含地址和消息", delegate
                {
                    Check(send().Submitted && send().Code == "DUPLICATE" && fake.Calls == 1);
                    Check(fake.Payload.Contains("2026-12-14") && !fake.Payload.Contains(Room));
                    foreach (string path in Directory.GetFiles(store.Folder, "*", SearchOption.AllDirectories))
                    {
                        string data = File.ReadAllText(path);
                        Check(!data.Contains("demo_test") && !data.Contains(Room) && !data.Contains("早上好"));
                    }
                });
                test("提醒、未绑定、提前、过期及已取消均无请求", delegate
                {
                    var isolated = new Files(Path.Combine(folder, "guard"));
                    Check(Delivery.Send(Make(31, Route.Reminder), Mon, robot, fake, isolated, now, cancel.Token).Code == "BLOCKED");
                    Check(Delivery.Send(job, Mon, null, fake, isolated, now, cancel.Token).Code == "BLOCKED");
                    Check(Delivery.Send(job, Mon.AddSeconds(1), robot, fake, isolated, now, cancel.Token).Code == "BLOCKED");
                    Check(Delivery.Send(job, Mon.AddMinutes(-1), robot, fake, isolated, now, cancel.Token).Code == "BLOCKED");
                    Check(Delivery.Send(job, Mon, robot, fake, isolated, now, new CancellationToken(true)).Code == "BLOCKED");
                    Check(fake.Calls == 1);
                });
                test("拒绝、无状态码、响应无效及断线不重试，不泄露异常", delegate
                {
                    foreach (string reply in new string[] { "{\"errcode\":93000}", "{}", "invalid", null })
                    {
                        var client = new Fake { Response = reply };
                        var db = new Files(Path.Combine(folder, Guid.NewGuid().ToString("N")));
                        Result r = Delivery.Send(job, Mon, robot, client, db, now, cancel.Token);
                        Check(r.Code == (reply != null && reply.Contains("93000") ? "REJECTED" : "UNKNOWN"));
                        Check(!r.Message.Contains("demo_test") && !File.ReadAllText(db.LogPath).Contains("demo_test"));
                        Check(Delivery.Send(job, Mon, robot, client, db, now, cancel.Token).Code == "DUPLICATE");
                        Check(client.Calls == 1);
                    }
                });
                test("状态目录不可写时禁止请求", delegate
                {
                    string path = Path.Combine(folder, "blocked");
                    File.WriteAllText(path, "test");
                    var client = new Fake();
                    Check(Delivery.Send(job, Mon, robot, client, new Files(path), now, cancel.Token).Code == "LOG_ERROR");
                    Check(client.Calls == 0);
                });
            }
            finally { Directory.Delete(folder, true); }
            report.AppendLine(String.Format("离线验收通过 {0}/{1} 项，未联网。", total - failures, total));
            if (failures != 0) throw new Exception(report.ToString());
            return report.ToString();
        }
    }
}
