namespace PvzFusionLocalizer.Models;

public enum LogLevel
{
    Info,
    Warning,
    Error
}

public sealed record LogLine(DateTime Time, LogLevel Level, string Text);

public static class LogLevelClassifier
{
    public static LogLevel Classify(string? text, bool isStdErr = false)
    {
        if (isStdErr)
        {
            return LogLevel.Error;
        }

        if (string.IsNullOrEmpty(text))
        {
            return LogLevel.Info;
        }

        if (text.Contains("error", StringComparison.OrdinalIgnoreCase)
            || text.Contains("fail", StringComparison.OrdinalIgnoreCase)
            || text.Contains("exception", StringComparison.OrdinalIgnoreCase))
        {
            return LogLevel.Error;
        }

        if (text.Contains("warn", StringComparison.OrdinalIgnoreCase))
        {
            return LogLevel.Warning;
        }

        return LogLevel.Info;
    }
}
