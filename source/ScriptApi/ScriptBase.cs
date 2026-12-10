using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMPlugins.ExtStorage;
using BIMPlugins.ExtStorage.Comparers;
using BIMPlugins.ExtStorage.Extensions;
using RevitDevKit.Core.Output;
using RevitDevKit.Core.Running;
using RevitDevKit.Core.Show;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RevitDevKit.Localization;

namespace RevitDevKit.ScriptApi
{
    /// <summary>
    /// The base class of every script. The script's code runs inside a subclass of it, so its members are
    /// available without a prefix: Doc, Print(...), All&lt;Wall&gt;() and so on.
    /// </summary>
    public abstract partial class ScriptBase
    {
        /// <inheritdoc cref="RevitAPI.UIApplication"/>
        public UIApplication UIApp { get => RevitAPI.UIApplication; }

        /// <inheritdoc cref="RevitAPI.Application"/>
        public Autodesk.Revit.ApplicationServices.Application App { get => RevitAPI.Application; }

        /// <inheritdoc cref="RevitAPI.UIDocument"/>
        public UIDocument UIDoc { get => RevitAPI.UIDocument; }

        /// <inheritdoc cref="RevitAPI.Document"/>
        public Document Doc { get => RevitAPI.Document; }

        /// <inheritdoc cref="RevitAPI.ActiveView"/>
        public View ActiveView { get => RevitAPI.ActiveView; }

        /// <summary>The data of the external command the script runs in, as passed to IExternalCommand.Execute.</summary>
        /// <value>
        /// Available when the run goes through a Revit command, as DLL commands and Repeat Last do;
        /// <see langword="null"/> otherwise.
        /// </value>
        public ExternalCommandData CommandData { get => RevitTaskRunner.CurrentCommandData; }

        /// <summary>Writes a value to the console.</summary>
        /// <param name="value">The value to write. A collection is written as [a, b, c] (the first 200 items).</param>
        public void Print(object value) => ConsoleOutput.WriteObject(value);

        /// <summary>Writes a formatted line to the console, as string.Format does.</summary>
        /// <param name="format">A composite format string, such as "Walls: {0}".</param>
        /// <param name="args">The objects to format.</param>
        public void Print(string format, params object[] args) => ConsoleOutput.WriteLine(Format(format, args));

        /// <summary>Writes a success message to the console, in green.</summary>
        /// <param name="text">The message.</param>
        public void Ok(string text) => ConsoleOutput.Success(text);

        /// <summary>Writes a formatted success message to the console, in green, as string.Format does.</summary>
        /// <param name="format">A composite format string, such as "Walls: {0}".</param>
        /// <param name="args">The objects to format.</param>
        public void Ok(string format, params object[] args) => Ok(Format(format, args));

        /// <summary>Writes a warning to the console, in yellow.</summary>
        /// <param name="text">The warning.</param>
        public void Warn(string text) => ConsoleOutput.Warning(text);

        /// <summary>Writes a formatted warning to the console, in yellow, as string.Format does.</summary>
        /// <param name="format">A composite format string, such as "Walls: {0}".</param>
        /// <param name="args">The objects to format.</param>
        public void Warn(string format, params object[] args) => Warn(Format(format, args));

        /// <summary>Writes an error message to the console, in red.</summary>
        /// <param name="text">The error message.</param>
        /// <remarks>The script is not stopped.</remarks>
        public void Fail(string text) => ConsoleOutput.Error(text);

        /// <summary>Writes a formatted error message to the console, in red, as string.Format does.</summary>
        /// <param name="format">A composite format string, such as "Walls: {0}".</param>
        /// <param name="args">The objects to format.</param>
        /// <remarks>The script is not stopped.</remarks>
        public void Fail(string format, params object[] args) => Fail(Format(format, args));

        private static string Format(string format, object[] args) =>
            args == null || args.Length == 0 ? format : string.Format(format, args);

        /// <summary>Clears the console.</summary>
        public void Clear() => ConsoleOutput.Clear();

