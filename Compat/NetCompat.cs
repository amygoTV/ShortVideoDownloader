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

// 让 .NET Framework 4.8 能用上项目里用到的现代 C# / API。
// 业务层代码因此无需逐处改写，便于维护同一份逻辑。
//
// 注意：net8.0 目标下这些 polyfill 全部改为「同名同签名、内部转调现代 API」，
// 这样同一份业务代码在两个目标框架上都能编译，且行为一致。

#if NETFRAMEWORK
namespace System.Runtime.CompilerServices
{
    // record struct / init 访问器在 net48 上需要这个标记类型。
    internal static class IsExternalInit { }
}
#endif

namespace VideoDownloader.Compat
{
    /// <summary>
    /// Math.Clamp 的兼容层。
    /// net48：自己实现；net8.0：转调 System.Math.Clamp。
    /// public：Windows 应用工程在跨程序集使用它。
    /// </summary>
    public static class MathCompat
    {
#if NETFRAMEWORK
        public static double Clamp(double value, double min, double max)
            => value < min ? min : value > max ? max : value;

        public static int Clamp(int value, int min, int max)
            => value < min ? min : value > max ? max : value;
#else
        public static double Clamp(double value, double min, double max)
            => System.Math.Clamp(value, min, max);

        public static int Clamp(int value, int min, int max)
            => System.Math.Clamp(value, min, max);
#endif
    }

    /// <summary>
    /// net48 的 HttpClientHandler 没有 ConnectTimeout，也没有 SocketsHttpHandler。
    /// 这里提供一个签名兼容的替代类，ConnectTimeout 用 CTS 在请求层实现。
    /// net8.0：HttpClientHandler 原生就有 ConnectTimeout（.NET 5+），
    /// 直接继承即可，不要重复声明（重复声明会隐藏基类成员）。
    /// </summary>
    internal sealed class CompatHttpClientHandler : HttpClientHandler
    {
#if NETFRAMEWORK
        public TimeSpan ConnectTimeout { get; set; } = Timeout.InfiniteTimeSpan;

        public CompatHttpClientHandler()
        {
            // 让 TLS 1.2 成为默认，否则部分下载源在 net48 会握手失败。
            ServicePointManager.SecurityProtocol |=
                SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11;
        }
#else
        // net8.0 的 HttpClientHandler 本身没有 ConnectTimeout（那是 SocketsHttpHandler 的），
        // 但调用点统一读这个属性，所以这里保留同名属性、值为无限（由 HttpClient.Timeout 兜底）。
        public TimeSpan ConnectTimeout { get; set; } = Timeout.InfiniteTimeSpan;

        public CompatHttpClientHandler()
        {
            // net8.0 默认启用 TLS 1.2+，无需额外设置。
        }
#endif
    }

    /// <summary>
    /// net8.0 起 Stream 自带 WriteBytesAsync 等带 CT 的重载，
    /// polyfill 会与之产生歧义，因此整类仅在 net48 下编译。
    /// </summary>
#if NETFRAMEWORK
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

    /// <summary>net48 的 ReadAsStringAsync / ReadAsStreamAsync 没有 CT 重载。</summary>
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
#endif

    /// <summary>
    /// net8.0 专用：把 (buffer, count, ct) 形式的写调用转成 Stream 的 Memory 重载。
    /// net48 走 StreamCompat.WriteBytesAsync（同一签名）。
    /// </summary>
#if !NETFRAMEWORK
    internal static class StreamCompat
    {
        public static Task WriteBytesAsync(
            this Stream stream, byte[] buffer, int count, CancellationToken ct)
            => stream.WriteAsync(new ReadOnlyMemory<byte>(buffer, 0, count), ct).AsTask();
    }
#endif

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
#if NETFRAMEWORK
        public static async Task WaitForExitAsync(
            this Process process, CancellationToken ct)
        {
            while (!process.HasExited)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(50, ct).ConfigureAwait(false);
            }
        }
#else
        public static Task WaitForExitAsync(
            this Process process, CancellationToken ct)
            => process.WaitForExitAsync(ct);
#endif
    }

    internal static class FileCompat
    {
        /// <summary>File.Move(overwrite) 在 net48 不存在。</summary>
        public static void MoveOverwrite(string source, string destination)
        {
            if (File.Exists(destination))
                File.Delete(destination);
            File.Move(source, destination);
        }

#if NETFRAMEWORK
        public static Task WriteAllTextAsync(
            string path, string contents, Encoding encoding, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            File.WriteAllText(path, contents, encoding);
            return Task.CompletedTask;
        }
#endif
    }
}
