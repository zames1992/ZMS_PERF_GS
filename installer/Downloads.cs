using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

namespace ZmsSetup
{
    public sealed class Artifact
    {
        public string file { get; set; }
        public string path { get; set; }
        public string url { get; set; }
        public string sha256 { get; set; }
        public long size { get; set; }
    }

    internal static class Downloads
    {
        private const int BufferSize = 256 * 1024;

        internal static void CheckCachePath(string path)
        {
            try
            {
                FileAttributes attributes = File.GetAttributes(path);
                if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                    throw new IOException("A setup cache entry is not a regular file: " + Path.GetFileName(path));
            }
            catch (FileNotFoundException) { }
        }

        internal static void Validate(Artifact item)
        {
            Uri uri;
            if (item == null || !Uri.TryCreate(item.url, UriKind.Absolute, out uri) ||
                uri.Scheme != "https" || uri.UserInfo.Length != 0 || item.size <= 0 ||
                item.sha256 == null || item.sha256.Length != 64 ||
                !System.Text.RegularExpressions.Regex.IsMatch(item.sha256, "^[0-9a-f]{64}$"))
                throw new InvalidDataException("Invalid download manifest.");
            if (String.IsNullOrWhiteSpace(item.file) || item.file != Path.GetFileName(item.file) ||
                item.file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || item.file.StartsWith(".") ||
                item.file.EndsWith(".") || item.file.EndsWith(" "))
                throw new InvalidDataException("Invalid download filename.");
        }

        private static bool Matches(string path, Artifact item, CancellationToken token)
        {
            if (!File.Exists(path) || new FileInfo(path).Length != item.size)
                return false;
            using (var input = File.OpenRead(path))
            using (var hash = SHA256.Create())
            {
                var buffer = new byte[BufferSize];
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    hash.TransformBlock(buffer, 0, count, buffer, 0);
                }
                hash.TransformFinalBlock(buffer, 0, 0);
                return String.Equals(BitConverter.ToString(hash.Hash).Replace("-", ""),
                    item.sha256, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static HttpWebResponse Open(Uri uri, long offset, CancellationToken token, out CancellationTokenRegistration registration)
        {
            for (int hop = 0; hop < 12; hop++)
            {
                token.ThrowIfCancellationRequested();
                if (uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0)
                    throw new InvalidDataException("A download redirected to an insecure address.");
                var request = (HttpWebRequest)WebRequest.Create(uri);
                request.AllowAutoRedirect = false;
                request.Timeout = 90000;
                request.ReadWriteTimeout = 90000;
                request.UserAgent = "ZMS-PERF-GS-Setup/1.0 (Windows x64)";
                if (offset > 0) request.AddRange(offset);
                registration = token.Register(request.Abort);
                HttpWebResponse response;
                try { response = (HttpWebResponse)request.GetResponse(); }
                catch { registration.Dispose(); throw; }
                int status = (int)response.StatusCode;
                if (status == 200 || status == 206) return response;
                string next = response.Headers[HttpResponseHeader.Location];
                response.Close();
                registration.Dispose();
                if ((status != 301 && status != 302 && status != 303 && status != 307 && status != 308) ||
                    String.IsNullOrWhiteSpace(next))
                    throw new InvalidDataException("Unexpected download response: HTTP " + status);
                uri = new Uri(uri, next);
            }
            throw new InvalidDataException("Too many download redirects.");
        }

        private static void Transfer(Artifact item, string part, Action<long> report, CancellationToken token)
        {
            long offset = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (offset > item.size) { File.Delete(part); offset = 0; }
            if (offset == item.size) return;
            CancellationTokenRegistration registration;
            using (var response = Open(new Uri(item.url), offset, token, out registration))
            using (registration)
            {
                if (response.StatusCode == HttpStatusCode.PartialContent)
                {
                    var match = System.Text.RegularExpressions.Regex.Match(
                        response.Headers["Content-Range"] ?? "", @"^bytes (\d+)-(\d+)/(\d+)$");
                    long start, end, total;
                    if (!match.Success || !Int64.TryParse(match.Groups[1].Value, out start) ||
                        !Int64.TryParse(match.Groups[2].Value, out end) ||
                        !Int64.TryParse(match.Groups[3].Value, out total) ||
                        start != offset || total != item.size || end < start || end >= total)
                        throw new InvalidDataException("The server returned an unexpected byte range.");
                }
                else offset = 0;
                using (var source = response.GetResponseStream())
                using (var output = new FileStream(part, offset == 0 ? FileMode.Create : FileMode.Append,
                    FileAccess.Write, FileShare.None, BufferSize))
                {
                    var buffer = new byte[BufferSize];
                    int count;
                    while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        if (count > item.size - offset)
                            throw new InvalidDataException("A file exceeded its expected size.");
                        output.Write(buffer, 0, count);
                        offset += count;
                        report(offset);
                    }
                }
            }
            if (offset != item.size)
                throw new EndOfStreamException("The download ended early.");
        }

        internal static void Fetch(Artifact item, string cache, Action<long> report,
                                   Action<string> message, CancellationToken token)
        {
            string final = Path.Combine(cache, item.file), part = final + ".part";
            CheckCachePath(final);
            CheckCachePath(part);
            message("Checking " + (item.path ?? item.file));
            if (Matches(final, item, token)) { report(item.size); return; }
            if (File.Exists(final)) File.Delete(final);
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    message("Downloading " + (item.path ?? item.file));
                    Transfer(item, part, report, token);
                    message("Verifying " + (item.path ?? item.file));
                    if (!Matches(part, item, token))
                    {
                        File.Delete(part);
                        throw new InvalidDataException("SHA-256 verification failed.");
                    }
                    File.Move(part, final);
                    report(item.size);
                    return;
                }
                catch (Exception e)
                {
                    token.ThrowIfCancellationRequested();
                    var web = e as WebException;
                    var reply = web == null ? null : web.Response as HttpWebResponse;
                    if (reply != null)
                    {
                        if ((int)reply.StatusCode == 416 && File.Exists(part)) File.Delete(part);
                        reply.Close();
                    }
                    if (attempt >= 3)
                        throw new IOException("Could not download " + (item.path ?? item.file) + ". " + e.Message, e);
                    message("Retrying " + (item.path ?? item.file));
                    if (token.WaitHandle.WaitOne(attempt * 1500)) token.ThrowIfCancellationRequested();
                }
            }
        }
    }
}
