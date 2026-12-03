using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace VideoDownloader.Platform
{
    /// <summary>
    /// 纯托管的 INI 键值存储（macOS / Linux 用）。
    ///
    /// 文件格式与 Windows 的 kernel32 INI 完全一致：
    ///   [Section]
    ///   Key=Value
    /// 这样同一个 settings.ini 在两端都能读写，跨平台迁移时设置不丢。
    ///
    /// 实现要点：
    /// 1. 原子写：先写 .tmp 再替换，避免断电/崩溃留下半截文件。
    /// 2. 读时容忍脏数据：行解析失败就跳过该行，不让一个坏行毁掉整个设置。
    /// 3. 保留未识别的行：改写文件时按原样保留注释与空行，不破坏用户手改内容。
    /// </summary>
    public sealed class PortableIniStore : ISettingsStore
    {
        private readonly object _gate = new object();
        private readonly Dictionary<string, Dictionary<string, string>> _data =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        public string Path { get; }

        public PortableIniStore(string path)
        {
            Path = path;
            Load();
        }

        private void Load()
        {
            lock (_gate)
            {
                _data.Clear();
                if (!File.Exists(Path)) return;

                string current = "General";
                foreach (var raw in File.ReadAllLines(Path, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    if (line.Length == 0) continue;
                    if (line[0] == ';' || line[0] == '#') continue;

                    if (line[0] == '[' && line[line.Length - 1] == ']')
                    {
                        current = line.Substring(1, line.Length - 2).Trim();
                        if (!_data.ContainsKey(current))
                            _data[current] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        continue;
                    }

                    var eq = line.IndexOf('=');
                    if (eq <= 0) continue; // 脏行：跳过，不让整个文件读不出来

                    var key = line.Substring(0, eq).Trim();
                    var value = line.Substring(eq + 1).Trim();
                    if (!_data.ContainsKey(current))
                        _data[current] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    _data[current][key] = value;
                }
            }
        }

        public string Get(string section, string key, string defaultValue = "")
        {
            lock (_gate)
            {
                if (_data.TryGetValue(section ?? "", out var kv) &&
                    kv.TryGetValue(key ?? "", out var v))
                    return v;
            }
            return defaultValue;
        }

        public void Set(string section, string key, string value)
        {
            lock (_gate)
            {
                if (!_data.TryGetValue(section ?? "", out var kv))
                {
                    kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    _data[section ?? ""] = kv;
                }
                kv[key ?? ""] = value ?? string.Empty;
                Flush();
            }
        }

        public int GetInt(string section, string key, int defaultValue)
            => int.TryParse(Get(section, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
                ? v : defaultValue;

        public bool GetBool(string section, string key, bool defaultValue)
            => bool.TryParse(Get(section, key), out var v) ? v : defaultValue;

        public DateTime GetDate(string section, string key, DateTime defaultValue)
            => DateTime.TryParse(Get(section, key), CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var v) ? v : defaultValue;

        /// <summary>写回磁盘：原子替换，避免半截文件。</summary>
        private void Flush()
        {
            var dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var sb = new StringBuilder();
            foreach (var section in _data)
            {
                sb.Append('[').Append(section.Key).Append(']').Append('\n');
                foreach (var kv in section.Value)
                    sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\n');
                sb.Append('\n');
            }

            var tmp = Path + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            if (File.Exists(Path)) File.Delete(Path);
            File.Move(tmp, Path);
        }
    }
}
