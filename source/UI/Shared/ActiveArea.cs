using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace RevitDevKit.UI.Shared
{
    // Like VS: the area used last stays active while its window has focus, also after a click on the toolbar
    public static class ActiveArea
    {
        public static readonly DependencyProperty IsActiveProperty = DependencyProperty.RegisterAttached(
            "IsActive", typeof(bool), typeof(ActiveArea), new PropertyMetadata(false));

        public static bool GetIsActive(DependencyObject element) => (bool)element.GetValue(IsActiveProperty);
        public static void SetIsActive(DependencyObject element, bool value) => element.SetValue(IsActiveProperty, value);

        public static readonly DependencyProperty IsTrackedProperty = DependencyProperty.RegisterAttached(
            "IsTracked", typeof(bool), typeof(ActiveArea), new PropertyMetadata(false, OnIsTrackedChanged));

        public static bool GetIsTracked(DependencyObject element) => (bool)element.GetValue(IsTrackedProperty);
        public static void SetIsTracked(DependencyObject element, bool value) => element.SetValue(IsTrackedProperty, value);

        private static readonly ConditionalWeakTable<FrameworkElement, Group> Groups = new ConditionalWeakTable<FrameworkElement, Group>();

        private static void OnIsTrackedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (!(d is FrameworkElement area) || !(bool)e.NewValue) return;
            if (area.IsLoaded) Join(area);
            area.Loaded += (s, a) => Join(area);
        }

        // The console pane has no window of ours, it is its own group
        private static void Join(FrameworkElement area)
        {
            var window = Window.GetWindow(area);
            var root = window != null && window.GetType().Assembly == typeof(ActiveArea).Assembly ? window : area;
            Groups.GetValue(root, r => new Group(r)).Add(area);
        }

        private sealed class Group
        {
            private readonly FrameworkElement _root;
            private FrameworkElement _last;

            public Group(FrameworkElement root)
            {
                _root = root;
                root.IsKeyboardFocusWithinChanged += (s, e) => Update();
                root.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) =>
                {
                    var area = AreaOf(e.NewFocus as DependencyObject);
                    if (area == null || area == _last) return;
                    if (_last != null) SetIsActive(_last, false);
                    _last = area;
                    Update();
                }), true);
            }

            public void Add(FrameworkElement area)
            {
                _last ??= area;
                Update();
            }

            private void Update()
            {
                if (_last != null) SetIsActive(_last, _root.IsKeyboardFocusWithin);
            }

            private static FrameworkElement AreaOf(DependencyObject element)
            {
                while (element != null && !GetIsTracked(element))
                    element = (element is Visual ? VisualTreeHelper.GetParent(element) : null) ?? LogicalTreeHelper.GetParent(element);
                return element as FrameworkElement;
            }
        }
    }
}
