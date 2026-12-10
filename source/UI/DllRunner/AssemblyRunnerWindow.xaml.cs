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
        // Hidden, not closed, on every run and by its close button: five tabs of MaterialDesign take a while to build,
        // and the window comes back at once with its tab, scroll and selection. Shown again, it refreshes as when built.
        private static readonly SingleWindow<AssemblyRunnerWindow> Single = new SingleWindow<AssemblyRunnerWindow>
        {
            HideOnClose = true,
            Reshown = w => w._model.OnWindowOpened()
        };

        // The VM outlives the window: it closes on every run, and on .NET Framework the loaded
        // assemblies stay in memory anyway, so the list should stay too.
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

        // A right click selects the node under it first, as in Visual Studio, and the context menu acts on that node.
        // Used by the Commands and Dependencies trees. Without it the menu of a DLL stays grey: WPF checks its items before they get the node and does not check
        // them again, while a new selection makes the commands check again. Nodes that cannot be selected are skipped.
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

        // A new language: the window opens again in it, on the same view model.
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
