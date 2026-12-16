using Autodesk.Revit.DB;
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

        internal LogChunkEventArgs(string text, LogLevel level, string copyText, string toolTip, ElementLink link = null, bool wrappable = false) : this(text, level, wrappable)
        {
            CopyText = copyText;
            ToolTip = toolTip;
            Link = link;
        }

        public string Text { get; }
        public LogLevel Level { get; }
        public DateTime Timestamp { get; }

        // Prose that may wrap, unlike a table.
        public bool Wrappable { get; }

        // Whole value padded to the column, so a copied table keeps its columns where the console cuts them.
        public string CopyText { get; }

        // Full value of a cut cell.
        public string ToolTip { get; }

        public ElementLink Link { get; }

        public ConsoleTable Table { get; internal set; }
    }

    internal readonly struct OutputPiece(string text, ElementLink link = null)
    {
        public string Text { get; } = text;
        public ElementLink Link { get; } = link;
    }

    public static class ConsoleText
    {
        // Slices add up to the line, so it copies whole. Detached punctuation stays with the previous word.
        public static IEnumerable<string> Slice(string line, int width)
        {
            var indent = IndentOf(line);
            var start = 0;
            while (line.Length - start > width - (start == 0 ? 0 : indent))
            {
                // A long name is cut rather than left alone on the next line
                var first = start + width / 2;
                var limit = start + Math.Max(10, width - (start == 0 ? 0 : indent));
                if (limit >= line.Length) break;

                var end = limit;
                for (var i = limit; i > first; i--)
                {
                    if (line[i] != ' ' || IsPunctuation(line, i + 1)) continue;
                    end = i + 1;
                    break;
                }

                yield return line.Substring(start, end - start);
                start = end;
            }

            if (start < line.Length || start == 0) yield return line.Substring(start);
        }

        public static int IndentOf(string line) => line.Length - line.TrimStart(' ').Length;

        private static bool IsPunctuation(string line, int start)
        {
            var end = line.IndexOf(' ', start);
            if (end < 0) end = line.Length;
            for (var i = start; i < end; i++)
                if (!char.IsPunctuation(line[i])) return false;
            return end > start;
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

        // Per thread.
        [ThreadStatic] private static ConsoleTable _table;

        internal static IDisposable BeginTable(ConsoleTable table)
        {
            var previous = _table;
            _table = table;
            return new TableScope(previous);
        }

        private sealed class TableScope(ConsoleTable previous) : IDisposable
        {
            public void Dispose() => _table = previous;
        }

        private static void Raise(LogChunkEventArgs chunk)
        {
            chunk.Table = _table;
            ChunkWritten?.Invoke(null, chunk);
        }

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

        // Trace.Listeners is process-wide and other add-ins may clear it, then Debug.WriteLine stops reaching us.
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
            
            Raise(new LogChunkEventArgs(text, level));
        }

        internal static void WriteCell(string text, string copyText, string toolTip = null, LogLevel level = LogLevel.Info, ElementLink link = null)
        {
            if (text.IsNullOrEmpty() && copyText.IsNullOrEmpty())
                return;

            Raise(new LogChunkEventArgs(text ?? string.Empty, level, copyText, toolTip, link));
        }

        internal static void WriteLink(string text, ElementLink link, LogLevel level = LogLevel.Info)
        {
            if (text.IsNullOrEmpty()) return;
            if (link == null)
            {
                Write(text, level);
                return;
            }

            Raise(new LogChunkEventArgs(text, level, null, null, link));
        }

        public static void WriteLine(string text = "", LogLevel level = LogLevel.Info)
        {
            Write((text ?? string.Empty) + Environment.NewLine, level);
        }

        // Script Editor's console wraps it, the pane doesn't.
        public static void WriteWrapped(string text, LogLevel level = LogLevel.Info)
        {
            if (text.IsNullOrEmpty())
                return;

            if (!text.EndsWith("\n")) text += Environment.NewLine;
            Raise(new LogChunkEventArgs(text, level, wrappable: true));
        }

        internal static void WriteWrapped(IEnumerable<OutputPiece> pieces, LogLevel level)
        {
            foreach (var piece in pieces)
                Raise(new LogChunkEventArgs(piece.Text, level, null, null, piece.Link, wrappable: true));
        }

        public static void WriteObject(object value, LogLevel level = LogLevel.Info)
        {
            foreach (var piece in Pieces(value))
                WriteLink(piece.Text, piece.Link, level);
            WriteLine(string.Empty, level);
        }

        public static void Info(string text) => WriteLine(text, LogLevel.Info);
        public static void Success(string text) => WriteLine(text, LogLevel.Success);
        public static void Warning(string text) => WriteLine(text, LogLevel.Warning);
        public static void Error(string text) => WriteLine(text, LogLevel.Error);
        public static void Debug(string text) => WriteLine(text, LogLevel.Debug);
        public static void System(string text) => WriteLine(text, LogLevel.System);

        public static void Banner(string text) => Banner(new[] { new OutputPiece(text) });

        internal static void Banner(IList<OutputPiece> pieces)
        {
            var length = pieces.Sum(p => p.Text.Length);
            Write("── ", LogLevel.System);
            foreach (var piece in pieces) WriteLink(piece.Text, piece.Link, LogLevel.System);
            WriteLine(" " + new string('─', Math.Max(3, 58 - length)), LogLevel.System);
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

        public static string Format(object value) => string.Concat(Pieces(value).Select(p => p.Text));

        internal static List<OutputPiece> Pieces(object value)
        {
            var pieces = new List<OutputPiece>();
            AddPieces(pieces, value);
            return pieces;
        }

        private static void AddPieces(List<OutputPiece> pieces, object value)
        {
            switch (value)
            {
                case null:
                    pieces.Add(new OutputPiece("null"));
                    return;
                case string text:
                    pieces.Add(new OutputPiece(text));
                    return;
                case OutputPiece piece:
                    pieces.Add(piece);
                    return;
                case Element element:
                    pieces.Add(new OutputPiece(Describe(element), ElementLink.For(element)));
                    return;
                case ElementId id:
                    pieces.Add(id == ElementId.InvalidElementId
                        ? new OutputPiece(id.GetValue().ToString(CultureInfo.InvariantCulture))
                        : new OutputPiece("[" + id.GetValue().ToString(CultureInfo.InvariantCulture) + "]", ElementLink.For(id)));
                    return;
                case System.Collections.IEnumerable enumerable:
                    pieces.Add(new OutputPiece("["));
                    var count = 0;
                    foreach (var item in enumerable)
                    {
                        if (count >= 200)
                        {
                            pieces.Add(new OutputPiece(string.Format(ConsoleStrings.FirstItemsShown, 200)));
                            break;
                        }

                        if (count > 0) pieces.Add(new OutputPiece(", "));
                        AddPieces(pieces, item);
                        count++;
                    }
                    pieces.Add(new OutputPiece("]"));
                    return;
                case IFormattable formattable:
                    pieces.Add(new OutputPiece(formattable.ToString(null, CultureInfo.InvariantCulture)));
                    return;
                default:
                    pieces.Add(new OutputPiece(value.ToString()));
                    return;
            }
        }

        // "Wall (Walls): Basic Wall 200 [123456]"
        internal static string Describe(Element element)
        {
            string id, name = null, category = null;
            try
            {
                id = element.Id.GetValue().ToString(CultureInfo.InvariantCulture);
            }
            catch
            {
                return element.GetType().Name; // deleted, or from a closed document
            }

            try { category = element.Category?.Name; } catch { }
            try
            {
                name = element is FamilyInstance instance && instance.Symbol != null
                    ? instance.Symbol.FamilyName + " / " + instance.Name
                    : element.Name;
            }
            catch { }

            var text = new StringBuilder(element.GetType().Name);
            if (!category.IsNullOrEmpty()) text.Append(" (").Append(category).Append(')');
            if (!name.IsNullOrEmpty()) text.Append(": ").Append(name);
            return text.Append(" [").Append(id).Append(']').ToString();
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

        // Geometry gets drawn on the views (TraceShow), the rest is text.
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
