using RevitDevKit.Localization;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;

namespace RevitDevKit.UI.Shared
{
    // Ask, Confirm and Choose. Modal on Revit's UI thread, so the script waits and Revit stays as is.
    public partial class InputDialog : Window
    {
        private enum Mode { Ask, Confirm, ChooseOne, ChooseMany }

        private readonly Mode _mode;
        private Func<string, string> _validate;
        private List<Choice> _choices;
        private ICollectionView _view;

        private InputDialog(Mode mode, string prompt)
        {
            InitializeComponent();
            DevKitTheme.Attach(this);

            _mode = mode;
            PromptText.Text = prompt ?? string.Empty;
            PromptText.Visibility = string.IsNullOrEmpty(prompt) ? Visibility.Collapsed : Visibility.Visible;
            SetOwner();
        }

        // null if cancelled. validate returns an error text or null.
        public static string Ask(string prompt, string initial, Func<string, string> validate)
        {
            var dialog = new InputDialog(Mode.Ask, prompt) { _validate = validate };
            dialog.ValueBox.Visibility = Visibility.Visible;
            dialog.ValueBox.Text = initial ?? string.Empty;
            dialog.Loaded += (s, e) =>
            {
                dialog.ValueBox.Focus();
                dialog.ValueBox.SelectAll();
            };

            return dialog.ShowDialog() == true ? dialog.ValueBox.Text : null;
        }

        // Closing counts as No.
        public static bool Confirm(string prompt)
        {
            var dialog = new InputDialog(Mode.Confirm, prompt);
            dialog.OkButton.Content = ScriptEditorStrings.DialogYes;
            dialog.CancelButton.Content = ScriptEditorStrings.DialogNo;
            dialog.Loaded += (s, e) => dialog.OkButton.Focus();

            return dialog.ShowDialog() == true;
        }

        public static int ChooseOne(string prompt, IList<string> texts)
        {
            var dialog = Choosing(Mode.ChooseOne, prompt, texts);
            return dialog.ShowDialog() == true && dialog.ChoiceList.SelectedItem is Choice chosen ? chosen.Index : -1;
        }

        public static IList<int> ChooseMany(string prompt, IList<string> texts)
        {
            var dialog = Choosing(Mode.ChooseMany, prompt, texts);
            return dialog.ShowDialog() == true
                ? dialog._choices.Where(c => c.IsChecked).Select(c => c.Index).ToList()
                : null;
        }

        private static InputDialog Choosing(Mode mode, string prompt, IList<string> texts)
        {
            var many = mode == Mode.ChooseMany;
            var dialog = new InputDialog(mode, prompt) { Width = 460 };
            dialog._choices = texts.Select((t, i) => new Choice(i, t, many)).ToList();
            foreach (var choice in dialog._choices)
                choice.PropertyChanged += (s, e) => dialog.UpdateCount();

            dialog._view = CollectionViewSource.GetDefaultView(dialog._choices);
            dialog._view.Filter = dialog.Matches;
            dialog.ChoiceList.ItemsSource = dialog._view;
            dialog.ChoosePanel.Visibility = Visibility.Visible;
            dialog.ManyBar.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
            dialog.ChoiceList.SelectionMode = many ? SelectionMode.Extended : SelectionMode.Single;

            // Short lists don't need search.
            if (texts.Count <= 8) dialog.SearchBox.Visibility = Visibility.Collapsed;
            if (texts.Count <= 8) dialog.ChoiceList.Height = double.NaN;

            if (!many) dialog.ChoiceList.SelectedIndex = 0;
            dialog.UpdateCount();
            dialog.Loaded += (s, e) =>
            {
                if (dialog.SearchBox.Visibility == Visibility.Visible) dialog.SearchBox.Focus();
                else dialog.FocusList();
            };
            return dialog;
        }

