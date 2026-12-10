using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using BIMPlugins.ExtStorage;
using BIMPlugins.ExtStorage.Comparers;
using BIMPlugins.ExtStorage.Extensions;
using RevitDevKit.Core.Output;
using RevitDevKit.Core.Running;
using RevitDevKit.Localization;
using RevitDevKit.UI.Shared;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;

namespace RevitDevKit.ScriptApi
{
    // Asking the user while the script runs: picking in Revit, a value, yes or no, a choice from a list.
    // Esc or Cancel stops the script quietly (ScriptCancelledException), so what these return is always an answer.
    public abstract partial class ScriptBase
    {
        /// <summary>Asks the user to select an element in Revit.</summary>
        /// <param name="prompt">The hint on Revit's status bar; null: "Select an element".</param>
        /// <returns>The element selected.</returns>
        /// <remarks>Esc stops the script without an error.</remarks>
        public Element Pick(string prompt = null) => Pick<Element>(prompt);

        /// <summary>Asks the user to select an element of a category in Revit.</summary>
        /// <param name="category">The category allowed, such as BuiltInCategory.OST_Doors.</param>
        /// <param name="prompt">The hint on Revit's status bar; null: "Select an element".</param>
        /// <returns>The element selected.</returns>
        /// <remarks>Esc stops the script without an error.</remarks>
        public Element Pick(BuiltInCategory category, string prompt = null) => Pick<Element>(category, prompt);

        /// <summary>Asks the user to select an element of a class in Revit, such as Pick&lt;Wall&gt;().</summary>
        /// <typeparam name="T">The class allowed: Revit lets only its elements be selected.</typeparam>
        /// <param name="prompt">The hint on Revit's status bar; null: "Select an element".</param>
        /// <returns>The element selected.</returns>
        /// <remarks>Esc stops the script without an error.</remarks>
        public T Pick<T>(string prompt = null) where T : Element =>
            Answered(PickingDocument().PickElement<T>(prompt ?? ScriptEditorStrings.PickElementPrompt));

        /// <summary>Asks the user to select an element of a class and a category in Revit, such as Pick&lt;FamilyInstance&gt;(BuiltInCategory.OST_Doors).</summary>
        /// <typeparam name="T">The class allowed.</typeparam>
        /// <param name="category">The category allowed, such as BuiltInCategory.OST_Doors.</param>
        /// <param name="prompt">The hint on Revit's status bar; null: "Select an element".</param>
        /// <returns>The element selected.</returns>
        /// <remarks>Esc stops the script without an error.</remarks>
        public T Pick<T>(BuiltInCategory category, string prompt = null) where T : Element =>
            Answered(PickingDocument().PickElement<T>(category, prompt ?? ScriptEditorStrings.PickElementPrompt));

        /// <summary>Asks the user to select an element of a class that passes a condition, such as Pick&lt;Wall&gt;("Select a wall", w =&gt; w.Width &gt; 0.5).</summary>
        /// <typeparam name="T">The class allowed.</typeparam>
        /// <param name="prompt">The hint on Revit's status bar; null: "Select an element".</param>
        /// <param name="filter">The condition: only elements it returns true for can be selected.</param>
        /// <returns>The element selected.</returns>
        /// <remarks>Esc stops the script without an error.</remarks>
        public T Pick<T>(string prompt, Func<T, bool> filter) where T : Element =>
            Answered(PickingDocument().PickElement<T>(new ElementFilter(Allows(filter)), prompt ?? ScriptEditorStrings.PickElementPrompt));

        /// <summary>Asks the user to select elements in Revit and click Finish.</summary>
        /// <param name="prompt">The hint on Revit's status bar; null: "Select elements, then click Finish".</param>
        /// <returns>The elements selected.</returns>
        /// <remarks>Elements selected before the call are selected at the start. Esc stops the script without an error.</remarks>
        public IList<Element> PickMany(string prompt = null) => PickMany<Element>(prompt);

        /// <summary>Asks the user to select elements of a category in Revit and click Finish.</summary>
        /// <param name="category">The category allowed, such as BuiltInCategory.OST_Doors.</param>
        /// <param name="prompt">The hint on Revit's status bar; null: "Select elements, then click Finish".</param>
        /// <returns>The elements selected.</returns>
        /// <remarks>Elements of the category selected before the call are selected at the start. Esc stops the script without an error.</remarks>
        public IList<Element> PickMany(BuiltInCategory category, string prompt = null) => PickMany<Element>(category, prompt);

