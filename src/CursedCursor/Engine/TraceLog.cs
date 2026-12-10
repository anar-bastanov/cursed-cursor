using System.Runtime.CompilerServices;

namespace CursedCursor.Engine;

/// <summary>
/// Diagnostics (run with --trace): the engine's decisions at the screen edges, written to trace.log.
/// <c>TraceLog.Write($"...")</c> only formats the message while tracing is on. Otherwise the call costs a null
/// check, which matters inside the mouse hook (no string building or allocation per mouse event).
/// </summary>
internal static class TraceLog
{
    public static StreamWriter? Writer { get; set; }

    public static void Write(ref Message message)
    {
        var writer = Writer;
        if (writer == null || !message.Enabled) return;
        string text = message.ToStringAndClear();
        lock (writer) writer.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {text}");
    }

    /// <summary>Builds the message only when tracing is on; otherwise the compiler skips every part of it.</summary>
    [InterpolatedStringHandler]
    public ref struct Message
    {
        private DefaultInterpolatedStringHandler _text;
        internal readonly bool Enabled;

        public Message(int literalLength, int formattedCount, out bool enabled)
        {
            Enabled = enabled = Writer != null;
            _text = enabled ? new DefaultInterpolatedStringHandler(literalLength, formattedCount) : default;
        }

        public void AppendLiteral(string value) => _text.AppendLiteral(value);
        public void AppendFormatted<T>(T value) => _text.AppendFormatted(value);
        public void AppendFormatted<T>(T value, string? format) => _text.AppendFormatted(value, format);
        internal string ToStringAndClear() => _text.ToStringAndClear();
    }
}