        /// <summary>Writes a table to the console: a row for each item, a column for each selector.</summary>
        /// <typeparam name="T">The type of the items.</typeparam>
        /// <param name="items">The items, one per row.</param>
        /// <param name="columns">
        /// The values to show for each item, such as w =&gt; w.Id, w =&gt; w.Name.
        /// Without them each item is written as by Print.
        /// </param>
        /// <remarks>Right-click the table in the console to open it in Excel or save it as CSV.</remarks>
        public void Table<T>(IEnumerable<T> items, params Func<T, object>[] columns)
        {
            if (items == null)
            {
                Print("null");
                return;
            }

            if (columns == null || columns.Length == 0)
            {
                foreach (var item in items)
                    Print(item);
                return;
            }

            WriteTable(BuildTable(items, null, columns));
        }

        /// <summary>Writes a table with column headers to the console: a row for each item.</summary>
        /// <typeparam name="T">The type of the items.</typeparam>
        /// <param name="items">The items, one per row.</param>
        /// <param name="column">The first column: its header and value, such as ("Name", w =&gt; w.Name).</param>
        /// <param name="more">More columns, such as ("Id", w =&gt; w.Id), ("Length", w =&gt; ...).</param>
        /// <remarks>Right-click the table in the console to open it in Excel or save it as CSV.</remarks>
        public void Table<T>(IEnumerable<T> items, (string Name, Func<T, object> Value) column, params (string Name, Func<T, object> Value)[] more)
        {
            if (items == null)
            {
                Print("null");
                return;
            }

            var all = Columns(column, more);
            WriteTable(BuildTable(items, all.Select(c => c.Name).ToList(), all.Select(c => c.Value).ToList()));
        }

        /// <summary>Saves items as a CSV file that Excel opens: a row for each item, a column for each selector.</summary>
        /// <typeparam name="T">The type of the items.</typeparam>
        /// <param name="items">The items, one per row.</param>
        /// <param name="path">
        /// The file to write; a path without a folder goes to Documents. null: a temporary file, opened in Excel.
        /// </param>
        /// <param name="columns">The values of each item, such as w =&gt; w.Id, w =&gt; w.Name; without them, the item itself.</param>
        /// <returns>The full path of the file written.</returns>
        /// <remarks>Separators and numbers follow the regional settings of Windows, as Excel reads them.</remarks>
        public string ExportCsv<T>(IEnumerable<T> items, string path, params Func<T, object>[] columns)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (columns == null || columns.Length == 0)
                return Export(BuildTable(items, new[] { ScriptEditorStrings.CsvValueColumn }, new Func<T, object>[] { x => x }), path);

            return Export(BuildTable(items, null, columns), path);
        }

