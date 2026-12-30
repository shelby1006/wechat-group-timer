namespace GroupTimer
{
    using System;
    public static class StorageTest
    {
        public static string Run()
        {
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Timer-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(folder);
            try
            {
                var db = new Files(folder, new UserProtection());
                var job = new Plan("示例群", "测试正文<&>😀", new DateTime(2030, 1, 1), 31, Route.Robot);
                db.Save(job);
                db.Save(job);
                Plan loaded = new Files(folder, new UserProtection()).Load();
                string data = System.IO.File.ReadAllText(db.Settings);
                if (data.Contains(job.Group) || data.Contains("测试正文") || loaded.Mode != Route.Reminder ||
                    loaded.Group != job.Group || loaded.Text != job.Text || loaded.Days != job.Days)
                    throw new Exception("账户加密保存检查失败。");
                return "PASS  当前账户加密保存和读取，未访问微信。";
            }
            finally { System.IO.Directory.Delete(folder, true); }
        }
    }

}
