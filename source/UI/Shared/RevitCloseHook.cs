using System;
using System.Windows.Forms;

namespace RevitDevKit.UI.Shared
{
    // ApplicationClosing comes when our windows are already destroyed
    internal sealed class RevitCloseHook : NativeWindow
    {
        private const int WM_CLOSE = 0x0010;

        private readonly Func<bool> _canClose;

        public RevitCloseHook(Func<bool> canClose)
        {
            _canClose = canClose;
            AssignHandle(RevitWindow.Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_CLOSE && !_canClose()) return;
            base.WndProc(ref m);
        }
    }
}
