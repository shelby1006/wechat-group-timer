namespace GroupTimer
{
    using System;
    using System.IO;
    using System.Net;
    using System.Threading;
    using System.Security.Cryptography;

    internal sealed class UserProtection : IPlanProtection
    {
        public byte[] Protect(byte[] plain)
        {
            return ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
        }
        public byte[] Unprotect(byte[] data)
        {
            return ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
        }
    }

    internal sealed class RobotTransport : ITransport
    {
        public byte[] Post(Uri address, byte[] data, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(address);
            request.Method = "POST";
            request.ContentType = "application/json; charset=utf-8";
            request.ContentLength = data.Length;
            request.AllowAutoRedirect = false;
            request.KeepAlive = false;
            request.AllowWriteStreamBuffering = false;
            request.Timeout = request.ReadWriteTimeout = 10000;
            using (token.Register(request.Abort))
            {
                using (var output = request.GetRequestStream())
                {
                    token.ThrowIfCancellationRequested();
                    output.Write(data, 0, data.Length);
                }
                using (var reply = (HttpWebResponse)request.GetResponse())
                {
                    if (reply.StatusCode != HttpStatusCode.OK) throw new IOException();
                    using (var input = reply.GetResponseStream())
                    using (var result = new MemoryStream())
                    {
                        var block = new byte[1024];
                        int n;
                        while ((n = input.Read(block, 0, block.Length)) > 0)
                        {
                            if (result.Length + n > 16384) throw new IOException();
                            result.Write(block, 0, n);
                        }
                        return result.ToArray();
                    }
                }
            }
        }
    }
}
