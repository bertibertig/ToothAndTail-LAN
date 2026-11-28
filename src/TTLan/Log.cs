using System;
using System.IO;

namespace TTLan
{
    /// <summary>Simple log to TTLan.log next to the game exe plus the console.</summary>
    internal static class Log
    {
        private static readonly object Lock = new object();
        private static StreamWriter _writer;

        public static void Init(string directory)
        {
            try
            {
                string name = "TTLan.log";
                string instance = LanConfig.InstanceTag;
                if (!string.IsNullOrEmpty(instance))
                {
                    name = "TTLan-" + instance + ".log";
                }
                _writer = new StreamWriter(Path.Combine(directory, name), append: false) { AutoFlush = true };
            }
            catch (Exception)
            {
                _writer = null;
            }
        }

        public static void Info(string format, params object[] args) => Write("INFO", format, args);

        public static void Warn(string format, params object[] args) => Write("WARN", format, args);

        public static void Error(string format, params object[] args) => Write("ERROR", format, args);

        private static void Write(string level, string format, object[] args)
        {
            string text;
            try
            {
                text = args == null || args.Length == 0 ? format : string.Format(format, args);
            }
            catch (FormatException)
            {
                text = format;
            }
            string line = $"[{DateTime.Now:HH:mm:ss.fff}] [TTLan] {level}: {text}";
            lock (Lock)
            {
                try
                {
                    Console.WriteLine(line);
                    _writer?.WriteLine(line);
                }
                catch (Exception)
                {
                    // logging must never break the game
                }
            }
        }
    }
}
