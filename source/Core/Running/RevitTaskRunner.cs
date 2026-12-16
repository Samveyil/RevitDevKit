using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMPlugins.ExtStorage;
using RevitDevKit.Commands;
using RevitDevKit.Core.Output;
using RevitDevKit.Core.Show;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using RevitDevKit.Localization;

namespace RevitDevKit.Core.Running
{
    public sealed class RunRequest
    {
        public string Title { get; set; }
        public Func<object> Body { get; set; }

        public bool AutoTransaction { get; set; }

        public string TransactionName { get; set; }

        public Action<Exception> Completed { get; set; }

        // Add-in Explorer command DLL, null for a script. Debug on Repeat Last attaches the VS that has it.
        public string SourceDll { get; set; }

        // Revit warnings go to the console and are deleted, so no dialog.
        public bool HideWarnings { get; set; }

        // Called in API context after the run. Add-in Explorer opens the console pane from here.
        public Action<RunReport> Reported { get; set; }

        // Script Editor runs: draw progress and console while running.
        public bool Live { get; set; }

        // Esc in Pick, Cancel in Ask or the progress bar.
        public bool Cancelled { get; internal set; }
    }

    public sealed class RunReport
    {
        public bool Failed { get; set; }

        // Includes failures of its transactions.
        public bool HasProblems { get; set; }

        public bool HasOutput { get; set; }
    }

    public sealed class RevitTaskRunner : IExternalEventHandler
    {
        private static RevitTaskRunner _instance;
        private static ExternalEvent _event;

        private readonly ConcurrentQueue<RunRequest> _queue = new ConcurrentQueue<RunRequest>();

        // Things that need API context but print nothing, like redrawing views.
        private readonly ConcurrentQueue<Action<UIApplication>> _actions = new ConcurrentQueue<Action<UIApplication>>();

        public static void Post(Action<UIApplication> action)
        {
            if (action == null || _event == null) return;
            _instance._actions.Enqueue(action);
            _event.Raise();
        }

        internal static ExternalCommandData CurrentCommandData { get; private set; }

        public static void Initialize()
        {
            if (_instance != null) return;
            _instance = new RevitTaskRunner();
            _event = ExternalEvent.Create(_instance);
        }

        public static void Enqueue(RunRequest request)
        {
            if (request == null)
                throw new ArgumentNullException("request");

            if (_event == null)
            {
                ConsoleOutput.Error(ConsoleStrings.NotInitialized);
                return;
            }

            _instance._queue.Enqueue(request);

            var state = _event.Raise();
            if (state != ExternalEventRequest.Accepted)
                ConsoleOutput.Warning(string.Format(ConsoleStrings.RunDeferred, state));
        }

        public static void Run(RunRequest request, bool needsCommandContext)
        {
            ExecutePendingCmd.Remember(request);

            if (needsCommandContext)
            {
                if (RevitCommandBridge.TryPost(request))
                    return;

                ConsoleOutput.Warning(ConsoleStrings.NoCommandContext);
            }

            Enqueue(request);
        }

        public string GetName() => "Revit DevKit";

        public void Execute(UIApplication app)
        {
            while (_actions.TryDequeue(out var action))
            {
                try { action(app); }
                catch (Exception ex) { ConsoleOutput.Debug("DevKit: " + ex.Message); }
            }

            RunRequest request;
            while (_queue.TryDequeue(out request))
                RunOne(request, null);
        }

