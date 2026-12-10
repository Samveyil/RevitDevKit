using RevitDevKit.Core.Output;
using System;

namespace RevitDevKit.Core
{
    internal static class Events
    {
        // Every subscriber in turn, each on its own: one that fails no longer keeps the rest from hearing of the change
        // (a theme or a language, which every window follows). Its error goes to the console. Raised from a setter bound
        // in a menu, a failure would otherwise be swallowed by the binding, unseen.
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
