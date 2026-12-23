namespace Anchor.Infrastructure.Logging;

/// <summary>
/// A small local diagnostic log. Callers must never pass note text or window titles.
/// Only exception types and stack traces are written, because messages can contain file names or content.
/// </summary>
public sealed class FileLog(string folder)
{
    private const long MaxBytes = 512 * 1024;
    private readonly Lock _gate = new();
    private readonly string _path = Path.Combine(folder, "anchor.log");

    public void Info(string message) => Write("INFO", message);

    public void Error(string what, Exception e) => Write("ERROR", $"{what}: {Describe(e)}{Environment.NewLine}{e.StackTrace}");

    private static string Describe(Exception e) => $"{e.GetType().Name} 0x{e.HResult:X8}{(e.InnerException is { } i ? " <- " + Describe(i) : "")}";

    private void Write(string level, string message)
    {
        try
        {
            lock (_gate)
            {
                if (File.Exists(_path) && new FileInfo(_path).Length > MaxBytes) File.Move(_path, _path + ".old", true);
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* logging must never break the app */ }
    }
}
