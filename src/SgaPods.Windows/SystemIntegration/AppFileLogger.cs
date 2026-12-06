using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SgaPods.Windows.SystemIntegration;

public static class AppFileLogger
{
    private const long MaxLogBytes = 512 * 1024;
    private static readonly object Sync = new();
    private static readonly string LogDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SgaPods",
        "logs");
    private static readonly string LogPath = Path.Combine(LogDir, "sgapods.log");
    private static readonly string ArchivePath = Path.Combine(LogDir, "sgapods.log.1");

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

    public static string LogDirectoryPath => LogDir;

    public static void Info(string message) => WriteLine("INFO", message, null);

    public static void Error(string message, Exception? ex = null) => WriteLine("ERROR", message, ex);

    public static void TrimWorkingSet()
    {
        try
        {
            using Process current = Process.GetCurrentProcess();
            _ = SetProcessWorkingSetSize(current.Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch
        {
            // Ignore working-set trim restrictions
        }
    }

    private static void WriteLine(string level, string message, Exception? ex)
    {
        lock (Sync)
        {
            try
            {
                Directory.CreateDirectory(LogDir);

                if (File.Exists(LogPath) && new FileInfo(LogPath).Length >= MaxLogBytes)
                {
                    if (File.Exists(ArchivePath))
                    {
                        File.Delete(ArchivePath);
                    }
                    File.Move(LogPath, ArchivePath, overwrite: true);
                }

                var sb = new StringBuilder()
                    .Append('[')
                    .Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                    .Append("] [")
                    .Append(level)
                    .Append("] ")
                    .AppendLine(message);

                if (ex is not null)
                {
                    sb.AppendLine(ex.ToString());
                }

                File.AppendAllText(LogPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch
            {
                // Logging must never crash the application
            }
        }
    }
}
