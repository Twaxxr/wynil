using System.Text.Json;

namespace Wynil.Core.Logging;

public static class AppLog
{
    private const long MaximumBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();

    public static void Write(string eventName, object? data = null)
    {
        try
        {
            var line = JsonSerializer.Serialize(new { timestamp = DateTimeOffset.Now, eventName, data });
            lock (Gate)
            {
                Directory.CreateDirectory(WynilPaths.Logs);
                var path = Path.Combine(WynilPaths.Logs, "wynil.jsonl");
                if (File.Exists(path) && new FileInfo(path).Length > MaximumBytes)
                    File.Move(path, Path.Combine(WynilPaths.Logs, "wynil.previous.jsonl"), true);
                File.AppendAllText(path, line + Environment.NewLine);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static void Error(string eventName, Exception exception) =>
        Write(eventName, new { error = exception.GetBaseException().Message, type = exception.GetType().Name, detail = exception.ToString() });
}
