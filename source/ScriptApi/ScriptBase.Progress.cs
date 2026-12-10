using RevitDevKit.Core.Running;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitDevKit.ScriptApi
{
    // Progress in Script Editor's status bar and a Cancel button, while the script works. Run from elsewhere (Repeat
    // Last, a closed editor) they only count and never stop the script.
    public abstract partial class ScriptBase
    {
        /// <summary>Runs an action for each item with a progress bar in Script Editor's status bar, such as Progress("Checking walls", walls, w =&gt; { ... }).</summary>
        /// <typeparam name="T">The type of the items.</typeparam>
        /// <param name="text">The text next to the bar.</param>
        /// <param name="items">The items; a lazy query is gone through once, to a list, so that the bar knows how many.</param>
        /// <param name="action">What to do with each item. return in it goes on to the next item.</param>
        /// <remarks>
        /// The console shows the output while it runs. Cancel in the status bar, or Esc, stops the script before the
        /// next item without an error; the transaction of the step in progress rolls back.
        /// A Progress inside the action shows instead of it until it ends.
        /// </remarks>
        public void Progress<T>(string text, IEnumerable<T> items, Action<T> action)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (action == null) throw new ArgumentNullException(nameof(action));

            var list = items as IList<T> ?? items.ToList();
            using (var loop = ScriptProgress.Push(text, list.Count))
            {
                foreach (var item in list)
                {
                    action(item);
                    loop.Step();
                }
            }
        }

        /// <summary>
        /// Runs an action for each item with a progress bar whose text names the item at work, such as
        /// Progress(views, v =&gt; "Exporting " + v.Name, v =&gt; { ... }).
        /// </summary>
        /// <typeparam name="T">The type of the items.</typeparam>
        /// <param name="items">The items; a lazy query is gone through once, to a list, so that the bar knows how many.</param>
        /// <param name="text">The text next to the bar for an item, shown while its action runs.</param>
        /// <param name="action">What to do with each item. return in it goes on to the next item.</param>
        /// <remarks>
        /// For long steps, such as exporting views: the bar says which one is at work. A text that throws shows as empty.
        /// Cancel in the status bar, or Esc, stops the script before the next item without an error.
        /// </remarks>
        public void Progress<T>(IEnumerable<T> items, Func<T, string> text, Action<T> action)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (text == null) throw new ArgumentNullException(nameof(text));
            if (action == null) throw new ArgumentNullException(nameof(action));

            var list = items as IList<T> ?? items.ToList();
            using (var loop = ScriptProgress.Push(null, list.Count))
            {
                foreach (var item in list)
                {
                    string shown;
                    try { shown = text(item); }
                    catch { shown = string.Empty; }

                    loop.Next(shown);
                    action(item);
                    loop.Step();
                }
            }
        }

        /// <summary>Runs an action a number of times with a progress bar in Script Editor's status bar, such as Progress("Exporting", views.Count, i =&gt; { ... }).</summary>
        /// <param name="text">The text next to the bar.</param>
        /// <param name="count">How many times.</param>
        /// <param name="action">What to do each time; it gets the index, from 0. return in it goes on to the next index.</param>
        /// <remarks>Cancel in the status bar, or Esc, stops the script before the next index without an error.</remarks>
        public void Progress(string text, int count, Action<int> action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));

            using (var loop = ScriptProgress.Push(text, Math.Max(0, count)))
            {
                for (var i = 0; i < count; i++)
                {
                    action(i);
                    loop.Step();
                }
            }
        }

        /// <summary>Shows how far the script is, such as Progress(i + 1, views.Count, "Exporting views").</summary>
        /// <param name="done">How many are done.</param>
        /// <param name="total">How many there are; 0: a moving bar without a count.</param>
        /// <param name="text">The text next to the bar; null keeps the last one.</param>
        /// <remarks>Stops the script without an error if the user pressed Cancel.</remarks>
        public void Progress(int done, int total, string text = null) => ScriptProgress.Set(done, Math.Max(0, total), text);

        /// <summary>Shows what the script is doing, with a moving bar without a count, such as Progress("Saving").</summary>
        /// <param name="text">The text next to the bar.</param>
        /// <remarks>Stops the script without an error if the user pressed Cancel.</remarks>
        public void Progress(string text) => ScriptProgress.Set(0, 0, text);

        /// <summary>Stops the script without an error if the user pressed Cancel; draws the editor and the console if it is time.</summary>
        /// <remarks>For a long piece of work without Progress, such as a loop over thousands of faces.</remarks>
        public void CheckCancel() => ScriptProgress.CheckCancel();
    }
}
