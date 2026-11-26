using System;
using System.IO;

namespace SqlTextComplete.Ssms.Infrastructure
{
    /// <summary>
    /// Log local mínimo em %LOCALAPPDATA%\SqlTextComplete\log.txt (máx. ~1 MB, rotaciona).
    /// Nunca registre strings de conexão, senhas ou tokens aqui.
    /// </summary>
    internal static class Log
    {
        private const long MaxBytes = 1024 * 1024;
        private static readonly object Gate = new object();
        private static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SqlTextComplete");

        public static string FilePath => Path.Combine(Dir, "log.txt");

        public static void Info(string message) => Write("INFO", message);

        public static void Error(string context, Exception ex) =>
            Write("ERRO", context + ": " + ex.GetType().Name + ": " + ex.Message + Environment.NewLine + ex.StackTrace);

        private static void Write(string level, string message)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Dir);
                    var path = FilePath;
                    var fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > MaxBytes)
                    {
                        var old = path + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(path, old);
                    }
                    File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
                }
            }
            catch
            {
                // log nunca pode derrubar o editor
            }
        }
    }
}