        /// <summary>Asks the user to select elements of a class in Revit and click Finish, such as PickMany&lt;Wall&gt;().</summary>
        /// <typeparam name="T">The class allowed.</typeparam>
        /// <param name="prompt">The hint on Revit's status bar; null: "Select elements, then click Finish".</param>
        /// <returns>The elements selected.</returns>
        /// <remarks>Elements of the class selected before the call are selected at the start. Esc stops the script without an error.</remarks>
        public IList<T> PickMany<T>(string prompt = null) where T : Element =>
            PickMany(e => e is T, prompt, (uiDoc, text) => uiDoc.PickElements<T>(text));

        /// <summary>Asks the user to select elements of a class and a category in Revit and click Finish.</summary>
        /// <typeparam name="T">The class allowed.</typeparam>
        /// <param name="category">The category allowed, such as BuiltInCategory.OST_Doors.</param>
        /// <param name="prompt">The hint on Revit's status bar; null: "Select elements, then click Finish".</param>
        /// <returns>The elements selected.</returns>
        /// <remarks>Matching elements selected before the call are selected at the start. Esc stops the script without an error.</remarks>
        public IList<T> PickMany<T>(BuiltInCategory category, string prompt = null) where T : Element =>
            PickMany(e => e is T && e.GetBuiltInCategory() == category, prompt, (uiDoc, text) => uiDoc.PickElements<T>(category, text));

        /// <summary>Asks the user to select elements of a class that pass a condition and click Finish.</summary>
        /// <typeparam name="T">The class allowed.</typeparam>
        /// <param name="prompt">The hint on Revit's status bar; null: "Select elements, then click Finish".</param>
        /// <param name="filter">The condition: only elements it returns true for can be selected.</param>
        /// <returns>The elements selected.</returns>
        /// <remarks>Matching elements selected before the call are selected at the start. Esc stops the script without an error.</remarks>
        public IList<T> PickMany<T>(string prompt, Func<T, bool> filter) where T : Element
        {
            var allows = Allows(filter);
            return PickMany(allows, prompt, (uiDoc, text) => uiDoc.PickElements<T>(new ElementFilter(allows), text));
        }

        /// <summary>Asks the user to pick a point on the active view's work plane.</summary>
        /// <param name="prompt">The hint on Revit's status bar; null: "Pick a point".</param>
        /// <returns>The point picked.</returns>
        /// <remarks>The view needs a work plane: a plan, a section, or a 3D view with one set. Esc stops the script without an error.</remarks>
        public XYZ PickPoint(string prompt = null) =>
            Answered(PickingDocument().PickPoint(prompt ?? ScriptEditorStrings.PickPointPrompt));

        /// <summary>Asks the user to pick a point on the active view's work plane, with the snaps given.</summary>
        /// <param name="snaps">The snaps allowed, such as ObjectSnapTypes.Endpoints | ObjectSnapTypes.Midpoints.</param>
        /// <param name="prompt">The hint on Revit's status bar; null: "Pick a point".</param>
        /// <returns>The point picked.</returns>
        /// <remarks>Esc stops the script without an error.</remarks>
        public XYZ PickPoint(ObjectSnapTypes snaps, string prompt = null) =>
            Answered(PickingDocument().PickPoint(snaps, prompt ?? ScriptEditorStrings.PickPointPrompt));

        /// <summary>Asks the user for a text in a small window.</summary>
        /// <param name="prompt">The question, such as "Mark prefix".</param>
        /// <param name="defaultValue">The text the box starts with.</param>
        /// <returns>The text entered.</returns>
        /// <remarks>Cancel or Esc stops the script without an error.</remarks>
        public string Ask(string prompt, string defaultValue = "") =>
            Answered(InputDialog.Ask(prompt, defaultValue, null));

        /// <summary>Asks the user for a value in a small window, such as Ask&lt;double&gt;("Offset, mm").</summary>
        /// <typeparam name="T">The type of the value: a number, an enum, or any type with a TypeConverter.</typeparam>
        /// <param name="prompt">The question.</param>
        /// <returns>The value entered.</returns>
        /// <remarks>A number takes a point or a comma. A value that does not fit is not accepted. Cancel or Esc stops the script without an error.</remarks>
        public T Ask<T>(string prompt) => AskValue<T>(prompt, string.Empty);