        private bool Matches(object item)
        {
            var search = SearchBox.Text.Trim();
            return search.Length == 0 || ((Choice)item).Text.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private void OnSearchChanged(object sender, TextChangedEventArgs e)
        {
            _view?.Refresh();

            // Keep a visible row selected so Enter takes it.
            if (_mode == Mode.ChooseOne && (ChoiceList.SelectedItem == null || !Matches(ChoiceList.SelectedItem)))
                ChoiceList.SelectedIndex = _view.IsEmpty ? -1 : 0;
            UpdateCount();
        }

        // Down goes into the list, like in Revit.
        private void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Down) return;
            FocusList();
            e.Handled = true;
        }

        private void FocusList()
        {
            if (ChoiceList.Items.Count == 0) return;
            if (ChoiceList.SelectedIndex < 0) ChoiceList.SelectedIndex = 0;
            ChoiceList.UpdateLayout();
            (ChoiceList.ItemContainerGenerator.ContainerFromIndex(ChoiceList.SelectedIndex) as ListBoxItem)?.Focus();
        }

        private void OnChoiceKeyDown(object sender, KeyEventArgs e)
        {
            if (_mode != Mode.ChooseMany || e.Key != Key.Space) return;

            var selected = ChoiceList.SelectedItems.Cast<Choice>().ToList();
            var check = selected.Any(c => !c.IsChecked);
            foreach (var choice in selected) choice.IsChecked = check;
            e.Handled = true;
        }

        private void OnChoiceSelected(object sender, SelectionChangedEventArgs e) => UpdateCount();

        private void OnChoiceDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (!(ChoiceList.SelectedItem is Choice choice)) return;
            if (!(e.OriginalSource is DependencyObject source) || ItemsControl.ContainerFromElement(ChoiceList, source) == null) return;

            if (_mode == Mode.ChooseOne) Accept();
            else if (!(e.OriginalSource is CheckBox)) choice.IsChecked = !choice.IsChecked;
        }

        // Only visible rows, so "door" + Select all takes all doors.
        private void OnAllClicked(object sender, RoutedEventArgs e)
        {
            var check = AllBox.IsChecked == true;
            foreach (Choice choice in _view) choice.IsChecked = check;
        }

        private void UpdateCount()
        {
            if (_choices == null) return;

            NoMatchText.Visibility = _view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;

            if (_mode == Mode.ChooseOne)
            {
                OkButton.IsEnabled = ChoiceList.SelectedItem != null;
                return;
            }

            var shown = _view.Cast<Choice>().ToList();
            AllBox.IsChecked = shown.Count > 0 && shown.All(c => c.IsChecked) ? true : shown.Any(c => c.IsChecked) ? (bool?)null : false;
            CountText.Text = string.Format(ScriptEditorStrings.ChooseCount, _choices.Count(c => c.IsChecked), _choices.Count);
        }

        private void OnValueChanged(object sender, TextChangedEventArgs e) => ErrorText.Visibility = Visibility.Collapsed;

        private void OnOk(object sender, RoutedEventArgs e) => Accept();

        private void Accept()
        {
            if (_mode == Mode.Ask && _validate != null)
            {
                var error = _validate(ValueBox.Text);
                if (error != null)
                {
                    ErrorText.Text = error;
                    ErrorText.Visibility = Visibility.Visible;
                    ValueBox.Focus();
                    ValueBox.SelectAll();
                    return;
                }
            }

            if (_mode == Mode.ChooseOne && ChoiceList.SelectedItem == null) return;

            DialogResult = true;
        }

        // Over the editor that ran the script, else Revit.
        private void SetOwner()
        {
            try
            {
                var owner = GetActiveWindow();
                if (owner == IntPtr.Zero) owner = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
                if (owner != IntPtr.Zero) new WindowInteropHelper(this).Owner = owner;
                else WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            catch
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        private sealed class Choice : INotifyPropertyChanged
        {
            private bool _isChecked;

            public Choice(int index, string text, bool checkable)
            {
                Index = index;
                Text = text ?? string.Empty;
                CheckVisibility = checkable ? Visibility.Visible : Visibility.Collapsed;
            }

            public int Index { get; }
            public string Text { get; }
            public Visibility CheckVisibility { get; }

            public bool IsChecked
            {
                get => _isChecked;
                set
                {
                    if (_isChecked == value) return;
                    _isChecked = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }
    }
}
