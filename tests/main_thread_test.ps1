# Exercise queue state transitions with a controllable ExternalEvent. Revit itself is not launched.
$ErrorActionPreference = 'Stop'
$source = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '..\plugin\Bridge\MainThread.cs')
$checks = @'
public interface IExternalEventHandler {}
public class UIApplication {}
public enum ExternalEventRequest { Accepted, Pending, Denied }
public class ExternalEvent {
    public static ExternalEventRequest Next = ExternalEventRequest.Accepted;
    public static ExternalEvent Create(IExternalEventHandler handler) => new ExternalEvent();
    public ExternalEventRequest Raise() => Next;
    public void Dispose() {}
}
public static class QueueChecks {
    static int ran, cancelled;
    static void Post() => MainThread.Post(app => ran++, () => cancelled++);
    public static void Run() {
        MainThread.Init();
        for (int i = 0; i < 100; i++) {
            try { MainThread.Run(app => throw new Exception("abandoned request executed"), TimeSpan.Zero); }
            catch (TimeoutException) { continue; }
            throw new Exception("request did not time out");
        }
        if (MainThread.Pending != 0) throw new Exception("timed-out items still queued");
        for (int i = 0; i < MainThread.MaxPending; i++) Post();
        bool full = false;
        try { Post(); } catch (InvalidOperationException) { full = true; }
        if (!full) throw new Exception("queue cap ignored");
        new MainThread().Execute(new UIApplication());
        if (ran != 4 || MainThread.Pending != MainThread.MaxPending - 4) throw new Exception("incorrect callback budget");
        ExternalEvent.Next = ExternalEventRequest.Denied;
        new MainThread().Execute(new UIApplication());
        if (ran != 8 || cancelled != MainThread.MaxPending - 8 || MainThread.Pending != 0) throw new Exception("rejected re-arm left queued work");
        ExternalEvent.Next = ExternalEventRequest.Accepted;
        var wait = Task.Run(() => MainThread.Run(app => null, TimeSpan.FromSeconds(10)));
        if (!SpinWait.SpinUntil(() => MainThread.Pending == 1, 5000)) throw new Exception("request never queued");
        MainThread.Shutdown();
        try { wait.GetAwaiter().GetResult(); }
        catch (InvalidOperationException) when (MainThread.Pending == 0) { return; }
        throw new Exception("shutdown failed to cancel the waiter");
    }
}
'@
$imports = 'using System; using System.Threading; using System.Collections.Generic;'
Add-Type -TypeDefinition ($imports + [Environment]::NewLine + $source + [Environment]::NewLine + $checks)
[RevitMcpBridge.QueueChecks]::Run()
Write-Output 'UI queue timeout, capacity, fairness, denied event and shutdown checks passed.'
