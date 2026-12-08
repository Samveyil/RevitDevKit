using BIMPlugins.ExtStorage.Extensions;
using RevitDevKit.Core.Show;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RevitDevKit.Localization;

namespace RevitDevKit.Core.Output
{
    public enum LogLevel
    {
        Info,
        Success,
        Warning,
        Error,
        Debug,
        System
    }

    public sealed class LogChunkEventArgs : EventArgs
    {
        public LogChunkEventArgs(string text, LogLevel level, bool wrappable = false)
        {
            Text = text;
            Level = level;
            Timestamp = DateTime.Now;
            Wrappable = wrappable;
        }

        internal LogChunkEventArgs(string text, LogLevel level, string copyText, string toolTip) : this(text, level)
        {
            CopyText = copyText;
            ToolTip = toolTip;
        }

        public string Text { get; }
        public LogLevel Level { get; }
        public DateTime Timestamp { get; }

        // Prose a narrow console may wrap at word boundaries, not a table whose columns must stay.
        public bool Wrappable { get; }

        // A table cell as it is copied: the whole value, padded to the column's widest whole value, so a copied
        // table keeps its columns even where the console cuts them.
        public string CopyText { get; }

        // A table cell cut to fit its column: the whole value, shown when the mouse is over it.
        public string ToolTip { get; }
    }

    public static class ConsoleText
    {
        // Wraps one line at spaces so no piece is longer than width; the pieces after the first keep the line's
        // own indent. A word longer than width stays whole, and punctuation set apart by a space ("другую .")
        // stays with the word before it. Width 0 or less: the line as it is.
        public static IEnumerable<string> Wrap(string line, int width)
        {
            if (line == null || width <= 0 || line.Length <= width)
            {
                yield return line;
                yield break;
            }

            var indent = line.Substring(0, line.Length - line.TrimStart(' ').Length);
            var current = new StringBuilder(indent);
            var empty = true;
            // Punctuation set apart by a space is one word with the word before it, so it moves along.
            var words = new List<string>();
            foreach (var token in line.Substring(indent.Length).Split(' '))
            {
                if (token.Length == 0) continue;
                if (words.Count > 0 && token.All(char.IsPunctuation)) words[words.Count - 1] += " " + token;
                else words.Add(token);
            }

            foreach (var word in words)
            {

                if (!empty && current.Length + 1 + word.Length > width)
                {
                    yield return current.ToString();
                    current.Clear().Append(indent);
                    empty = true;
                }

                if (!empty) current.Append(' ');
                current.Append(word);
                empty = false;
            }

            yield return current.ToString();
        }
    }

    public static class ConsoleOutput
    {
        private static readonly object Sync = new object();
        private static TextWriter _originalOut;
        private static TextWriter _originalError;
        private static ConsoleTraceListener _traceListener;
        private static bool _installed;

        public static event EventHandler<LogChunkEventArgs> ChunkWritten;

        public static event EventHandler Cleared;

        public static void Install()
        {
            lock (Sync)
            {
                if (_installed)
                {
                    EnsureTraceListener();
                    return;
                }

                _originalOut = Console.Out;
                _originalError = Console.Error;

                Console.SetOut(new RedirectingWriter(LogLevel.Info, _originalOut));
                Console.SetError(new RedirectingWriter(LogLevel.Error, _originalError));

                _traceListener = new ConsoleTraceListener();
                Trace.Listeners.Add(_traceListener);

                _installed = true;
            }
        }

        // Trace.Listeners is process-wide and other add-ins may clear it after start-up;
        // without our listener Debug.WriteLine silently stops reaching the console.
        public static void EnsureTraceListener()
        {
            lock (Sync)
            {
                if (!_installed || _traceListener == null) return;
                if (Trace.Listeners.Contains(_traceListener)) return;

                Trace.Listeners.Add(_traceListener);
                Debug(ConsoleStrings.TraceRestored);
            }
        }

        public static void Uninstall()
        {
            lock (Sync)
            {
                if (!_installed) return;

                if (_originalOut != null) Console.SetOut(_originalOut);
                if (_originalError != null) Console.SetError(_originalError);
                if (_traceListener != null) Trace.Listeners.Remove(_traceListener);

                _traceListener = null;
                _installed = false;
            }
        }

        public static void Write(string text, LogLevel level = LogLevel.Info)
        {
            if (text.IsNullOrEmpty())
                return;
            
            ChunkWritten?.Invoke(null, new LogChunkEventArgs(text, level));
        }

        // A piece of a table: what the console shows, what is copied instead, and a tooltip for a cut cell.
        internal static void WriteCell(string text, string copyText, string toolTip = null, LogLevel level = LogLevel.Info)
        {
            if (text.IsNullOrEmpty() && copyText.IsNullOrEmpty())
                return;

            ChunkWritten?.Invoke(null, new LogChunkEventArgs(text ?? string.Empty, level, copyText, toolTip));
        }

