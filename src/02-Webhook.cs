namespace GroupTimer
{
    using System;
    using System.IO;
    using System.Runtime.Serialization;
    using System.Runtime.Serialization.Json;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    internal sealed class Webhook
    {
        const string Prefix = "https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=";
        internal readonly Uri Address;
        internal readonly string Id;
        internal Webhook(string value)
        {
            if (value == null || !value.StartsWith(Prefix, StringComparison.Ordinal) ||
                !Regex.IsMatch(value.Substring(Prefix.Length), @"\A[A-Za-z0-9_-]{16,128}\z"))
                throw new Halt("请粘贴企业微信群机器人提供的完整 HTTPS Webhook 地址。");
            Address = new Uri(value);
            Id = Files.Digest(value);
        }

        [DataContract]
        private class Request
        {
            [DataMember] public string msgtype = "text";
            [DataMember] public TextBody text;
        }

        [DataContract]
        private class TextBody
        {
            [DataMember] public string content;
        }

        [DataContract]
        private class Reply
        {
            [DataMember(IsRequired = true)] public int errcode { get; set; }
        }

        internal static byte[] Body(string content)
        {
            if (Encoding.UTF8.GetByteCount(content) > 2048)
                throw new Halt("企业微信正文展开后超过 2048 个 UTF-8 字节。请缩短正文。");
            using (var stream = new MemoryStream())
            {
                var request = new Request { text = new TextBody { content = content } };
                new DataContractJsonSerializer(typeof(Request)).WriteObject(stream, request);
                return stream.ToArray();
            }
        }

        internal static int ReadCode(byte[] data)
        {
            using (var stream = new MemoryStream(data))
            {
                var reply = (Reply)new DataContractJsonSerializer(typeof(Reply)).ReadObject(stream);
                return reply.errcode;
            }
        }
    }

    internal interface ITransport
    {
        byte[] Post(Uri address, byte[] data, CancellationToken token);
    }

    internal sealed class Result
    {
        internal readonly string Code, Message;
        internal bool Submitted { get { return Code == "ACCEPTED"; } }
        internal Result(string code, string message) { Code = code; Message = message; }
    }

    internal static class Delivery
    {
        internal static Result Send(Plan plan, DateTime slot, Webhook hook, ITransport transport,
                                    Files files, Func<DateTime> now, CancellationToken token)
        {
            bool attempted = false;
            Result result;
            try
            {
                if (plan.Mode != Route.Robot || hook == null) throw new Halt("未授权机器人发送。");
                byte[] body = Webhook.Body(plan.Render(slot));
                if (token.IsCancellationRequested || !Plan.InTime(now(), slot)) throw new Halt("已停止或错过发送时间。");
                if (!files.Reserve(hook.Id, slot))
                    result = new Result("DUPLICATE", "该机器人在这一时刻已有记录，已阻止重复请求。");
                else
                {
                    files.Record(slot, "RESERVED");
                    if (token.IsCancellationRequested || !Plan.InTime(now(), slot)) throw new Halt("已停止或错过发送时间。");
                    attempted = true;
                    int code = Webhook.ReadCode(transport.Post(hook.Address, body, token));
                    result = code == 0
                        ? new Result("ACCEPTED", "企业微信接口已接受请求，请在目标群核对消息。")
                        : new Result("REJECTED", "企业微信返回错误码 " + code + "。计划已停，不会重试。");
                }
            }
            catch (Exception e)
            {
                result = attempted ? new Result("UNKNOWN", "请求结果不明，请在群内核对。不会自动重试。")
                    : new Result("BLOCKED", e is Halt ? e.Message : "本地检查失败，未发送。");
            }
            try { files.Record(slot, result.Code); }
            catch { return new Result("LOG_ERROR", result.Message + " 无法写入日志，计划已停。"); }
            return result;
        }
    }
}