        /// <summary>Saves items as a CSV file with column headers that Excel opens: a row for each item.</summary>
        /// <typeparam name="T">The type of the items.</typeparam>
        /// <param name="items">The items, one per row.</param>
        /// <param name="path">
        /// The file to write; a path without a folder goes to Documents. null: a temporary file, opened in Excel.
        /// </param>
        /// <param name="column">The first column: its header and value, such as ("Name", w =&gt; w.Name).</param>
        /// <param name="more">More columns, such as ("Id", w =&gt; w.Id).</param>
        /// <returns>The full path of the file written.</returns>
        /// <remarks>Separators and numbers follow the regional settings of Windows, as Excel reads them.</remarks>
        public string ExportCsv<T>(IEnumerable<T> items, string path, (string Name, Func<T, object> Value) column, params (string Name, Func<T, object> Value)[] more)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));

            var all = Columns(column, more);
            return Export(BuildTable(items, all.Select(c => c.Name).ToList(), all.Select(c => c.Value).ToList()), path);
        }

        private static List<(string Name, Func<T, object> Value)> Columns<T>((string Name, Func<T, object> Value) column, (string Name, Func<T, object> Value)[] more)
        {
            var all = new List<(string Name, Func<T, object> Value)> { column };
            if (more != null) all.AddRange(more);
            if (all.Any(c => c.Value == null)) throw new ArgumentException(ScriptEditorStrings.TableColumnWithoutValue);
            return all;
        }

        // A table's cells as the console shows them (one line each, the element a click selects) and as CSV.
        private sealed class BuiltTable
        {
            public IList<string> Headers;
            public List<List<string>> Shown = new List<List<string>>();
            public List<List<ElementLink>> Links = new List<List<ElementLink>>();
            public ConsoleTable Data;
        }

        private static BuiltTable BuildTable<T>(IEnumerable<T> items, IList<string> headers, IList<Func<T, object>> columns)
        {
            var table = new BuiltTable { Headers = headers?.Select(h => h ?? string.Empty).ToList() };
            var csvRows = new List<IList<string>>();

            foreach (var item in items)
            {
                var shown = new List<string>();
                var links = new List<ElementLink>();
                var csv = new List<string>();

                foreach (var column in columns)
                {
                    try
                    {
                        var value = column(item);
                        var pieces = ConsoleOutput.Pieces(value);
                        var linked = pieces.Where(p => p.Link != null).ToList();
                        links.Add(linked.Count == 1 ? linked[0].Link : null);
                        shown.Add(OneLine(string.Concat(pieces.Select(p => p.Text))));
                        csv.Add(Csv.Text(value));
                    }
                    catch (Exception ex)
                    {
                        links.Add(null);
                        shown.Add("<" + ex.GetType().Name + ">");
                        csv.Add("<" + ex.GetType().Name + ">");
                    }
                }

                table.Shown.Add(shown);
                table.Links.Add(links);
                csvRows.Add(csv);
            }

            // Unnamed columns are numbered in the CSV.
            var csvHeaders = table.Headers ?? Enumerable.Range(1, columns.Count).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
            table.Data = new ConsoleTable(csvHeaders, csvRows);
            return table;
        }

        // Line breaks inside a value would split the row, so they become spaces.
        private static string OneLine(string text) => text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');

        // Every column is as wide as its longest value or header, up to MaxColumnWidth, so the separators line up in
        // the console's monospaced font. Written cell by cell so a cut cell can show its whole value as a tooltip and
        // be copied whole, and an element in a cell can be clicked.
        private static void WriteTable(BuiltTable table)
        {
            var count = table.Data.Headers.Count;
            var headers = table.Headers?.Select(OneLine).ToList();
            var fullWidths = Enumerable.Range(0, count)
                .Select(i => table.Shown.Select(r => r[i].Length).Concat(headers != null ? new[] { headers[i].Length } : new int[0]).DefaultIfEmpty(0).Max())
                .ToList();
            var widths = fullWidths.Select(w => Math.Min(MaxColumnWidth, w)).ToList();

            using (ConsoleOutput.BeginTable(table.Data))
            {
                void Row(IList<string> cells, IList<ElementLink> links)
                {
                    for (var i = 0; i < cells.Count; i++)
                    {
                        if (i > 0) ConsoleOutput.Write("  |  ");
                        WriteCell(cells[i], widths[i], fullWidths[i], i < cells.Count - 1, link: links?[i]);
                    }

                    ConsoleOutput.WriteLine();
                }

                if (headers != null)
                {
                    Row(headers, null);
                    ConsoleOutput.WriteCell(string.Join("--+--", widths.Select(w => new string('-', w))),
                        string.Join("--+--", fullWidths.Select(w => new string('-', w))));
                    ConsoleOutput.WriteLine();
                }

                for (var r = 0; r < table.Shown.Count; r++)
                    Row(table.Shown[r], table.Links[r]);
            }
        }

        // A path without a folder goes to Documents; none, a temporary file opened in Excel.
        private static string Export(BuiltTable table, string path)
        {
            var open = string.IsNullOrWhiteSpace(path);
            if (open) path = Csv.TemporaryPath(null);
            else if (!System.IO.Path.IsPathRooted(path))
                path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), path);
            if (string.IsNullOrEmpty(System.IO.Path.GetExtension(path))) path += ".csv";

            path = System.IO.Path.GetFullPath(path);
            Csv.Save(path, table.Data.ToCsv());
            ConsoleOutput.WriteLine(string.Format(ScriptEditorStrings.CsvSaved, table.Shown.Count, path));
            if (open) Csv.Open(path);
            return path;
        }

        /// <summary>Runs an action that modifies the model in a transaction of the active document.</summary>
        /// <param name="name">The name of the transaction, as it appears in the Undo list.</param>
        /// <param name="action">The action that modifies the model.</param>
        /// <remarks>
        /// The transaction is committed when the action completes and rolled back if it throws.
        /// Not needed when Auto transaction is on.
        /// </remarks>
        /// <exception cref="ArgumentNullException">action is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">There is no active document.</exception>
        public void Tx(string name, Action action)
        {
            var doc = Doc;
            if (doc == null)
                throw new InvalidOperationException(ScriptEditorStrings.NoDocumentForTransaction);

            Tx(doc, name, action);
        }

        /// <summary>Runs a function that modifies the model in a transaction of the active document and returns its result.</summary>
        /// <typeparam name="TResult">The type of the result.</typeparam>
        /// <param name="name">The name of the transaction, as it appears in the Undo list.</param>
        /// <param name="func">The function that modifies the model, such as () =&gt; Wall.Create(...).</param>
        /// <returns>The result of the function.</returns>
        /// <remarks>The transaction is committed when the function completes and rolled back if it throws.</remarks>
        public TResult Tx<TResult>(string name, Func<TResult> func)
        {
            var result = default(TResult);
            Tx(name, () => { result = func(); });
            return result;
        }

        /// <summary>Runs an action that modifies the model in a transaction of the given document.</summary>
        /// <param name="doc">The document to modify, such as one opened with Application.OpenDocumentFile or a family opened with EditFamily. Linked documents are read-only and cannot be modified.</param>
        /// <param name="name">The name of the transaction, as it appears in the Undo list.</param>
        /// <param name="action">The action that modifies the model.</param>
        /// <remarks>
        /// The transaction is committed when the action completes and rolled back if it throws.
        /// Auto transaction covers only the active document, so changes to another one need this even when it is on.
        /// </remarks>
        /// <exception cref="ArgumentNullException">doc or action is <see langword="null"/>.</exception>
        public void Tx(Document doc, string name, Action action)
        {
            if (doc == null)
                throw new ArgumentNullException("doc");
            if (action == null)
                throw new ArgumentNullException("action");

            using (var t = new Transaction(doc, name))
            {
                t.Start();
                try
                {
                    action();

                    t.Commit();
                }
                catch
                {
                    if (t.GetStatus() == TransactionStatus.Started) t.RollBack();
                    throw;
                }
            }
        }

        /// <summary>Runs a function that modifies the model in a transaction of the given document and returns its result.</summary>
        /// <typeparam name="TResult">The type of the result.</typeparam>
        /// <param name="doc">The document to modify.</param>
        /// <param name="name">The name of the transaction, as it appears in the Undo list.</param>
        /// <param name="func">The function that modifies the model.</param>
        /// <returns>The result of the function.</returns>
        /// <remarks>The transaction is committed when the function completes and rolled back if it throws.</remarks>
        public TResult Tx<TResult>(Document doc, string name, Func<TResult> func)
        {
            var result = default(TResult);
            Tx(doc, name, () => { result = func(); });
            return result;
        }

        /// <summary>Returns the element instances of a category in the active document.</summary>
        /// <param name="category">The category, such as BuiltInCategory.OST_Walls.</param>
        /// <returns>The instances; element types are not included.</returns>
        public IList<Element> Instances(BuiltInCategory category) => Doc.ToElements(category);

        /// <summary>Returns the element instances of a category visible in a view.</summary>
        /// <param name="viewId">The id of the view, such as ActiveView.Id.</param>
        /// <param name="category">The category, such as BuiltInCategory.OST_Walls.</param>
        /// <returns>The instances; element types are not included.</returns>
        public IList<Element> Instances(ElementId viewId, BuiltInCategory category) => Doc.ToElements(viewId, category);

        /// <summary>Returns the element types of a category in the active document.</summary>
        /// <param name="category">The category, such as BuiltInCategory.OST_Walls.</param>
        /// <returns>The element types, such as the wall types for OST_Walls.</returns>
        public IList<Element> Types(BuiltInCategory category) => Doc.ToElements(category, true);

        /// <summary>Returns the element types of a category, collected in a view.</summary>
        /// <param name="viewId">The id of the view, such as ActiveView.Id.</param>
        /// <param name="category">The category, such as BuiltInCategory.OST_Walls.</param>
        /// <returns>The element types.</returns>
        public IList<Element> Types(ElementId viewId, BuiltInCategory category) => Doc.ToElements(viewId, category, true);

        /// <summary>Returns all elements of a class in the active document.</summary>
        /// <typeparam name="T">The element class, such as Wall or FamilyInstance.</typeparam>
        /// <returns>The elements of the class.</returns>
        public IList<T> All<T>() where T : Element => Doc.ToElements<T>();

        /// <summary>Returns the elements of a class visible in a view.</summary>
        /// <typeparam name="T">The element class, such as Wall or FamilyInstance.</typeparam>
        /// <param name="viewId">The id of the view, such as ActiveView.Id.</param>
        /// <returns>The elements of the class.</returns>
        public IList<T> All<T>(ElementId viewId) where T : Element => Doc.ToElements<T>(viewId);

        /// <summary>Returns the elements of a class in a category.</summary>
        /// <typeparam name="T">The element class, such as FamilyInstance.</typeparam>
        /// <param name="category">The category, such as BuiltInCategory.OST_Doors.</param>
        /// <returns>The elements of the class in the category.</returns>
        public IList<T> All<T>(BuiltInCategory category) where T : Element => Doc.ToElements<T>(category);

        /// <summary>Returns the elements of a class in a category visible in a view.</summary>
        /// <typeparam name="T">The element class, such as FamilyInstance.</typeparam>
        /// <param name="viewId">The id of the view, such as ActiveView.Id.</param>
        /// <param name="category">The category, such as BuiltInCategory.OST_Doors.</param>
        /// <returns>The elements of the class in the category.</returns>
        public IList<T> All<T>(ElementId viewId, BuiltInCategory category) where T : Element => Doc.ToElements<T>(viewId, category);

        /// <summary>The elements currently selected in Revit.</summary>
        public ICollection<Element> Selection { get => UIDoc.ToSelectedElements(); }

        /// <summary>The first selected element.</summary>
        /// <value><see langword="null"/> if nothing is selected.</value>
        public Element S0 { get => S(0); }

        /// <summary>The second selected element.</summary>
        /// <value><see langword="null"/> if fewer than two elements are selected.</value>
        public Element S1 { get => S(1); }

        /// <summary>The third selected element.</summary>
        /// <value><see langword="null"/> if fewer than three elements are selected.</value>
        public Element S2 { get => S(2); }

        /// <summary>Returns a selected element by its index in the selection.</summary>
        /// <param name="index">The zero-based index in the selection.</param>
        /// <returns>The element, or <see langword="null"/> if fewer elements are selected.</returns>
        public Element S(int index)
        {
            if (index < 0) return null;

            return Selection.Skip(index).FirstOrDefault();
        }

        /// <summary>Returns a selected element of a class by its index in the selection.</summary>
        /// <typeparam name="T">The element class, such as Wall.</typeparam>
        /// <param name="index">The zero-based index in the selection.</param>
        /// <returns>The element, or <see langword="null"/> if fewer elements are selected or the element is not a T.</returns>
        public T S<T>(int index) where T : Element
        {
            return S(index) as T;
        }

        /// <summary>Draws geometry over the model in the views, without creating anything in the document.</summary>
        /// <param name="geometry">
        /// A point, curve, edge, face, solid, mesh, BoundingBoxXYZ or Outline, an element or its id, a Reference,
        /// a LocationPoint or LocationCurve, or a collection of these.
        /// </param>
        /// <remarks>
        /// Each call gets a color of its own. What is drawn stays until ClearShown(), and until the next run when the console option to clear views is on.
        /// </remarks>
        public void Show(object geometry) => Show(geometry, null, null);

        /// <summary>Draws geometry over the model in the views and labels it in the console.</summary>
        /// <param name="geometry">
        /// A point, curve, edge, face, solid, mesh, BoundingBoxXYZ or Outline, an element or its id, a Reference,
        /// a LocationPoint or LocationCurve, or a collection of these.
        /// </param>
        /// <param name="label">The label written to the console next to the color.</param>
        /// <remarks>
        /// Each call gets a color of its own. What is drawn stays until ClearShown(), and until the next run when the console option to clear views is on.
        /// </remarks>
        public void Show(object geometry, string label) => Show(geometry, null, label);

        /// <summary>Draws geometry over the model in the views in the given color.</summary>
        /// <param name="geometry">
        /// A point, curve, edge, face, solid, mesh, BoundingBoxXYZ or Outline, an element or its id, a Reference,
        /// a LocationPoint or LocationCurve, or a collection of these.
        /// </param>
        /// <param name="color">The color: Orange, Green, Blue, Red, Purple, Teal, or new Color(r, g, b).</param>
        /// <param name="label">The label written to the console next to the color.</param>
        /// <remarks>What is drawn stays until ClearShown(), and until the next run when the console option to clear views is on.</remarks>
        public void Show(object geometry, Color color, string label = null) => ShownGeometry.Show(Doc, geometry, color, label);

        /// <summary>Clears all geometry drawn by Show.</summary>
        /// <remarks>It is also cleared before each run when the console option to clear views is on.</remarks>
        public void ClearShown() => ShownGeometry.Clear();

        /// <summary>Orange, for Show(geometry, Orange).</summary>
        public Color Orange => ShownGeometry.Palette[0].Item2;

        /// <summary>Green, for Show(geometry, Green).</summary>
        public Color Green => ShownGeometry.Palette[1].Item2;

        /// <summary>Blue, for Show(geometry, Blue).</summary>
        public Color Blue => ShownGeometry.Palette[2].Item2;

        /// <summary>Red, for Show(geometry, Red).</summary>
        public Color Red => ShownGeometry.Palette[3].Item2;

        /// <summary>Purple, for Show(geometry, Purple).</summary>
        public Color Purple => ShownGeometry.Palette[4].Item2;

        /// <summary>Teal, for Show(geometry, Teal).</summary>
        public Color Teal => ShownGeometry.Palette[5].Item2;

        /// <summary>Writes the class, the category and all parameters of an element with their values to the console.</summary>
        /// <param name="element">The element, such as S0.</param>
        /// <param name="useType">True to include the parameters of the element's type.</param>
        /// <remarks>
        /// The parameters are sorted by name. A value that names an element ends with its id and is clicked to select
        /// it; right-click the table in the console to open it in Excel.
        /// </remarks>
        public void Dump(Element element, bool useType=false)
        {
            if (element == null)
            {
                Print("null");
                return;
            }

            ConsoleOutput.Banner(new[] { new OutputPiece(Title(element), ElementLink.For(element)) });
            ConsoleOutput.WriteLine(string.Format(ScriptEditorStrings.DumpClass, element.GetType().FullName));
            ConsoleOutput.WriteLine(string.Format(ScriptEditorStrings.DumpCategory, element.Category != null ? element.Category.Name : "—"));

            // A table like any other: cut long values with a tooltip, opened in Excel from the console, and a parameter
            // that names an element (a level, a type, a room) clicked to select it.
            var parameters = ReadParameters(element, useType).OrderBy(p => p.Definition.Name, NaturalComparer.CurrentCultureIgnoreCase).ToList();
            var document = element.Document;
            var table = BuildTable(parameters,
                new[] { ScriptEditorStrings.CompareParameter, ScriptEditorStrings.DumpValue },
                new Func<Parameter, object>[] { p => p.Definition.Name, p => DumpValue(p, document) });
            table.Data.Name = Title(element);
            WriteTable(table);
        }

        // A parameter's value as Dump shows it: one that names an element ends with its id, and a click selects it.
        private static object DumpValue(Parameter p, Document document)
        {
            var text = ReadValue(p);
            try
            {
                if (!p.HasValue || p.StorageType != StorageType.ElementId) return text;

                var id = p.AsElementId();
                if (id == null || id.GetValue() <= 0) return text; // none, or a built-in category or parameter
                var target = document.GetElement(id);
                if (target == null) return text;

                var name = text == ScriptEditorStrings.ValueEmpty || text == "-" ? target.Name : text;
                return new OutputPiece(name + " [" + id.GetValue().ToString(CultureInfo.InvariantCulture) + "]", ElementLink.For(target));
            }
            catch
            {
                return text;
            }
        }

        /// <summary>Writes a table of the parameters whose values differ between two elements to the console.</summary>
        /// <param name="first">The first element, such as S0.</param>
        /// <param name="second">The second element, such as S1.</param>
        /// <param name="useType">True to compare the parameters of the elements' types as well.</param>
        /// <remarks>
        /// Only the parameters shown in the Properties palette are compared.
        /// "-none-" ("-нет-" in Russian) marks a parameter the element does not have.
        /// </remarks>
        public void Compare(Element first, Element second, bool useType = false) =>
            Compare(new[] { first, second }, useType);

        /// <summary>Writes a table of the parameters whose values differ between elements to the console.</summary>
        /// <param name="elements">The elements to compare, such as S0, S1, S2.</param>
        /// <remarks>Up to five elements are compared. Only the parameters shown in the Properties palette are compared.</remarks>
        public void Compare(params Element[] elements) => Compare(elements, false);

        /// <summary>Writes a table of the parameters whose values differ between elements to the console.</summary>
        /// <param name="elements">The elements to compare, such as Selection.</param>
        /// <param name="useType">True to compare the parameters of the elements' types as well.</param>
        /// <remarks>Up to five elements are compared. Only the parameters shown in the Properties palette are compared.</remarks>
        public void Compare(IEnumerable<Element> elements, bool useType = false)
        {
            // Up to MaxCompared elements: wider tables no longer fit a docked console pane.
            var items = (elements ?? Enumerable.Empty<Element>()).ToList();

            if (items.Count < 2 || items.Any(e => e == null))
            {
                Warn(ScriptEditorStrings.CompareTooFew);
                return;
            }

            if (items.Count > MaxCompared)
            {
                Warn(string.Format(ScriptEditorStrings.CompareFirst, MaxCompared, items.Count));
                items = items.Take(MaxCompared).ToList();
            }

            var maps = items.Select(e => ByKey(ReadParameters(e, useType, visibleOnly: true)))
                .ToList();

            var rows = maps.SelectMany(m => m.Keys).Distinct()
                .Select(key => maps.Select(m => m.TryGetValue(key, out var p) ? p : null).ToList())
                .Where(ps => ps.Any(p => p == null) || ps.Skip(1).Any(p => !SameValue(ps[0], p)))
                .Select(ps => new
                {
                    Name = ps.First(p => p != null).Definition.Name,
                    Values = ps.Select(p => p == null ? null : ReadValue(p)).ToList()
                })
                .OrderBy(r => r.Name, NaturalComparer.CurrentCultureIgnoreCase)
                .ToList();

            var titles = items.Select(Title).ToList();
            var titleLinks = items.Select(ElementLink.For).ToList();

            // The elements in the heading are clicked to select them.
            var banner = ScriptEditorStrings.CompareBanner.Split(new[] { "{0}" }, 2, StringSplitOptions.None);
            var heading = new List<OutputPiece> { new OutputPiece(banner[0]) };
            for (var i = 0; i < items.Count; i++)
            {
                if (i > 0) heading.Add(new OutputPiece("  ↔  "));
                heading.Add(new OutputPiece(titles[i], titleLinks[i]));
            }
            if (banner.Length > 1) heading.Add(new OutputPiece(banner[1]));
            ConsoleOutput.Banner(heading);

            if (rows.Count == 0)
            {
                Ok(ScriptEditorStrings.CompareSame);
                return;
            }

            // Every column is as wide as its longest value or title, but not wider than MaxColumnWidth. Copied, it is
            // as wide as its longest value, and the names' column as wide as the longest name.
            var fullWidths = Enumerable.Range(0, items.Count)
                .Select(i => rows.Select(r => (r.Values[i] ?? Missing).Length).Append(titles[i].Length).Max())
                .ToList();
            var widths = fullWidths.Select(w => Math.Min(MaxColumnWidth, w)).ToList();
            var nameWidth = rows.Select(r => r.Name.Length).Append(ScriptEditorStrings.CompareParameter.Length).Append(NameWidth).Max();

            // Written cell by cell so a missing parameter (null) can be coloured on its own and a cut cell can show
            // its whole value as a tooltip.
            void Row(string name, IList<string> cells, IList<ElementLink> cellLinks = null)
            {
                ConsoleOutput.WriteCell("  " + name.PadRight(NameWidth), "  " + name.PadRight(nameWidth));

                for (var i = 0; i < cells.Count; i++)
                {
                    ConsoleOutput.Write(" | ");
                    WriteCell(cells[i] ?? Missing, widths[i], fullWidths[i], i < cells.Count - 1, cells[i] == null ? LogLevel.Warning : LogLevel.Info, cellLinks?[i]);
                }

                ConsoleOutput.WriteLine();
            }

            string Rule(int names, IEnumerable<int> columns) =>
                "  " + new string('-', names) + string.Concat(columns.Select(w => "-+-" + new string('-', w)));

            // Opened in Excel or saved as CSV from the console like any table.
            var data = new ConsoleTable(
                new[] { ScriptEditorStrings.CompareParameter }.Concat(titles).ToList(),
                rows.Select(r => (IList<string>)new[] { r.Name }.Concat(r.Values.Select(v => v ?? Missing)).ToList()).ToList());

            data.Name = string.Format(ScriptEditorStrings.CompareBanner, string.Join(" - ", items.Select(e => e.Id.GetValue())));

            using (ConsoleOutput.BeginTable(data))
            {
                Row(ScriptEditorStrings.CompareParameter, titles, titleLinks);
                ConsoleOutput.WriteCell(Rule(NameWidth, widths), Rule(nameWidth, fullWidths));
                ConsoleOutput.WriteLine();

                foreach (var r in rows)
                    Row(r.Name, r.Values);
            }

            ConsoleOutput.WriteLine(string.Format(ScriptEditorStrings.CompareDifferences, rows.Count), LogLevel.Warning);
        }

        private const int NameWidth = 38;
        // The console scrolls sideways, so a column is cut only where it would be too wide to read.
        private const int MaxColumnWidth = 50;
        private const int MaxCompared = 5;
        private static string Missing => ScriptEditorStrings.ValueMissing;

        private static List<Parameter> ReadParameters(Element element, bool useType, bool visibleOnly = false)
        {
            IEnumerable<Parameter> Of(Element e) =>
                visibleOnly ? e.GetOrderedParameters() : e.Parameters.Cast<Parameter>();

            var parameters = Of(element).ToList();

            if (useType)
            {
                var type = element.ToElementType();
                if (type != null)
                    parameters.AddRange(Of(type));
            }

            return parameters.Where(p => p.Definition != null).ToList();
        }

        private static string ReadValue(Parameter p)
        {
            try
            {
                if (!p.HasValue) return "-";

                var text = p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
                return text.IsNullOrEmpty() ? ScriptEditorStrings.ValueEmpty : text;
            }
            catch
            {
                return ScriptEditorStrings.ValueReadFailed;
            }
        }

        // Names are not unique (e.g. a shared and a project parameter may share one), so match
        // built-in parameters by id and shared ones by GUID. With useType the instance wins.
        private static Dictionary<string, Parameter> ByKey(IEnumerable<Parameter> parameters)
        {
            var result = new Dictionary<string, Parameter>();

            foreach (var p in parameters)
            {
                string key;
                if (p.Definition is InternalDefinition d && d.BuiltInParameter != BuiltInParameter.INVALID)
                    key = "bip:" + (int)d.BuiltInParameter;
                else if (p.IsShared)
                    key = "guid:" + p.GUID;
                else
                    key = "name:" + p.Definition.Name;

                if (!result.ContainsKey(key))
                    result.Add(key, p);
            }

            return result;
        }

        // Compares stored values, not display strings, so rounding in AsValueString hides nothing.
        private static bool SameValue(Parameter a, Parameter b)
        {
            try
            {
                var blankA = IsBlank(a);
                var blankB = IsBlank(b);
                if (blankA || blankB) return blankA && blankB;

                if (a.StorageType != b.StorageType) return ReadValue(a) == ReadValue(b);

                var valueA = a.GetValue();
                var valueB = b.GetValue();
                return valueA is double x && valueB is double y ? Math.Abs(x - y) < 1e-9 : Equals(valueA, valueB);
            }
            catch
            {
                return ReadValue(a) == ReadValue(b);
            }
        }

        private static bool IsBlank(Parameter p) => !p.HasValue || (p.StorageType == StorageType.String && p.AsString().IsNullOrEmpty());

        // A cell cut to its column's width ends with "…", and its whole value shows when the mouse is over it.
        // Copied, every cell is whole and padded to fullWidth, the column's longest value, so the columns stay in line.
        private static void WriteCell(string text, int width, int fullWidth, bool padded, LogLevel level = LogLevel.Info, ElementLink link = null)
        {
            var cut = text.Length > width;
            var shown = cut ? text.Substring(0, width - 1) + "…" : padded ? text.PadRight(width) : text;
            var copied = padded ? text.PadRight(fullWidth) : text;

            ConsoleOutput.WriteCell(shown, copied, cut ? text : null, level, link);
        }

        // An element's id and name, as headings show it.
        private static string Title(Element element) => element.Id + "  " + (element.Name ?? ScriptEditorStrings.NoName);
    }
}
