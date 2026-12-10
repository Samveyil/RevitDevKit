using Autodesk.Revit.UI;
using BIMPlugins.MaterialDesign;
using MaterialDesignThemes.Wpf;
using RevitDevKit.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace RevitDevKit.UI.Shared
{
    // Light or dark for every DevKit window, as settings.json says: "auto" follows Revit's theme, which can be dark from
    // Revit 2024 on, and changes with it while the windows are open. Each window calls Attach once: MaterialDesign's
    // BIMPluginsTheme of its Theme.xaml takes the theme, and DevKit's own brushes go into the window's resources under
    // the keys below, so XAML takes them as DynamicResource. Code that draws by itself (the editor, the console's output)
    // reads IsDark or the brushes, and Track re-applies it on a change.
    public static class DevKitTheme
    {
        public const string Auto = "auto";
        public const string Light = "light";
        public const string Dark = "dark";

        // Window background and text: white and black as before in the light theme, Revit's dark gray in the dark one.
        public const string WindowBackgroundKey = "DevKit.WindowBackgroundBrush";
        public const string TextKey = "DevKit.TextBrush";
        public const string IconKey = "IconBrush";
        public const string SelectedTabKey = "SelectedTabBrush";
        public const string SeparatorKey = "DevKit.SeparatorBrush";
        public const string ErrorKey = "DevKit.ErrorBrush";
        public const string WarningKey = "DevKit.WarningBrush";
        public const string SuccessKey = "DevKit.SuccessBrush";
        public const string DebugKey = "DevKit.DebugBrush";
        public const string SystemKey = "DevKit.SystemBrush";
        public const string NoticeBackgroundKey = "DevKit.NoticeBackgroundBrush";
        public const string NoticeTextKey = "DevKit.NoticeTextBrush";
        public const string HeaderBackgroundKey = "DevKit.HeaderBackgroundBrush";
        public const string RowHoverKey = "DevKit.RowHoverBrush";
        public const string RowPressedKey = "DevKit.RowPressedBrush";
        public const string EditorBackgroundKey = "DevKit.EditorBackgroundBrush";
        public const string EditorTextKey = "DevKit.EditorTextBrush";
        public const string ToolTipBackgroundKey = "DevKit.ToolTipBackgroundBrush";
        public const string ToolTipTextKey = "DevKit.ToolTipTextBrush";
        public const string SecondaryTextKey = "DevKit.SecondaryTextBrush";

        // Light, then dark.
        private static readonly Dictionary<string, (Color Light, Color Dark)> Palette = new Dictionary<string, (Color, Color)>
        {
            [WindowBackgroundKey] = (Rgb(0xFFFFFF), Rgb(0x1F2329)),
            [TextKey] = (Rgb(0x000000), Rgb(0xE3E3E3)),
            [IconKey] = (Argb(0xCC000000), Argb(0xCCFFFFFF)),
            [SelectedTabKey] = (Argb(0x0F000000), Argb(0x12FFFFFF)),
            [SeparatorKey] = (Argb(0x33000000), Argb(0x33FFFFFF)),
            [ErrorKey] = (Rgb(0xC62828), Rgb(0xF28B82)),
            [WarningKey] = (Rgb(0xB26A00), Rgb(0xFFB74D)),
            [SuccessKey] = (Rgb(0x006400), Rgb(0x81C995)),
            [DebugKey] = (Rgb(0x808080), Rgb(0x8C8C8C)),
            [SystemKey] = (Rgb(0x00008B), Rgb(0x8AB4F8)),
            [NoticeBackgroundKey] = (Rgb(0xFFF4E5), Rgb(0x3A2E1C)),
            [NoticeTextKey] = (Rgb(0x8A4B00), Rgb(0xFFCC80)),
            [HeaderBackgroundKey] = (Argb(0x0A000000), Argb(0x0DFFFFFF)),
            [RowHoverKey] = (Argb(0x14000000), Argb(0x1AFFFFFF)),
            [RowPressedKey] = (Argb(0x26000000), Argb(0x33FFFFFF)),
            [EditorBackgroundKey] = (Rgb(0xFFFFFF), Rgb(0x1A1D22)),
            [EditorTextKey] = (Rgb(0x000000), Rgb(0xDCDCDC)),
            // Light: MaterialDesign's own; dark: a gray a step above the popups', with the windows' text.
            [ToolTipBackgroundKey] = (Rgb(0x757575), Rgb(0x464C55)),
            [ToolTipTextKey] = (Rgb(0xFFFFFF), Rgb(0xE3E3E3)),
            // Details, hints and numbers: Gray as before in the light theme, lighter on the dark one, where Gray is hard
            // to read at 11 px.
            [SecondaryTextKey] = (Rgb(0x808080), Rgb(0x9DA3AB))
        };

        private static bool _revitDark;
        private static bool _announcedRevitDark;

        // The windows' theme, as the settings menu says.
        public static bool IsDark { get; private set; }

        // Revit's own theme, which the console pane always has: docked among Revit's panels, it looks like them.
        public static bool IsRevitDark => _revitDark;

        // Raised on the UI thread when the windows' theme or Revit's changes while Revit runs.
        public static event Action Changed;

        public static void Initialize(UIControlledApplication application)
        {
#if R2024_OR_GREATER
            application.ThemeChanged += OnRevitThemeChanged;
            _revitDark = RevitIsDark();
#endif
            Update();
        }

        public static void Shutdown(UIControlledApplication application)
        {
#if R2024_OR_GREATER
            application.ThemeChanged -= OnRevitThemeChanged;
#endif
        }

#if R2024_OR_GREATER
        private static void OnRevitThemeChanged(object sender, Autodesk.Revit.UI.Events.ThemeChangedEventArgs e)
        {
            if (e.ThemeChangedType != ThemeType.UITheme) return;
            _revitDark = RevitIsDark();
            Update();
        }

        private static bool RevitIsDark()
        {
            try
            {
                return UIThemeManager.CurrentTheme == UITheme.Dark;
            }
            catch
            {
                return false; // the theme is cosmetic: light when Revit cannot tell
            }
        }
#endif

        // After DevKitSettings.ThemeSetting changes: the windows take it at once.
        public static void Refresh() => Update();

        // An unknown value in settings.json counts as "auto".
        private static void Update()
        {
            var setting = DevKitSettings.ThemeSetting;
            var dark = setting == Dark || setting != Light && _revitDark;
            if (dark == IsDark && _revitDark == _announcedRevitDark) return;

            IsDark = dark;
            _announcedRevitDark = _revitDark;
            Events.RaiseEach(Changed, Localization.CoreStrings.ThemeChangeFailed);
        }

        // The window's or the page's theme, now and after every change until it closes. followRevit: Revit's theme
        // whatever the settings say, for the console pane.
        public static void Attach(FrameworkElement root, bool followRevit = false)
        {
            Apply(root.Resources, followRevit ? IsRevitDark : IsDark);
            if (root is Window window) TitleBar.Follow(window);

            Track(root, () =>
            {
                Apply(root.Resources, followRevit ? IsRevitDark : IsDark);
                if (root is Window w) TitleBar.Apply(w);
            }, applyNow: false);
        }

        // apply runs on Loaded and on every theme change while the element is loaded: an element that leaves the tree
        // (a closed tab, a closed window) no longer holds on to the static event.
        public static void Track(FrameworkElement element, Action apply, bool applyNow = true)
        {
            var subscribed = false;

            void OnChanged()
            {
                if (element.Dispatcher.CheckAccess()) apply();
                else element.Dispatcher.BeginInvoke(apply);
            }

            void Subscribe()
            {
                if (subscribed) return;
                subscribed = true;
                Changed += OnChanged;
            }

            void Unsubscribe()
            {
                if (!subscribed) return;
                subscribed = false;
                Changed -= OnChanged;
            }

            element.Loaded += (s, e) =>
            {
                apply();
                Subscribe();
            };
            // Not at once: an element moved to another window (the editor of a tab, when the window opens again in another
            // language) may hear Unloaded from the old window after Loaded in the new one, and would stop following the
            // theme while shown. Once the moves are done, it leaves only if it is still out of every window.
            element.Unloaded += (s, e) => element.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!element.IsLoaded) Unsubscribe();
            }), System.Windows.Threading.DispatcherPriority.Background);
            if (element is Window window) window.Closed += (s, e) => Unsubscribe();

            if (applyNow) apply();
            if (element.IsLoaded) Subscribe();
        }

        // For an element that moves between windows (the editor of a tab, kept for the tab's life and moved to the window
        // that opens again in another language): it follows every change for as long as it lives, wherever it is, with no
        // reliance on Loaded and Unloaded. The event holds it weakly, so a closed tab's editor is still collected;
        // apply gets the element and must not capture it.
        public static void Follow<T>(T element, Action<T> apply) where T : FrameworkElement
        {
            var weak = new WeakReference<T>(element);
            Action handler = null;
            handler = () =>
            {
                if (!weak.TryGetTarget(out var target))
                {
                    Changed -= handler;
                    return;
                }

                if (target.Dispatcher.CheckAccess()) apply(target);
                else target.Dispatcher.BeginInvoke(new Action(() => apply(target)));
            };

            Changed += handler;
            element.Loaded += (s, e) => apply((T)s);
            apply(element);
        }

        public static Brush GetBrush(string key) => Frozen(IsDark ? Palette[key].Dark : Palette[key].Light);

        // A window of its own that AvalonEdit opens over the editor (the completion list, the overloads), outside the
        // editor window's resources: Windows' own colours, which the default styles of its controls use, are replaced.
        public static void ApplyToPopup(Window popup)
        {
            if (!IsDark) return;

            var background = Frozen(Rgb(0x2A2F36));
            var text = GetBrush(TextKey);
            popup.Resources[SystemColors.WindowBrushKey] = background;
            popup.Resources[SystemColors.ControlBrushKey] = background;
            popup.Resources[SystemColors.InfoBrushKey] = background;
            popup.Resources[SystemColors.WindowTextBrushKey] = text;
            popup.Resources[SystemColors.ControlTextBrushKey] = text;
            popup.Resources[SystemColors.InfoTextBrushKey] = text;
            popup.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = Frozen(Rgb(0x3E4550));
            popup.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = text;
            popup.Background = background;
            popup.Foreground = text;
            popup.BorderBrush = Frozen(Rgb(0x4E555E));
        }

        private static void Apply(ResourceDictionary resources, bool dark)
        {
            foreach (var theme in Themes(resources))
                theme.BaseTheme = dark ? BaseTheme.Dark : BaseTheme.Light;

            foreach (var pair in Palette)
                resources[pair.Key] = Frozen(dark ? pair.Value.Dark : pair.Value.Light);
        }

        private static IEnumerable<BIMPluginsTheme> Themes(ResourceDictionary resources) =>
            resources.MergedDictionaries.SelectMany(d => d is BIMPluginsTheme theme ? new[] { theme } : Themes(d));

        private static Color Rgb(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        private static Color Argb(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

        private static SolidColorBrush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
