using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using BIMPlugins.ExtStorage;
using BIMPlugins.ExtStorage.Extensions;
using RevitDevKit.Core.Output;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RevitDevKit.Localization;

namespace RevitDevKit.Core.Running
{
    // Quiet mode deletes warnings after logging them. Errors are left to Revit.
    public static class FailureLog
    {
        public static IDisposable Watch(bool hideWarnings)
        {
            Autodesk.Revit.ApplicationServices.Application application;
            try { application = RevitAPI.Application; }
            catch { application = null; }

            return application == null ? new Subscription(null, null) : Watch(application, hideWarnings);
        }

        public static IDisposable Watch(Autodesk.Revit.ApplicationServices.Application application, bool hideWarnings)
        {
            EventHandler<FailuresProcessingEventArgs> handler = (s, e) => OnFailures(e.GetFailuresAccessor(), hideWarnings);
            application.FailuresProcessing += handler;
            return new Subscription(application, handler);
        }

        private static void OnFailures(FailuresAccessor accessor, bool hideWarnings)
        {
            try
            {
                var document = accessor.GetDocument();
                var transaction = accessor.GetTransactionName();

                // Like Revit's dialog: repeated failures are one block, elements numbered by occurrence.
                var groups = accessor.GetFailureMessages()
                    .Where(m => m.GetSeverity() != FailureSeverity.None)
                    .GroupBy(m => new { Severity = m.GetSeverity(), Definition = m.GetFailureDefinitionId().Guid, Text = m.GetDescriptionText() })
                    .ToList();

                foreach (var group in groups)
                {
                    var warning = group.Key.Severity == FailureSeverity.Warning;
                    var hidden = hideWarnings && warning;
                    var occurrences = group
                        .Select(m => (IList<OutputPiece>)m.GetFailingElementIds().Select(id => Describe(document, id)).ToList())
                        .ToList();

                    ConsoleOutput.WriteWrapped(Format(warning, transaction, group.Key.Text, occurrences, hidden),
                        warning ? LogLevel.Warning : LogLevel.Error);

                    if (hidden)
                    {
                        foreach (var message in group) accessor.DeleteWarning(message);
                    }
                }
            }
            catch (Exception ex)
            {
                ConsoleOutput.Debug(string.Format(ConsoleStrings.FailuresNotRead, ex.Message));
            }
        }

        // Like Revit's dialog: repeated failures are one block, elements numbered by occurrence.
        internal static List<OutputPiece> Format(bool warning, string transaction, string text, IList<IList<OutputPiece>> occurrences, bool hidden)
        {
            var count = occurrences?.Count ?? 0;
            var pieces = new List<OutputPiece>();
            var block = new StringBuilder();
            block.Append(warning ? ConsoleStrings.FailureWarning : ConsoleStrings.FailureError);
            if (!transaction.IsNullOrEmpty()) block.Append(string.Format(ConsoleStrings.FailureTransaction, transaction));
            if (count > 1) block.Append(" · ").Append(Times(count));
            block.AppendLine();

            foreach (var line in (text ?? string.Empty).Trim().Replace("\r\n", "\n").Split('\n'))
                block.Append("  ").AppendLine(line.Trim());

            if (!warning) block.AppendLine(ConsoleStrings.FailureRollsBack);
            else if (hidden) block.AppendLine(ConsoleStrings.FailureQuietMode);

            if (count == 1)
            {
                var elements = occurrences[0];
                if (elements.Count > 0)
                {
                    block.AppendLine(string.Format(ConsoleStrings.FailureElements, elements.Count));
                    pieces.Add(new OutputPiece(block.ToString()));
                    foreach (var element in elements)
                        AddElement("    ", element);
                }
                else
                {
                    pieces.Add(new OutputPiece(block.ToString()));
                }
            }
            else
            {
                pieces.Add(new OutputPiece(block.ToString()));
                for (var i = 0; i < count; i++)
                {
                    var number = (i + 1) + ") ";
                    var elements = occurrences[i].Count > 0 ? occurrences[i] : new[] { new OutputPiece(ConsoleStrings.FailureNoElements) };
                    for (var j = 0; j < elements.Count; j++)
                        AddElement("  " + (j == 0 ? number : new string(' ', number.Length)), elements[j]);
                }
            }

            return pieces;

            void AddElement(string prefix, OutputPiece element)
            {
                pieces.Add(new OutputPiece(prefix));
                pieces.Add(new OutputPiece(element.Text + Environment.NewLine, element.Link));
            }
        }

        // Russian has a form for 2-4 and one for the rest.
        private static string Times(int n)
        {
            var tens = n % 100;
            var ones = n % 10;
            var few = !(tens >= 11 && tens <= 14) && ones >= 2 && ones <= 4;
            return string.Format(few ? ConsoleStrings.TimesFew : ConsoleStrings.TimesMany, n);
        }

        // Category, family and type, or name if untyped. Rolled-back elements are just an Id.
        private static OutputPiece Describe(Document document, ElementId id)
        {
            var parts = new List<string>();
            ElementLink link = null;
            try
            {
                var element = id.ToElement(document);
                if (element != null)
                {
                    link = ElementLink.For(element);
                    parts.Add(element.Category?.Name);
                    if (element.ToElementType() is ElementType type)
                    {
                        parts.Add(type.FamilyName);
                        parts.Add(type.Name);
                    }
                    else
                    {
                        parts.Add(element.Name);
                    }
                }
            }
            catch
            {
                // Best effort, the Id is always there.
            }

            var name = string.Join(" · ", parts.Where(p => !p.IsNullOrWhiteSpace()).Distinct());
            return new OutputPiece((name.Length > 0 ? name + " : " : string.Empty) + "Id " + Id(id), link);
        }

        private static string Id(ElementId id) => id.GetValue().ToString();

        private sealed class Subscription : IDisposable
        {
            private Autodesk.Revit.ApplicationServices.Application _application;
            private readonly EventHandler<FailuresProcessingEventArgs> _handler;

            public Subscription(Autodesk.Revit.ApplicationServices.Application application, EventHandler<FailuresProcessingEventArgs> handler)
            {
                _application = application;
                _handler = handler;
            }

            public void Dispose()
            {
                if (_application == null) return;
                try { _application.FailuresProcessing -= _handler; }
                catch (Exception ex) { ConsoleOutput.Debug(string.Format(ConsoleStrings.FailuresUnsubscribe, ex.Message)); }
                _application = null;
            }
        }
    }
}
