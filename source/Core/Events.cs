using RevitDevKit.Core.Output;
using System;

namespace RevitDevKit.Core
{
    internal static class Events
    {
        // One failing subscriber mustn't stop the rest, and from a bound setter the error would vanish.
        public static void RaiseEach(Action handlers, string what)
        {
            if (handlers == null) return;

            foreach (Action handler in handlers.GetInvocationList())
            {
                try
                {
                    handler();
                }
                catch (Exception ex)
                {
                    ConsoleOutput.Exception(ex, what);
                }
            }
        }
    }
}
