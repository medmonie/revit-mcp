using System.Runtime.ExceptionServices;
using System.Threading.Tasks;

namespace RevitMcpBridge;

/// <summary>
/// The Revit API may only be called from Revit's own thread, inside a "valid API context". Socket threads therefore
/// never touch it: they queue the work and raise an ExternalEvent; Revit calls Execute on its main thread when it is
/// idle (no command running, no dialog open), and the work runs there.
/// The queue is bounded, a callback runs a few items and gives Revit back its UI before taking more, and on shutdown
/// every waiting request is answered (cancelled) instead of being left hanging. Work that already started finishes.
/// </summary>
internal sealed class MainThread : IExternalEventHandler
{
    private sealed class Item
    {
        public Action<UIApplication> Work;
        public Action<string> Cancel;
        public LinkedListNode<Item> Node;
    }

    public const int MaxPending = 32;     // requests waiting for Revit at once
    private const int PerCallback = 4;    // items run per idle callback before Revit gets its UI back

    private static readonly LinkedList<Item> Queue = new LinkedList<Item>();
    private static ExternalEvent _event;
    private static volatile bool _closing;

    public static bool Ready => _event != null && !_closing;
    /// <summary>True while a bridge request runs on Revit's main thread (the guards then show no dialog: the caller gets the reason).</summary>
    public static bool InRequest { get; private set; }
    public static int Pending { get { lock (Queue) return Queue.Count; } }

    /// <summary>Must be called on Revit's main thread (from IExternalApplication.OnStartup).</summary>
    public static void Init()
    {
        _closing = false;
        _event = ExternalEvent.Create(new MainThread());
    }

    public static void Shutdown()
    {
        lock (Queue)
        {
            _closing = true;
            CancelQueued("Revit is closing.");
        }
        try { _event?.Dispose(); } catch { /* shutting down */ }
        _event = null;
    }

    public void Execute(UIApplication app)
    {
        int ran = 0;
        while (ran < PerCallback)
        {
            Item item;
            lock (Queue)
            {
                if (Queue.Count == 0) return;
                item = Queue.First.Value;
                Queue.RemoveFirst();
            }
            ran++;
            InRequest = true;
            try { item.Work(app); } catch { /* each item reports its own error to its caller */ }
            finally { InRequest = false; }
        }
        lock (Queue)
        {
            if (Queue.Count == 0 || _closing) return;
            try { Raise(_event); } catch (Exception ex) { CancelQueued(ex.Message); }
        }
    }

    public string GetName() => "Revit MCP bridge";

    // Called with the queue locked. Continuations are scheduled asynchronously.
    private static void CancelQueued(string reason)
    {
        foreach (var item in Queue) item.Cancel(reason);
        Queue.Clear();
    }

    private static ExternalEvent Enqueue(Item item)
    {
        lock (Queue)
        {
            if (_closing || _event == null) throw new InvalidOperationException("The bridge is not running.");
            if (Queue.Count >= MaxPending) throw new InvalidOperationException($"Revit already has {MaxPending} bridge requests waiting. Finish the active command and retry.");
            item.Node = Queue.AddLast(item);
            return _event;
        }
    }

    private static void Remove(Item item)
    {
        lock (Queue) if (item.Node.List != null) Queue.Remove(item.Node);
    }

    /// <summary>Queue work on Revit's main thread without waiting for it (callable from the main thread too).</summary>
    public static void Post(Action<UIApplication> work, Action cancelled)
    {
        int state = 0;
        var item = new Item
        {
            Work = app =>
            {
                if (Interlocked.CompareExchange(ref state, 1, 0) != 0) return;
                work(app);
            },
            Cancel = reason => { if (Interlocked.CompareExchange(ref state, 2, 0) == 0) cancelled(); },
        };
        var ev = Enqueue(item);
        try { Raise(ev); }
        catch when (Interlocked.CompareExchange(ref state, 2, 0) == 0) { Remove(item); throw; }
        catch { /* the work already started */ }
    }

    private static void Raise(ExternalEvent ev)
    {
        if (ev == null) throw new InvalidOperationException("The bridge is not initialised.");
        var status = ev.Raise();
        if (status != ExternalEventRequest.Accepted && status != ExternalEventRequest.Pending)
            throw new InvalidOperationException($"Revit rejected the bridge event ({status}). Finish the active command in Revit and retry.");
    }

    /// <summary>Run work on Revit's main thread and wait for it. Called from socket threads only.</summary>
    public static object Run(Func<UIApplication, object> work, TimeSpan timeout)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        object result = null;
        Exception error = null;
        int state = 0;   // 0 = queued, 1 = running, 2 = abandoned (timed out, refused or Revit closing before it started)

        var item = new Item
        {
            Work = app =>
            {
                // If the caller already gave up, do nothing. This matters most for edits:
                // a request that timed out must never modify the model later.
                if (Interlocked.CompareExchange(ref state, 1, 0) != 0) return;
                try { result = work(app); }
                catch (Exception ex) { error = ex; }
                finally { done.TrySetResult(true); }
            },
            Cancel = reason =>
            {
                if (Interlocked.CompareExchange(ref state, 2, 0) != 0) return;
                error = new InvalidOperationException(reason + " The queued request was cancelled before it started.");
                done.TrySetResult(true);
            },
        };
        var ev = Enqueue(item);
        try { Raise(ev); }
        catch when (Interlocked.CompareExchange(ref state, 2, 0) == 0) { Remove(item); throw; }
        catch { /* already running or cancelled: wait for it below */ }

        if (!done.Task.Wait(timeout))
        {
            if (Interlocked.CompareExchange(ref state, 2, 0) == 0)
            {
                Remove(item);
                throw new TimeoutException(
                    $"Revit did not become available within {timeout.TotalSeconds:0} s (a command is running, a dialog is " +
                    "open, or an element is being edited). Finish or cancel it in Revit (Esc) and try again. Request cancelled.");
            }
            done.Task.Wait();   // already running: retain the result even if the client disconnects
        }
        if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
        return result;
    }
}