        /// <summary>Asks the user for a value in a small window, such as Ask&lt;double&gt;("Offset, mm", 500).</summary>
        /// <typeparam name="T">The type of the value: a number, an enum, or any type with a TypeConverter.</typeparam>
        /// <param name="prompt">The question.</param>
        /// <param name="defaultValue">The value the box starts with.</param>
        /// <returns>The value entered.</returns>
        /// <remarks>A number takes a point or a comma. A value that does not fit is not accepted. Cancel or Esc stops the script without an error.</remarks>
        public T Ask<T>(string prompt, T defaultValue) =>
            AskValue<T>(prompt, defaultValue is IFormattable f ? f.ToString(null, CultureInfo.CurrentCulture) : defaultValue?.ToString());

        /// <summary>Asks the user a question with the answers Yes and No.</summary>
        /// <param name="prompt">The question, such as "Renumber 12 doors?".</param>
        /// <returns>true for Yes; false for No, Esc or closing the window.</returns>
        /// <remarks>Unlike the other questions, No does not stop the script: the script decides what to do.</remarks>
        public bool Confirm(string prompt) => InputDialog.Confirm(prompt);

        /// <summary>Asks the user to choose one item from a list, such as Choose("Level", All&lt;Level&gt;(), l =&gt; l.Name).</summary>
        /// <typeparam name="T">The type of the items.</typeparam>
        /// <param name="prompt">The question.</param>
        /// <param name="items">The items to choose from.</param>
        /// <param name="text">How each item is shown; null: as Print writes it.</param>
        /// <param name="sort">
        /// true: the list is sorted by the text shown, numbers by value ("Level 2" before "Level 10");
        /// false: the items stay in their order, such as levels by elevation.
        /// </param>
        /// <returns>The item chosen.</returns>
        /// <remarks>A long list has a search box. Double click or Enter chooses. Cancel or Esc stops the script without an error.</remarks>
        public T Choose<T>(string prompt, IEnumerable<T> items, Func<T, object> text = null, bool sort = true)
        {
            var choices = Choices(items, text, sort);
            var index = InputDialog.ChooseOne(prompt, choices.Select(c => c.Text).ToList());
            if (index < 0) throw new ScriptCancelledException();
            return choices[index].Item;
        }

        /// <summary>Asks the user to check items in a list, such as ChooseMany("Wall types", All&lt;WallType&gt;(), t =&gt; t.Name).</summary>
        /// <typeparam name="T">The type of the items.</typeparam>
        /// <param name="prompt">The question.</param>
        /// <param name="items">The items to choose from.</param>
        /// <param name="text">How each item is shown; null: as Print writes it.</param>
        /// <param name="sort">
        /// true: the list is sorted by the text shown, numbers by value ("Level 2" before "Level 10");
        /// false: the items stay in their order.
        /// </param>
        /// <returns>The items checked, in the order the list shows them; empty if none.</returns>
        /// <remarks>A long list has a search box; Select all checks what the search shows. Cancel or Esc stops the script without an error.</remarks>
        public IList<T> ChooseMany<T>(string prompt, IEnumerable<T> items, Func<T, object> text = null, bool sort = true)
        {
            var choices = Choices(items, text, sort);
            var indexes = InputDialog.ChooseMany(prompt, choices.Select(c => c.Text).ToList());
            if (indexes == null) throw new ScriptCancelledException();
            return indexes.Select(i => choices[i].Item).ToList();
        }

        private static T Answered<T>(T answer) where T : class => answer ?? throw new ScriptCancelledException();

        private static UIDocument PickingDocument() =>
            RevitAPI.UIDocument ?? throw new InvalidOperationException(ScriptEditorStrings.NoDocument);

        // ExtStorage picks; with matching elements already selected, Revit's own PickObjects starts from them,
        // which ExtStorage does not offer.
        private static IList<T> PickMany<T>(Func<Element, bool> allows, string prompt, Func<UIDocument, string, IList<T>> pick) where T : Element
        {
            var uiDoc = PickingDocument();
            var text = prompt ?? ScriptEditorStrings.PickElementsPrompt;

            var selected = uiDoc.ToSelectedElements().Where(e => e != null && Safely(allows, e)).ToList();
            if (selected.Count == 0)
                return Answered(pick(uiDoc, text));

            try
            {
                var preSelected = selected.Select(e => new Reference(e)).ToList();
                var doc = uiDoc.Document;
                return uiDoc.Selection.PickObjects(ObjectType.Element, new ElementFilter(allows), text, preSelected)
                    .Select(r => doc.GetElement(r))
                    .OfType<T>()
                    .ToList();
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                throw new ScriptCancelledException();
            }
        }

