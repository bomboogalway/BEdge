using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Text;

namespace BEdge.Core
{
    public enum LogLevel { Debug, Info, Success, Warning, Error }

    public sealed class LogEntry
    {
        public DateTime Time { get; set; }
        public LogLevel Level { get; set; }
        public string Message { get; set; }
        public override string ToString() => $"{Time:HH:mm:ss.fff} [{Level.ToString().ToUpperInvariant(),-7}] {Message}";
    }

    /// <summary>Central diagnostic log. Writes to a daily file and, while an operation runs, to its own operation log.</summary>
    public static class LoggingService
    {
        private static readonly object Sync = new object();
        private static string _operationLog;
        public static event Action<LogEntry> EntryWritten;
        public static bool ConsoleEcho { get; set; }
        public static bool Verbose { get; set; }

        public static string DailyLogFile => Path.Combine(KnownPaths.LogsDir, $"BEdge_{DateTime.Now:yyyyMMdd}.log");

        public static void BeginOperationLog(string path)
        {
            lock (Sync) _operationLog = path;
        }

        public static void EndOperationLog()
        {
            lock (Sync) _operationLog = null;
        }

        public static void Debug(string m) => Write(LogLevel.Debug, m);
        public static void Info(string m) => Write(LogLevel.Info, m);
        public static void Success(string m) => Write(LogLevel.Success, m);
        public static void Warn(string m) => Write(LogLevel.Warning, m);
        public static void Error(string m) => Write(LogLevel.Error, m);
        public static void Error(string m, Exception ex) => Write(LogLevel.Error, m + ": " + ex.Message);

        public static void Write(LogLevel level, string message)
        {
            var entry = new LogEntry { Time = DateTime.Now, Level = level, Message = message };
            var line = entry.ToString() + Environment.NewLine;
            lock (Sync)
            {
                try { File.AppendAllText(DailyLogFile, line, Encoding.UTF8); } catch { }
                if (_operationLog != null) { try { File.AppendAllText(_operationLog, line, Encoding.UTF8); } catch { } }
            }
            if (ConsoleEcho && (level != LogLevel.Debug || Verbose))
            {
                try { Console.WriteLine(entry.ToString()); } catch { }
            }
            try { EntryWritten?.Invoke(entry); } catch { }
        }
    }

    public static class JsonUtil
    {
        public static void Save<T>(T obj, string path)
        {
            var ser = new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings
            {
                DateTimeFormat = new System.Runtime.Serialization.DateTimeFormat("yyyy-MM-ddTHH:mm:ss.fffK"),
                UseSimpleDictionaryFormat = true
            });
            var tmp = path + ".tmp";
            using (var fs = File.Create(tmp))
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(fs, Encoding.UTF8, true, true, "  "))
            {
                ser.WriteObject(writer, obj);
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        public static T Load<T>(string path) where T : class
        {
            try
            {
                var ser = new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings
                {
                    DateTimeFormat = new System.Runtime.Serialization.DateTimeFormat("yyyy-MM-ddTHH:mm:ss.fffK"),
                    UseSimpleDictionaryFormat = true
                });
                using var fs = File.OpenRead(path);
                return ser.ReadObject(fs) as T;
            }
            catch { return null; }
        }

        /// <summary>Reflection based writer used for reports (handles plain objects, lists, enums, primitives).</summary>
        public static string Serialize(object obj)
        {
            var sb = new StringBuilder();
            Write(sb, obj, 0);
            return sb.ToString();
        }

        private static void Write(StringBuilder sb, object o, int indent)
        {
            if (o == null) { sb.Append("null"); return; }
            switch (o)
            {
                case string s: sb.Append(Quote(s)); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case DateTime dt: sb.Append(Quote(dt.ToString("o"))); return;
                case TimeSpan ts: sb.Append(ts.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)); return;
                case Enum e: sb.Append(Quote(e.ToString())); return;
                case int or long or short or byte or uint or ulong: sb.Append(Convert.ToString(o, CultureInfo.InvariantCulture)); return;
                case double or float or decimal: sb.Append(Convert.ToDouble(o).ToString("R", CultureInfo.InvariantCulture)); return;
            }
            var pad = new string(' ', (indent + 1) * 2);
            var end = new string(' ', indent * 2);
            if (o is IEnumerable list)
            {
                var items = list.Cast<object>().ToList();
                if (items.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++)
                {
                    sb.Append(pad); Write(sb, items[i], indent + 1);
                    sb.Append(i < items.Count - 1 ? ",\n" : "\n");
                }
                sb.Append(end).Append(']');
                return;
            }
            var props = o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && !p.Name.EndsWith("Text") && p.Name != "Icon")
                .ToList();
            sb.Append("{\n");
            for (int i = 0; i < props.Count; i++)
            {
                object v;
                try { v = props[i].GetValue(o); } catch { v = null; }
                if (v is IEnumerable && !(v is string) && props[i].PropertyType.IsGenericType && props[i].PropertyType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                    v = ((IEnumerable)v).Cast<object>().ToList();
                sb.Append(pad).Append(Quote(ToCamel(props[i].Name))).Append(": ");
                Write(sb, v, indent + 1);
                sb.Append(i < props.Count - 1 ? ",\n" : "\n");
            }
            sb.Append(end).Append('}');
        }

        private static string ToCamel(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);

        public static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c); else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
