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
    // Brushes go into each window's resources, so XAML must use DynamicResource.
    public static class DevKitTheme
    {
        public const string Auto = "auto";
        public const string Light = "light";
        public const string Dark = "dark";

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
        public const string FrameKey = "DevKit.FrameBrush";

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
            // Dark: a step above the popups' gray.
            [ToolTipBackgroundKey] = (Rgb(0x757575), Rgb(0x464C55)),
            [ToolTipTextKey] = (Rgb(0xFFFFFF), Rgb(0xE3E3E3)),
            // Gray is hard to read at 11 px on dark.
            [SecondaryTextKey] = (Rgb(0x808080), Rgb(0x9DA3AB)),
            [FrameKey] = (Rgb(0xC8C8C8), Rgb(0x434A54))
        };

        private static bool _revitDark = false;
        private static bool _announcedRevitDark;

        public static bool IsDark { get; private set; }

        // The console pane always follows Revit, it's docked among Revit's panels.
        public static bool IsRevitDark => _revitDark;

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
                return false;
            }
        }
#endif

        public static void Refresh() => Update();

        // Unknown value counts as "auto".
        private static void Update()
        {
            var setting = DevKitSettings.ThemeSetting;
            var dark = setting == Dark || setting != Light && _revitDark;
            if (dark == IsDark && _revitDark == _announcedRevitDark) return;

            IsDark = dark;
            _announcedRevitDark = _revitDark;
            Events.RaiseEach(Changed, Localization.CoreStrings.ThemeChangeFailed);
        }

        // followRevit: ignore settings, for the console pane.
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

        // Hooked on Loaded/Unloaded so closed tabs and windows don't stay on the static event.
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
            // Deferred: an element moved to another window may get Unloaded from the old one after Loaded in the new one.
            element.Unloaded += (s, e) => element.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!element.IsLoaded) Unsubscribe();
            }), System.Windows.Threading.DispatcherPriority.Background);
            if (element is Window window) window.Closed += (s, e) => Unsubscribe();

            if (applyNow) apply();
            if (element.IsLoaded) Subscribe();
        }

        // For elements that move between windows. Held weakly; apply must not capture the element.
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

        // AvalonEdit's popups live outside the window's resources, so replace the system colours.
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
