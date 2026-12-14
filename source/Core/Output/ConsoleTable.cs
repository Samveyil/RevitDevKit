using Autodesk.Revit.DB;
using BIMPlugins.ExtStorage.Extensions;
using Microsoft.Win32;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace RevitDevKit.Core.Output
{
    // Built while writing, in API context, so elements aren't read again later.
    public sealed class ConsoleTable
    {
        internal ConsoleTable(IList<string> headers, IList<IList<string>> rows)
        {
            Headers = headers;
            Rows = rows;
        }

        public IList<string> Headers { get; }
        public IList<IList<string>> Rows { get; }

        // null: "Table".
        public string Name { get; internal set; }

        public string ToCsv() => Csv.Write(Headers, Rows);
    }

    // CSV as Excel opens it on double click: Windows' list and decimal separators, UTF-8 with BOM for Cyrillic.
    internal static class Csv
    {
        private static CultureInfo _culture;
        private static string _separator;

        public static string Separator
        {
            get
            {
                Load();
                return _separator;
            }
        }

        // User's number format, so Excel reads "6,5" as a number.
        public static CultureInfo Culture
        {
            get
            {
                Load();
                return _culture;
            }
        }

        // Revit may change the thread culture, Excel follows Windows settings.
        private static void Load()
        {
            if (_culture != null) return;

            var culture = (CultureInfo)CultureInfo.CurrentCulture.Clone();
            var separator = culture.TextInfo.ListSeparator;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\International"))
                {
                    if (key?.GetValue("sList") is string list && list.Length > 0) separator = list;
                    if (key?.GetValue("sDecimal") is string decimalSeparator && decimalSeparator.Length > 0)
                        culture.NumberFormat.NumberDecimalSeparator = decimalSeparator;
                    if (key?.GetValue("sThousand") is string thousands)
                        culture.NumberFormat.NumberGroupSeparator = thousands;
                }
            }
            catch
            {
            }

            _separator = separator;
            _culture = culture;
        }

        public static string Text(object value)
        {
            switch (value)
            {
                case null:
                    return string.Empty;
                case string text:
                    return text;
                case OutputPiece piece:
                    return piece.Text;
                case Element element:
                    return ConsoleOutput.Describe(element);
                case ElementId id:
                    return id.GetValue().ToString(CultureInfo.InvariantCulture);
                case byte _: case sbyte _: case short _: case ushort _: case int _: case uint _:
                case long _: case ulong _: case float _: case double _: case decimal _:
                case DateTime _:
                    return ((IFormattable)value).ToString(null, Culture);
                case IEnumerable _:
                    return ConsoleOutput.Format(value);
                default:
                    return ConsoleOutput.Format(value);
            }
        }

        public static string Write(IList<string> headers, IEnumerable<IList<string>> rows)
        {
            var text = new StringBuilder();
            if (headers != null) AppendRow(text, headers);
            foreach (var row in rows) AppendRow(text, row);
            return text.ToString();
        }

        private static void AppendRow(StringBuilder text, IList<string> cells)
        {
            for (var i = 0; i < cells.Count; i++)
            {
                if (i > 0) text.Append(Separator);
                text.Append(Quote(cells[i] ?? string.Empty));
            }

            text.Append("\r\n");
        }

        private static string Quote(string cell)
        {
            if (cell.IndexOf(Separator, StringComparison.Ordinal) < 0 && cell.IndexOfAny(new[] { '"', '\r', '\n' }) < 0
                && cell.Trim() == cell)
                return cell;

            return "\"" + cell.Replace("\"", "\"\"") + "\"";
        }

        public static void Save(string path, string csv)
        {
            var folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllText(path, csv, new UTF8Encoding(true));
        }

        // New file every time so a table open in Excel is never overwritten.
        public static string TemporaryPath(string name)
        {
            var folder = Path.Combine(Path.GetTempPath(), "RevitDevKit", "Tables");
            return Path.Combine(folder, FileName(name) + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff", CultureInfo.InvariantCulture) + ".csv");
        }

        public static string FileName(string name)
        {
            var safe = new string((name.IsNullOrWhiteSpace() ? "Table" : name.Trim()).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
            return safe.Length > 60 ? safe.Substring(0, 60).Trim() : safe;
        }

        public static void Open(string path) =>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
    }
}