        internal static void RunOne(RunRequest request, ExternalCommandData commandData)
        {
            CurrentCommandData = commandData;

            var sw = Stopwatch.StartNew();
            Exception failure = null;

            ConsoleOutput.EnsureTraceListener();
            ConsoleOutput.Banner(string.Format(ConsoleStrings.RunBanner, request.Title ?? ConsoleStrings.DefaultRunTitle));

            // Option off: keep earlier runs' geometry to compare with.
            if (ConsoleOptions.ClearShownOnRun)
                ShownGeometry.Clear();

            // DevKit's own lines (banner, timing, Cancelled) don't count.
            var report = new RunReport();
            var inBody = false;
            var counting = true;
            EventHandler<LogChunkEventArgs> watch = (s, e) =>
            {
                if (!counting) return;
                if (e.Level == LogLevel.Warning || e.Level == LogLevel.Error)
                    report.HasProblems = true;
                else if (inBody && e.Level != LogLevel.System)
                    report.HasOutput = true;
            };
            ConsoleOutput.ChunkWritten += watch;

            // Only transactions committed during this request, not the user's or other add-ins'.
            var failures = FailureLog.Watch(request.HideWarnings);
            var progress = ScriptProgress.Begin(request.Live);
            Transaction transaction = null;
            try
            {
                if (request.AutoTransaction)
                {
                    var doc = RevitAPI.Document;
                    if (doc == null)
                        throw new InvalidOperationException(ConsoleStrings.AutoTransactionNoDocument);

                    transaction = new Transaction(doc, request.TransactionName ?? "DevKit");
                    transaction.Start();
                }

                inBody = true;
                object result;
                try { result = request.Body(); }
                finally { inBody = false; }

                // Cancel pressed during the last long call with no checkpoint after it.
                ScriptProgress.CheckCancelAtEnd();

                if (result is Result returned && returned == Result.Failed)
                    report.Failed = true;

                if (transaction != null)
                {
                    if (transaction.Commit() == TransactionStatus.RolledBack)
                        ConsoleOutput.Warning(ConsoleStrings.TransactionRolledBack);
                    else
                        ConsoleOutput.Debug(ConsoleStrings.TransactionCommitted);
                }

                sw.Stop();
                counting = false;
                ReportResult(result, sw.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                sw.Stop();

                var real = ex is System.Reflection.TargetInvocationException && ex.InnerException != null
                    ? ex.InnerException
                    : ex;
                var cancelled = ScriptCancelledException.Is(real);

                request.Cancelled = cancelled;
                if (cancelled) counting = false;
                else
                {
                    failure = ex;
                    report.Failed = true;
                }

                if (transaction != null && transaction.GetStatus() == TransactionStatus.Started)
                {
                    transaction.RollBack();
                    if (cancelled) ConsoleOutput.Debug(ConsoleStrings.TransactionRolledBack);
                    else ConsoleOutput.Warning(ConsoleStrings.TransactionRolledBack);
                }

                // The user's choice, not an error.
                if (cancelled)
                    ConsoleOutput.WriteLine(string.Format(ConsoleStrings.RunCancelled, sw.ElapsedMilliseconds), LogLevel.System);
                else
                    ConsoleOutput.Exception(real, string.Format(ConsoleStrings.RunFailed, sw.ElapsedMilliseconds));
            }
            finally
            {
                progress.Dispose();
                failures.Dispose();
                CurrentCommandData = null;

                ShownGeometry.RefreshIfChanged(RevitAPI.UIDocument);

                if (transaction != null) transaction.Dispose();

                ConsoleOutput.ChunkWritten -= watch;
                if (request.Reported != null)
                {
                    try { request.Reported(report); }
                    catch (Exception ex) { ConsoleOutput.Debug("DevKit: " + ex.Message); }
                }

                if (request.Completed != null)
                {
                    try { request.Completed(failure); }
                    catch (Exception ex) { ConsoleOutput.Exception(ex, ConsoleStrings.CompletedHandlerFailed); }
                }
            }
        }

        private static void ReportResult(object result, long ms)
        {
            if (result == null)
            {
                ConsoleOutput.Success(string.Format(ConsoleStrings.Done, ms));
                return;
            }

            if (result is Result revitResult)
            {
                var level = revitResult == Result.Succeeded ? LogLevel.Success : LogLevel.Warning;
                ConsoleOutput.WriteLine(string.Format(ConsoleStrings.CommandReturned, revitResult, ms), level);
                return;
            }

            ConsoleOutput.WriteLine(string.Format(ConsoleStrings.RunResult, ConsoleOutput.Format(result)), LogLevel.Success);
            ConsoleOutput.Success(string.Format(ConsoleStrings.Done, ms));
        }
    }

    // ExternalCommandData only exists inside Execute, so we PostCommand our own button and run inside it.
    internal static class RevitCommandBridge
    {
        private static RevitCommandId _commandId;
        private static bool _resolved;

        private static RevitCommandId Resolve()
        {
            if (_resolved) return _commandId;
            _resolved = true;

            foreach (var candidate in Candidates())
            {
                try
                {
                    var id = RevitCommandId.LookupCommandId(candidate);
                    if (id == null) continue;

                    _commandId = id;
                    ConsoleOutput.Debug(string.Format(ConsoleStrings.CommandContextFound, candidate));
                    return _commandId;
                }
                catch
                {
                    // Bad id format, try the next one.
                }
            }

            ConsoleOutput.Debug(ConsoleStrings.RibbonCommandNotFound);
            return null;
        }

        // Undocumented: CustomCtrl_%...%{tab}%{panel}%{pulldown}%{button}, internal names, not captions.
        private static IEnumerable<string> Candidates()
        {
            var btnName = typeof(ExecutePendingCmd).Name;

            yield return $"CustomCtrl_%CustomCtrl_%CustomCtrl_%Add-Ins%{App.PanelName}%{App.PanelName}%{btnName}";
            yield return $"CustomCtrl_%CustomCtrl_%Add-Ins%{App.PanelName}%{App.PanelName}%{btnName}";
        }

        public static bool TryPost(RunRequest request)
        {
            if (request == null) return false;

            var id = Resolve();
            if (id == null) return false;

            try
            {
                var uiApp = RevitAPI.UIApplication;

                if (uiApp == null || !uiApp.CanPostCommand(id)) return false;

                ExecutePendingCmd.SetPending(request);
                uiApp.PostCommand(id);
                return true;
            }
            catch (Exception ex)
            {
                ExecutePendingCmd.SetPending(null);
                ConsoleOutput.Debug(string.Format(ConsoleStrings.PostCommandFailed, ex.Message));
                return false;
            }
        }
    }
}
