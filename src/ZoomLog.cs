using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx.Logging;

namespace AVProZoomIL2CPP
{
    /// <summary>
    /// Crash-proof file logger with fallbacks. Never throws into the game.
    /// </summary>
    internal sealed class ZoomLog
    {
        private const long MaxLogBytes = 2 * 1024 * 1024;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly ManualLogSource _bepLog;
        private readonly object _lock = new object();
        private string _filePath;
        private bool _resolved;

        public ZoomLog(ManualLogSource bepLog)
        {
            _bepLog = bepLog;
            lock (_lock)
            {
                EnsureFile();
            }
        }

        public string FilePath
        {
            get
            {
                lock (_lock)
                {
                    EnsureFile();
                    return _filePath;
                }
            }
        }

        public void Info(string message) { Write("INFO", message, true); }
        public void Warn(string message) { Write("WARN", message, true); }
        public void Error(string message) { Write("ERROR", message, true); }
        public void Verbose(string message) { Write("DEBUG", message, false); }

        private void Write(string level, string message, bool mirror)
        {
            string line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] [" + level + "] " + message;
            lock (_lock)
            {
                try
                {
                    if (_filePath == null)
                    {
                        EnsureFile();
                    }
                    if (_filePath != null)
                    {
                        File.AppendAllText(_filePath, line + "\n", Utf8NoBom);
                    }
                }
                catch
                {
                    _filePath = null;
                    _resolved = false;
                }
            }

            if (mirror && _bepLog != null)
            {
                try
                {
                    if (level == "ERROR") _bepLog.LogError(line);
                    else if (level == "WARN") _bepLog.LogWarning(line);
                    else _bepLog.LogInfo(line);
                }
                catch
                {
                }
            }
        }

        private void EnsureFile()
        {
            if (_resolved && _filePath != null)
            {
                return;
            }
            _resolved = true;
            foreach (string dir in CandidateDirs())
            {
                if (string.IsNullOrEmpty(dir))
                {
                    continue;
                }
                try
                {
                    Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir, "zoom.log");
                    if (File.Exists(path))
                    {
                        FileInfo fi = new FileInfo(path);
                        if (fi.Length > MaxLogBytes)
                        {
                            string old = Path.Combine(dir, "zoom.old.log");
                            try
                            {
                                if (File.Exists(old)) File.Delete(old);
                                File.Move(path, old);
                            }
                            catch
                            {
                            }
                        }
                    }
                    using (FileStream fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    {
                        byte[] header = Utf8NoBom.GetBytes("[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] [INFO] --- log file opened ---\n");
                        fs.Write(header, 0, header.Length);
                    }
                    _filePath = path;
                    return;
                }
                catch
                {
                }
            }
            _filePath = null;
        }

        private static List<string> CandidateDirs()
        {
            List<string> dirs = new List<string>();
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(local))
                {
                    dirs.Add(Path.Combine(local, "AVProZoomIL2CPP"));
                }
            }
            catch
            {
            }
            try
            {
                string temp = Path.GetTempPath();
                if (!string.IsNullOrEmpty(temp))
                {
                    dirs.Add(Path.Combine(temp, "AVProZoomIL2CPP"));
                }
            }
            catch
            {
            }
            try
            {
                string asmPath = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(asmPath))
                {
                    string asmDir = Path.GetDirectoryName(asmPath);
                    if (!string.IsNullOrEmpty(asmDir))
                    {
                        dirs.Add(Path.Combine(asmDir, "logs"));
                    }
                }
            }
            catch
            {
            }
            return dirs;
        }
    }
}