        private static Func<Element, bool> Allows<T>(Func<T, bool> filter) where T : Element
        {
            if (filter == null) return e => e is T;
            return e => e is T t && filter(t);
        }

        // A condition that throws on some element (a parameter it lacks) only keeps that element out.
        private static bool Safely(Func<Element, bool> allows, Element element)
        {
            try { return allows(element); }
            catch { return false; }
        }

        private sealed class ElementFilter : ISelectionFilter
        {
            private readonly Func<Element, bool> _allows;

            public ElementFilter(Func<Element, bool> allows) => _allows = allows;

            public bool AllowElement(Element element) => element != null && Safely(_allows, element);

            public bool AllowReference(Reference reference, XYZ position) => true;
        }

        private T AskValue<T>(string prompt, string initial)
        {
            var type = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            var nullable = !type.IsValueType || type != typeof(T);
            object value = null;

            string Check(string text)
            {
                var trimmed = text.Trim();
                if (trimmed.Length == 0)
                {
                    value = null;
                    return nullable && type != typeof(string) || type == typeof(string) ? null : ScriptEditorStrings.AskEmpty;
                }

                return TryParse(trimmed, type, out value);
            }

            var answer = InputDialog.Ask(prompt, initial, Check);
            if (answer == null) throw new ScriptCancelledException();

            // The text was checked on OK; parsed again here, in case the dialog kept a value of an earlier check.
            Check(answer);
            if (type == typeof(string)) return (T)(object)answer;
            return value == null ? default : (T)value;
        }

        // Numbers take a point or a comma and spaces between digits: "1 500,5" and "1500.5" are one number.
        private static string TryParse(string text, Type type, out object value)
        {
            value = null;
            if (type == typeof(string))
            {
                value = text;
                return null;
            }

            var digits = text.Replace(" ", string.Empty).Replace(" ", string.Empty).Replace(" ", string.Empty);

            if (type == typeof(decimal))
            {
                if (!decimal.TryParse(digits.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var exact))
                    return ScriptEditorStrings.AskNotNumber;
                value = exact;
                return null;
            }

            if (type == typeof(double) || type == typeof(float))
            {
                if (!double.TryParse(digits.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                    || double.IsNaN(number) || double.IsInfinity(number))
                    return ScriptEditorStrings.AskNotNumber;
                value = type == typeof(float) ? (object)(float)number : number;
                return null;
            }

            if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte)
                || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort) || type == typeof(sbyte))
            {
                if (!decimal.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole))
                    return ScriptEditorStrings.AskNotWholeNumber;

                try { value = Convert.ChangeType(whole, type, CultureInfo.InvariantCulture); }
                catch (OverflowException) { return string.Format(ScriptEditorStrings.AskNotValue, text); }
                return null;
            }

            try
            {
                var converter = TypeDescriptor.GetConverter(type);
                if (converter.CanConvertFrom(typeof(string)))
                {
                    value = converter.ConvertFromString(null, CultureInfo.CurrentCulture, text);
                    if (value != null) return null;
                }
            }
            catch
            {
                // not a value of this type
            }

            return string.Format(ScriptEditorStrings.AskNotValue, text);
        }

        // The items with the text each is shown by, sorted as Dump sorts parameters when asked to; equal texts keep their order.
        private static List<(T Item, string Text)> Choices<T>(IEnumerable<T> items, Func<T, object> text, bool sort)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));

            var choices = items.Select(item => (Item: item, Text: Shown(item, text))).ToList();
            if (choices.Count == 0) throw new InvalidOperationException(ScriptEditorStrings.ChooseNothing);

            return sort ? choices.OrderBy(c => c.Text, NaturalComparer.CurrentCultureIgnoreCase).ToList() : choices;
        }

        private static string Shown<T>(T item, Func<T, object> text)
        {
            try { return OneLine(ConsoleOutput.Format(text == null ? item : text(item))); }
            catch (Exception ex) { return "<" + ex.Message + ">"; }
        }
    }
}
