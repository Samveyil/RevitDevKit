using RevitDevKit.UI.Shared;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RevitDevKit.UI.DllRunner
{
    public partial class AssemblyRunnerWindow : Window
    {
        // Hidden instead of closed: five MaterialDesign tabs are slow to build.
        private static readonly SingleWindow<AssemblyRunnerWindow> Single = new SingleWindow<AssemblyRunnerWindow>
        {
            HideOnClose = true,
            Reshown = w => w._model.OnWindowOpened()
        };

        // Outlives the window. Loaded assemblies stay in memory anyway, so the list stays too.
        private static AssemblyRunnerVM _vm;

        private readonly AssemblyRunnerVM _model;

        public AssemblyRunnerWindow(AssemblyRunnerVM vm)
        {
            InitializeComponent();
            DevKitTheme.Attach(this);

            _model = vm;
            DataContext = vm;

            vm.CloseRequested += OnCloseRequested;
            Closed += (s, e) => _model.CloseRequested -= OnCloseRequested;
            vm.OnWindowOpened();
        }

        private void OnCloseRequested(object sender, EventArgs e) => Close();

        // Otherwise WPF checks menu items before they get the node and a DLL's menu stays grey.
        private void SelectOnRightClick(object sender, MouseButtonEventArgs e)
        {
            var current = e.OriginalSource as DependencyObject;
            while (current != null && !(current is TreeViewItem))
                current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);

            if (current is TreeViewItem item && item.Focusable)
            {
                item.IsSelected = true;
                item.Focus();
            }
        }

        // New language: reopen on the same VM.
        static AssemblyRunnerWindow()
        {
            RevitDevKit.Localization.Language.Changed += () => Single.Reopen(old => new AssemblyRunnerWindow(_vm));
        }

        public static void ShowSingleton()
        {
            _vm ??= new AssemblyRunnerVM();
            Single.Show(() => new AssemblyRunnerWindow(_vm));
        }

        public static void CloseIfOpen() => Single.Close();
    }
}
