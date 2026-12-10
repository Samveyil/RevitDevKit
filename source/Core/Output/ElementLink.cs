using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMPlugins.ExtStorage.Extensions;
using RevitDevKit.Core.Running;
using RevitDevKit.Localization;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitDevKit.Core.Output
{
    // An element written to the console: a click on it selects it in Revit. It keeps the id's number and the
    // document it came from, as an object: the console's controls then need no Revit types.
    public sealed class ElementLink
    {
        internal ElementLink(long id, object document)
        {
            Id = id;
            Document = document;
        }

        public long Id { get; }

        // The document of the element; for a bare ElementId, the one active when it was written.
        internal object Document { get; }

        internal static ElementLink For(Element element)
        {
            try
            {
                return new ElementLink(element.Id.GetValue(), element.Document);
            }
            catch
            {
                return null; // an element no longer valid prints without a link
            }
        }

        internal static ElementLink For(ElementId id)
        {
            if (id == null || id == ElementId.InvalidElementId) return null;

            object document = null;
            try { document = BIMPlugins.ExtStorage.RevitAPI.Document; }
            catch { } // out of Revit's API context: the active document, when clicked

            return new ElementLink(id.GetValue(), document);
        }
    }

    // Selects the clicked elements in Revit and shows them; in Revit's API context.
    public static class ElementLinks
    {
        public static void Select(IList<ElementLink> links, bool add)
        {
            if (links == null || links.Count == 0) return;

            RevitTaskRunner.Post(app =>
            {
                try
                {
                    Select(app, links, add);
                }
                catch (Exception ex)
                {
                    ConsoleOutput.Exception(ex, ConsoleStrings.SelectFailed);
                }
            });
        }

        private static void Select(UIApplication app, IList<ElementLink> links, bool add)
        {
            var uidoc = app.ActiveUIDocument;
            if (uidoc == null)
            {
                ConsoleOutput.Warning(ConsoleStrings.SelectNoDocument);
                return;
            }

            var doc = uidoc.Document;
            var ids = new List<ElementId>();
            var otherDocuments = new HashSet<string>();

            foreach (var link in links.GroupBy(l => l.Id).Select(g => g.First()))
            {
                if (link.Document is Document from && !IsSame(from, doc))
                {
                    otherDocuments.Add(from.IsValidObject ? from.Title : "?");
                    continue;
                }

                var id = NewId(link.Id);
                if (doc.GetElement(id) == null)
                {
                    ConsoleOutput.Warning(string.Format(ConsoleStrings.SelectMissing, link.Id));
                    continue;
                }

                ids.Add(id);
            }

            foreach (var title in otherDocuments)
                ConsoleOutput.Warning(string.Format(ConsoleStrings.SelectOtherDocument, title, doc.Title));

            if (ids.Count == 0) return;

            var selection = add
                ? uidoc.Selection.GetElementIds().Concat(ids).Distinct().ToList()
                : ids;
            uidoc.Selection.SetElementIds(selection);

            try
            {
                uidoc.ShowElements(ids);
            }
            catch
            {
                // No view can show them (an element of no view, a type): selected all the same.
            }
        }

        private static bool IsSame(Document a, Document b)
        {
            try
            {
                return a.IsValidObject && a.Equals(b);
            }
            catch
            {
                return false;
            }
        }

        private static ElementId NewId(long value)
        {
#if R2024_OR_GREATER
            return new ElementId(value);
#else
            return new ElementId((int)value);
#endif
        }
    }
}