        public static void WriteLine(string text = "", LogLevel level = LogLevel.Info)
        {
            Write((text ?? string.Empty) + Environment.NewLine, level);
        }

        // Text a narrow console may wrap: the script editor's wraps it, the dockable pane does not.
        public static void WriteWrapped(string text, LogLevel level = LogLevel.Info)
        {
            if (text.IsNullOrEmpty())
                return;

            if (!text.EndsWith("\n")) text += Environment.NewLine;
            ChunkWritten?.Invoke(null, new LogChunkEventArgs(text, level, wrappable: true));
        }

        public static void WriteObject(object value, LogLevel level = LogLevel.Info)
        {
            WriteLine(Format(value), level);
        }

        public static void Info(string text) => WriteLine(text, LogLevel.Info);
        public static void Success(string text) => WriteLine(text, LogLevel.Success);
        public static void Warning(string text) => WriteLine(text, LogLevel.Warning);
        public static void Error(string text) => WriteLine(text, LogLevel.Error);
        public static void Debug(string text) => WriteLine(text, LogLevel.Debug);
        public static void System(string text) => WriteLine(text, LogLevel.System);

        public static void Banner(string text)
        {
            var pad = Math.Max(3, 58 - text.Length);
            WriteLine("── " + text + " " + new string('─', pad), LogLevel.System);
        }

        public static void Exception(Exception ex, string prefix = null)
        {
            if (ex == null)
                return;
            
            if (!prefix.IsNullOrEmpty())
                WriteLine(prefix, LogLevel.Error);

            var current = ex;
            var depth = 0;
            while (current != null)
            {
                var indent = new string(' ', depth * 2);
                WriteLine(indent + current.GetType().FullName + ": " + current.Message, LogLevel.Error);

                if (!current.StackTrace.IsNullOrEmpty())
                {
                    var lines = current.StackTrace.Split('\n');
                    foreach (var line in lines)
                        WriteLine(indent + "  " + line.TrimEnd('\r'), LogLevel.Debug);
                }

                current = current.InnerException;
                depth++;
                if (current != null)
                    WriteLine(new string(' ', depth * 2) + ConsoleStrings.InnerException, LogLevel.Error);
            }
        }

        public static void Clear() => Cleared?.Invoke(null, EventArgs.Empty);

        public static string Format(object value)
        {
            if (value == null)
                return "null";

            var asString = value as string;
            if (asString != null)
                return asString;

            var enumerable = value as System.Collections.IEnumerable;
            if (enumerable != null)
            {
                var sb = new StringBuilder();
                var count = 0;
                sb.Append("[");
                foreach (var item in enumerable)
                {
                    if (count >= 200)
                    {
                        sb.Append(string.Format(ConsoleStrings.FirstItemsShown, 200));
                        break;
                    }

                    if (count > 0)
                        sb.Append(", ");

                    sb.Append(Format(item));
                    count++;
                }
                sb.Append("]");
                return sb.ToString();
            }

            var formattable = value as IFormattable;
            if (formattable != null)
                return formattable.ToString(null, CultureInfo.InvariantCulture);

            return value.ToString();
        }

        private sealed class RedirectingWriter(LogLevel level, TextWriter passthrough) : TextWriter
        {
            private readonly LogLevel _level = level;
            private readonly TextWriter _passthrough = passthrough;

            public override Encoding Encoding { get { return Encoding.UTF8; } }

            public override void Write(char value) => Write(value.ToString());
            public override void Write(string value)
            {
                if (value.IsNullOrEmpty()) return;
                ConsoleOutput.Write(value, _level);

                try
                {
                    if (_passthrough != null)
                        _passthrough.Write(value);
                }
                catch { }
            }

            public override void WriteLine(string value) => Write((value ?? string.Empty) + Environment.NewLine);
            public override void WriteLine() => Write(Environment.NewLine);
        }

        // Debug.WriteLine(object) gets the object itself here: geometry is drawn on the views (TraceShow), the rest is text.
        private sealed class ConsoleTraceListener : TraceListener
        {
            public override void Write(string message) => ConsoleOutput.Write(message, LogLevel.Debug);

            public override void WriteLine(string message) => ConsoleOutput.WriteLine(message, LogLevel.Debug);

            public override void Write(object o)
            {
                if (!TraceShow.TryShow(o, null)) base.Write(o);
            }

            public override void Write(object o, string category)
            {
                if (!TraceShow.TryShow(o, category)) base.Write(o, category);
            }

            public override void WriteLine(object o)
            {
                if (!TraceShow.TryShow(o, null)) base.WriteLine(o);
            }

            public override void WriteLine(object o, string category)
            {
                if (!TraceShow.TryShow(o, category)) base.WriteLine(o, category);
            }
        }
    }
}
