using Autodesk.Revit.DB;
using BIMPlugins.ExtStorage;
using BIMPlugins.ExtStorage.Extensions;
#if !NETFRAMEWORK
using HarmonyLib;
#endif
using RevitDevKit.Core.Output;
using System;
using System.Collections;
using System.Linq;
using RevitDevKit.Localization;

namespace RevitDevKit.Core.Show
{
    // Lets add-ins show geometry without referencing DevKit: Debug.WriteLine(solid, "Red: axis").
    internal static class TraceShow
    {
        // true: it was geometry and is handled (drawn or warned about).
        public static bool TryShow(object value, string category)
        {
            if (!IsGeometry(value, 0))
                return false;

            try
            {
                if (!ShownGeometry.IsApiThread)
                {
                    ConsoleOutput.Warning(string.Format(CoreStrings.TraceShowBackground, value.GetType().Name));
                    return true;
                }

                ParseCategory(category, out var color, out var label);
                ShownGeometry.Show(DocumentOf(value), value, color, label);
                ShownGeometry.RequestRefresh();
            }
            catch (Exception ex)
            {
                // Must never throw into the calling add-in.
                ConsoleOutput.Warning(string.Format(CoreStrings.TraceShowFailed, value.GetType().Name, ex.Message));
            }

            return true;
        }

#if !NETFRAMEWORK
        // .NET's Debug passes listeners text instead of the object, Trace is fine
        public static void HookDebug()
        {
            var harmony = new Harmony("RevitDevKit.DebugShow");
            foreach (var name in new[] { nameof(System.Diagnostics.Debug.Write), nameof(System.Diagnostics.Debug.WriteLine) })
            {
                try
                {
                    var type = typeof(System.Diagnostics.Debug);
                    harmony.Patch(type.GetMethod(name, new[] { typeof(object) }),
                        prefix: new HarmonyMethod(typeof(TraceShow), nameof(BeforeDebug)));
                    harmony.Patch(type.GetMethod(name, new[] { typeof(object), typeof(string) }),
                        prefix: new HarmonyMethod(typeof(TraceShow), nameof(BeforeDebugWithCategory)));
                }
                catch (Exception ex)
                {
                    ConsoleOutput.Warning(string.Format(CoreStrings.HookFailed, "Debug." + name, ex.Message));
                }
            }
        }

        private static bool BeforeDebug(object __0) => !TryShow(__0, null);

        private static bool BeforeDebugWithCategory(object __0, string __1) => !TryShow(__0, __1);
#endif

        // ElementId is skipped: Debug.WriteLine(id) is a common way to print the number.
        private static bool IsGeometry(object value, int depth)
        {
            switch (value)
            {
                case null:
                case string _:
                case ElementId _:
                    return false;
                case GeometryObject _:
                case XYZ _:
                case BoundingBoxXYZ _:
                case Outline _:
                case LocationPoint _:
                case LocationCurve _:
                case Element _:
                case Reference _:
                    return true;
                case IEnumerable items when depth < 3:
                    var any = false;
                    foreach (var item in items)
                    {
                        if (!IsGeometry(item, depth + 1))
                            return false;
                        any = true;
                    }
                    return any;
                default:
                    return false;
            }
        }

        internal static void ParseCategory(string category, out Color color, out string label)
        {
            color = null;
            label = null;
            if (category.IsNullOrWhiteSpace())
                return;

            var text = category.Trim();
            var colon = text.IndexOf(':');
            color = ShownGeometry.ColorByName(colon >= 0 ? text.Substring(0, colon) : text);

            if (color == null)
                label = text;
            else if (colon >= 0 && text.Length > colon + 1)
                label = text.Substring(colon + 1).Trim();

            if (label.IsNullOrEmpty())
                label = null;
        }

        // Elements go to their own document, the rest to the active one.
        private static Document DocumentOf(object value)
        {
            var element = value as Element
                          ?? (value is IEnumerable items && !(value is GeometryElement) ? items.OfType<Element>().FirstOrDefault() : null);
            if (element != null)
                return element.Document;

            try
            {
                return RevitAPI.Document;
            }
            catch
            {
                return null; // no document open
            }
        }
    }
}
