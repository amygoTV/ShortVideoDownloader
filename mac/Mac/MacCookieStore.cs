using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace VideoDownloader.Mac
{
    /// <summary>
    /// macOS 原生 Cookie 访问（WKWebView 的 WKHTTPCookieStore）。
    ///
    /// 为什么必须走原生：
    /// WebView2 的 CookieManager 在 macOS 没有对应物，Avalonia 的 WebView 控件也不暴露
    /// Cookie API。要把登录后的 Cookie 导出成 yt-dlp 能用的 Netscape 格式，
    /// 只能直接调用 WebKit 框架的 WKHTTPCookieStore。
    ///
    /// 实现方式：Objective-C 运行时桥接 —— 通过 objc_msgSend 调 WebKit 的方法，
    /// 用 C# delegate 作为 block 回调接收异步结果。
    ///
    /// 失败处理：任何一步失败都返回空列表，绝不抛异常打断 UI。
    /// 降级路径：拿不到原生 Cookie 时，调用方改用 yt-dlp 的 --cookies-from-browser
    /// （yt-dlp 原生支持读 Safari / Chrome / Firefox 的 Cookie），功能不中断。
    /// </summary>
    internal static class MacCookieStore
    {
        // ── Objective-C 运行时 ──
        [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_getClass")]
        private static extern IntPtr objc_getClass(string name);

        [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "sel_registerName")]
        private static extern IntPtr sel_registerName(string name);

        [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
        private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector, IntPtr arg);

        [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
        private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector, IntPtr arg1, IntPtr arg2);

        // double 返回值必须用 fpret 变体（arm64 上 objc_msgSend 不能返回浮点）
        [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend_fpret")]
        private static extern double objc_msgSend_fpret(IntPtr receiver, IntPtr selector);

        // ── WebKit 的 block 回调 ──
        // WKHTTPCookieStore:
        //   - (void)getAllCookies:(void (^)(NSArray<NSHTTPCookie *> *))completionHandler;
        //   - (void)getAllCookiesWithCompletionHandler:(void (^)(NSArray<NSHTTPCookie *> *))completionHandler;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void CookieArrayHandler(IntPtr cookies);

        /// <summary>一条 Cookie（对应 NSHTTPCookie）。</summary>
        internal sealed class Cookie
        {
            public string Name;
            public string Value;
            public string Domain;
            public string Path;
            public DateTime? Expires;
            public bool Secure;
            public bool HttpOnly;
        }

        /// <summary>
        /// 从 WebView 的原生视图取回全部 Cookie。
        /// </summary>
        /// <param name="nativeView">Avalonia WebView 控件的 NativeHandle（NSView）。</param>
        public static async Task<List<Cookie>> GetAllCookiesAsync(IntPtr nativeView)
        {
            var result = new List<Cookie>();
            if (nativeView == IntPtr.Zero) return result;

            try
            {
                var webView = FindWebKitWebView(nativeView);
                if (webView == IntPtr.Zero) return result;

                var configuration = Call(webView, "configuration");
                if (configuration == IntPtr.Zero) return result;

                var dataStore = Call(configuration, "websiteDataStore");
                if (dataStore == IntPtr.Zero) return result;

                var cookieStore = Call(dataStore, "httpCookieStore");
                if (cookieStore == IntPtr.Zero) return result;

                var tcs = new TaskCompletionSource<List<Cookie>>(TaskCreationOptions.RunContinuationsAsynchronously);

                // block 必须被 GC 保持存活直到回调触发，否则会被回收导致崩溃
                CookieArrayHandler handler = cookies => tcs.TrySetResult(ParseCookies(cookies));
                var keepAlive = GCHandle.Alloc(handler);

                try
                {
                    var blockPtr = Marshal.GetFunctionPointerForDelegate(handler);
                    // 优先用新签名；老版本 WebKit 用 getAllCookies:
                    var invoked = false;
                    foreach (var selector in new[]
                    {
                        "getAllCookiesWithCompletionHandler:", "getAllCookies:"
                    })
                    {
                        try
                        {
                            objc_msgSend(cookieStore, sel_registerName(selector), blockPtr);
                            invoked = true;
                            break;
                        }
                        catch
                        {
                            // 换下一个选择器
                        }
                    }

                    if (!invoked) return result;

                    var completed = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(6))).ConfigureAwait(false);
                    if (completed != tcs.Task) return result;
                    return await tcs.Task.ConfigureAwait(false);
                }
                finally
                {
                    keepAlive.Free();
                }
            }
            catch
            {
                return result;
            }
        }

        /// <summary>
        /// 在视图树里找到真正的 WKWebView。
        /// Avalonia 给的 NativeHandle 通常是承载 WKWebView 的 NSView，需要往下找一层。
        /// </summary>
        private static IntPtr FindWebKitWebView(IntPtr view)
        {
            if (view == IntPtr.Zero) return IntPtr.Zero;

            try
            {
                var name = ReadClassName(view);
                if (name != null && name.IndexOf("WKWebView", StringComparison.Ordinal) >= 0)
                    return view;

                var count = (int)Call(view, "subviews", 0);
                // 限制深度，避免异常结构导致死循环
                var found = FindWebKitWebView(view, count, 0);
                return found;
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        private static IntPtr FindWebKitWebView(IntPtr parent, int childCount, int depth)
        {
            if (depth > 4) return IntPtr.Zero;

            for (var i = 0; i < childCount; i++)
            {
                var child = Call(parent, "subviews", i);
                if (child == IntPtr.Zero) continue;

                try
                {
                    var name = ReadClassName(child);
                    if (name != null && name.IndexOf("WKWebView", StringComparison.Ordinal) >= 0)
                        return child;

                    var subCount = (int)Call(child, "subviews", 0);
                    var deep = FindWebKitWebView(child, subCount, depth + 1);
                    if (deep != IntPtr.Zero) return deep;
                }
                catch { /* 单个分支失败继续找下一个 */ }
            }

            return IntPtr.Zero;
        }

        /// <summary>读取 Objective-C 对象的类名。</summary>
        private static string ReadClassName(IntPtr obj)
        {
            try
            {
                var cls = objc_msgSend(obj, sel_registerName("class"), IntPtr.Zero);
                if (cls == IntPtr.Zero) return null;
                var namePtr = objc_msgSend(cls, sel_registerName("className"), IntPtr.Zero);
                return namePtr == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(namePtr);
            }
            catch { return null; }
        }

        /// <summary>把 NSArray&lt;NSHTTPCookie *&gt; 解析成 C# 列表。</summary>
        private static List<Cookie> ParseCookies(IntPtr array)
        {
            var list = new List<Cookie>();
            if (array == IntPtr.Zero) return list;

            try
            {
                var count = (int)Call(array, "count", 0);
                for (var i = 0; i < count; i++)
                {
                    var obj = Call(array, "objectAtIndex:", i);
                    if (obj == IntPtr.Zero) continue;

                    var c = new Cookie
                    {
                        Name = ReadString(obj, "name"),
                        Value = ReadString(obj, "value"),
                        Domain = ReadString(obj, "domain"),
                        Path = ReadString(obj, "path")
                    };

                    if (string.IsNullOrEmpty(c.Name)) continue;

                    // 过期时间：NSDate → double（秒，自 2001-01-01 起）
                    try
                    {
                        var date = Call(obj, "expiresDate", 0);
                        if (date != IntPtr.Zero)
                        {
                            var seconds = objc_msgSend_fpret(date, sel_registerName("timeIntervalSinceReferenceDate"));
                            if (seconds > 0)
                            {
                                // 2001-01-01 是 Cocoa 的参考纪元
                                var epoch = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                                c.Expires = epoch.AddSeconds(seconds).ToLocalTime();
                            }
                        }
                    }
                    catch { /* 过期时间读不到不影响使用 */ }

                    try
                    {
                        c.Secure = Call(obj, "isSecure", 0) != IntPtr.Zero;
                        c.HttpOnly = Call(obj, "isHTTPOnly", 0) != IntPtr.Zero;
                    }
                    catch { /* 标志位读不到用默认值 */ }

                    list.Add(c);
                }
            }
            catch { /* 解析失败返回已收集的部分 */ }

            return list;
        }

        /// <summary>
        /// 读取 NSString 的内容。
        /// 注意：NSString 不是 C 字符串，不能直接 Marshal.PtrToStringUTF8，
        /// 必须先取它的 UTF8String（C 字符串）指针再转。
        /// </summary>
        private static string ReadString(IntPtr obj, string selector)
        {
            try
            {
                var nsString = Call(obj, selector, 0);
                if (nsString == IntPtr.Zero) return null;

                var cString = objc_msgSend(nsString, sel_registerName("UTF8String"), IntPtr.Zero);
                if (cString == IntPtr.Zero) return null;

                return Marshal.PtrToStringUTF8(cString);
            }
            catch { return null; }
        }

        /// <summary>调用无参 selector，返回对象指针。</summary>
        private static IntPtr Call(IntPtr obj, string selector)
            => objc_msgSend(obj, sel_registerName(selector), IntPtr.Zero);

        /// <summary>调用带一个整型参数的 selector，返回对象指针。</summary>
        private static IntPtr Call(IntPtr obj, string selector, int index)
            => objc_msgSend(obj, sel_registerName(selector), (IntPtr)index);
    }
}
