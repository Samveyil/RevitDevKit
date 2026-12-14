using Autodesk.Revit.UI;
using RevitDevKit.Core.Output;
using System;
using System.Windows.Controls;
using RevitDevKit.Localization;
using RevitDevKit.UI.Shared;

namespace RevitDevKit.UI.Console
{
    // Panes can only be registered in OnStartup and shown from API context.
    public sealed class ConsolePane : IDockablePaneProvider
    {
        public static readonly DockablePaneId Id = new DockablePaneId(new Guid("6b0f6c2e-5a2d-4c8e-9a43-2f1d8e7b5c91"));

        public const string Title = "DevKit Console";

        public static void Register(UIControlledApplication application)
        {
            application.RegisterDockablePane(Id, Title, new ConsolePane());
        }

        public static void Show(UIApplication application)
        {
            application.GetDockablePane(Id).Show();
        }

        public static void Toggle(UIApplication application)
        {
            var pane = application.GetDockablePane(Id);
            if (pane.IsShown())
                pane.Hide();
            else
                pane.Show();
        }

        public static void TryShow(UIApplication application)
        {
            if (application == null) return;

            try
            {
                Show(application);
            }
            catch (Exception ex)
            {
                ConsoleOutput.Debug(string.Format(ConsoleStrings.PaneShowFailed, ex.Message));
            }
        }

        public void SetupDockablePane(DockablePaneProviderData data)
        {
            data.FrameworkElement = new ConsolePage();
            // Only used until Revit saves a layout for the pane.
            var state = new DockablePaneState { DockPosition = DockPosition.Bottom };
            state.SetFloatingRectangle(new Autodesk.Revit.DB.Rectangle(200, 200, 1100, 500));
#if R2020_OR_GREATER
            state.MinimumHeight = 250;
            state.MinimumWidth = 400;
#endif
            data.InitialState = state;
            data.VisibleByDefault = false;
        }
    }

    public partial class ConsolePage : Page
    {
        public ConsolePage()
        {
            InitializeComponent();
            DevKitTheme.Attach(this, followRevit: true);
            DataContext = new ConsoleVM();

            // Revit keeps the pane for the session, so on a new language only the console inside is rebuilt.
            Localization.Language.Changed += () =>
            {
                if (!(Content is ConsoleView old)) return;
                var view = new ConsoleView { Margin = old.Margin, IsPersistent = true };
                view.TakeOutputFrom(old);
                Content = view;
            };
        }
    }
}
