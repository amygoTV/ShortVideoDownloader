using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// 让 .NET Framework 4.8 能用上项目里用到的现代 C# / .NET 语法与 API。
// 业务层代码因此无需逐处改写，便于维护同一份逻辑。

namespace System.Runtime.CompilerServices
{
    // record struct / init 访问器在 net48 上需要这个标记类型。
    internal static class IsExternalInit { }
}

namespace VideoDownloader.Compat
{
    /// <summary>net48 缺失的 Math 方法。</summary>
    internal static class MathCompat
    {
        public static double Clamp(double value, double min, double max)
            => value < min ? min : value > max ? max : value;

        public static int Clamp(int value, int min, int max)
            => value < min ? min : value > max ? max : value;
    }

    /// <summary>
    /// net48 的 HttpClientHandler 没有 ConnectTimeout，也没有 SocketsHttpHandler。
    /// 这里提供一个签名兼容的替代类，ConnectTimeout 用 CTS 在请求层实现。
    /// </summary>
    internal sealed class CompatHttpClientHandler : HttpClientHandler
    {
        public TimeSpan ConnectTimeout { get; set; } = Timeout.InfiniteTimeSpan;

        public CompatHttpClientHandler()
        {
            // 让 TLS 1.2 成为默认，否则部分下载源在 net48 会握手失败。
            ServicePointManager.SecurityProtocol |=
                SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11;
        }
    }

    internal static class StreamCompat
    {
        /// <summary>CancellationToken 版 ReadAsync（net48 只有 4 参重载）。</summary>
        public static Task<int> ReadAsync(
            this Stream stream, byte[] buffer, CancellationToken ct)
            => stream.ReadAsync(buffer, 0, buffer.Length, ct);

        /// <summary>CancellationToken 版 WriteAsync（net48 只有 4 参重载）。</summary>
        public static Task WriteAsync(
            this Stream stream, byte[] buffer, int offset, int count, CancellationToken ct)
            => stream.WriteAsync(buffer, offset, count, ct);

        /// <summary>把 Span/Memory 写调用转换成 net48 的数组重载。</summary>
        public static Task WriteBytesAsync(
            this Stream stream, byte[] buffer, int count, CancellationToken ct)
            => stream.WriteAsync(buffer, 0, count, ct);
    }

    internal static class HttpCompat
    {
        /// <summary>net48 的 ReadAsStringAsync 没有 CT 重载。</summary>
        public static Task<string> ReadAsStringAsync(
            this HttpContent content, CancellationToken ct)
            => content.ReadAsStringAsync();

        /// <summary>net48 的 ReadAsStreamAsync 没有 CT 重载。</summary>
        public static Task<Stream> ReadAsStreamAsync(
            this HttpContent content, CancellationToken ct)
            => content.ReadAsStreamAsync();
    }

    internal static class ProcessCompat
    {
        /// <summary>把参数集合拼成命令行字符串，带正确的引号转义。</summary>
        public static string BuildArguments(IEnumerable<string> args)
        {
            var sb = new StringBuilder();
            foreach (var arg in args)
            {
                if (sb.Length > 0)
                    sb.Append(' ');
                sb.Append(Quote(arg));
            }
            return sb.ToString();
        }

        private static string Quote(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "\"\"";

            if (value.IndexOfAny(new[] { ' ', '\t', '\r', '\n', '"' }) < 0)
                return value;

            var escaped = value.Replace("\"", "\\\"");
            if (escaped.EndsWith("\\", StringComparison.Ordinal))
                escaped += "\\";
            return "\"" + escaped + "\"";
        }

        /// <summary>net48 没有 WaitForExitAsync。</summary>
        public static async Task WaitForExitAsync(
            this Process process, CancellationToken ct)
        {
            while (!process.HasExited)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(50, ct).ConfigureAwait(false);
            }
        }
    }

    internal static class FileCompat
    {
        /// <summary>File.Move(overwrite) 与 WriteAllTextAsync 在 net48 不存在。</summary>
        public static void MoveOverwrite(string source, string destination)
        {
            if (File.Exists(destination))
                File.Delete(destination);
            File.Move(source, destination);
        }

        public static Task WriteAllTextAsync(
            string path, string contents, Encoding encoding, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            File.WriteAllText(path, contents, encoding);
            return Task.CompletedTask;
        }
    }
}
