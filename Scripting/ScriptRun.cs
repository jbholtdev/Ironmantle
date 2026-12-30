using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ironmantle.Scripting;

/// <summary>
/// One running script in its own compartment: a thread of its own that does its steps one at a time, code that can be
/// unloaded, and a token that every call into the toolkit checks. Stop cancels the token. A script that never calls
/// the toolkit is broken off a moment later.
/// </summary>
internal sealed class ScriptRun
{
    private const int MostLines = 2000;
    private const int QuickSends = 10;
    private const int QuickEchoes = 100;

    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BetweenSends = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan BetweenEchoes = TimeSpan.FromMilliseconds(20);
    private static readonly AsyncLocal<Strand?> Current = new();

    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationTokenSource _force = new();
    private readonly Pump _pump = new();
    private readonly List<Strand> _strands = [];
    private readonly List<Task> _jobs = [];
    private readonly SemaphoreSlim _sending = new(1);
    private readonly Func<Snapshot> _state;
    private readonly Action<FromHost> _tell;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<string>> _questions = [];
    private readonly string _source;
    private readonly List<Form> _forms = [];
    private int _lastForm;
    private int _lastQuestion;
    private Exception? _jobFailed;
    private Thread? _thread;
    private int _over;
    private bool _exited;
    private long _sendFreeAt;
    private long _echoFreeAt;
    private long _sentAt = -1;

    public ScriptRun(int id, string name, string source, Func<Snapshot> state, Action<FromHost> tell, WireClicked? clicked = null)
    {
        Id = id;
        Name = name;
        _source = source;
        _state = state;
        _tell = tell;
        Clicked = clicked;
    }

    /// <summary>The script that is asking.</summary>
    public static ScriptRun Here => Current.Value?.Run ?? throw new InvalidOperationException("Only a running script can use this.");

    public static bool IsHere => Current.Value is not null;

    public int Id { get; }

    public string Name { get; }

    /// <summary>What was right-clicked to start it.</summary>
    public WireClicked? Clicked { get; }

    /// <summary>One for each run: it remembers the script's own types, and they must be able to go.</summary>
    public JsonSerializerOptions Json { get; } = new()
    {
        IncludeFields = true,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    public CancellationToken Token
    {
        get
        {
            _stop.Token.ThrowIfCancellationRequested();
            return _stop.Token;
        }
    }

    /// <summary>Reading anything stops a stopped script too, so "while (Me.Health &lt; 100) { }" can be killed.</summary>
    public Snapshot State
    {
        get
        {
            _stop.Token.ThrowIfCancellationRequested();
            return _state();
        }
    }

    public static double Left(DateTime ends) => Math.Max(0, (ends - DateTime.UtcNow).TotalSeconds);

    public void Start(byte[] code, byte[] symbols, string[] args, Action ended)
    {
        _thread = new Thread(() =>
        {
            try
            {
                Run(code, symbols, args);
            }
            finally
            {
                ended();
            }
        }) { IsBackground = true, Name = Name };
        _thread.Start();
    }

    public void Stop()
    {
        _stop.Cancel();
        _force.CancelAfter(Grace);
        _ = WakeAsync();
    }

    /// <summary>Breaking off does not wake a thread that sleeps or waits. This does.</summary>
    private async Task WakeAsync()
    {
        await Task.Delay(Grace + Grace / 2).ConfigureAwait(false);
        if (Interlocked.Exchange(ref _over, 1) == 0)
        {
            _thread?.Interrupt();
        }
    }

    private void Run(byte[] code, byte[] symbols, string[] args)
    {
        var context = new AssemblyLoadContext(Name, isCollectible: true);
        var outcome = new FromHost { Say = "ended", Id = Id };
        try
        {
            SynchronizationContext.SetSynchronizationContext(_pump);
            Current.Value = NewStrand();
            Exception? failed = null;
#pragma warning disable SYSLIB0046 // Breaking code off can leave a process in a bad state. That is why scripts have one of their own.
            ControlledExecution.Run(() => failed = Drive(context, code, symbols, args), _force.Token);
#pragma warning restore SYSLIB0046
            if (failed is not null && _force.IsCancellationRequested)
            {
                outcome = outcome with { Forced = true };
            }
            else if (failed is not null)
            {
                outcome = outcome with { Failed = true, Text = Explain(failed) };
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ThreadInterruptedException)
        {
            outcome = outcome with { Forced = true };
        }
        catch (Exception ex)
        {
            outcome = outcome with { Failed = true, Text = Explain(ex) };
        }
        finally
        {
            context.Unload();
        }

        if (Interlocked.Exchange(ref _over, 1) != 0)
        {
            // The wake-up call is here or on its way. Take it now, not in the middle of telling.
            try
            {
                Thread.Sleep(1000);
            }
            catch (ThreadInterruptedException)
            {
            }
        }

        _tell(outcome);
    }

    private Exception? Drive(AssemblyLoadContext context, byte[] code, byte[] symbols, string[] args)
    {
        var assembly = context.LoadFromStream(new MemoryStream(code), new MemoryStream(symbols));

        // The entry point of an async script waits on this very thread, which has the steps to do. Call what is inside.
        var entry = assembly.EntryPoint!;
        var main = entry.DeclaringType!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(method => method.Name is "<Main>$" or "Main") ?? entry;
        var work = WorkAsync();
        _pump.RunUntil(work);
        var failed = work.Exception?.InnerException;
        return _jobFailed ?? (_exited || (_stop.IsCancellationRequested && failed is OperationCanceledException or null) ? null : failed);

        async Task WorkAsync()
        {
            var done = 0;
            try
            {
                object?[] given = main.GetParameters().Length == 0 ? [] : [args];
                if (main.Invoke(null, BindingFlags.DoNotWrapExceptions, null, given, null) is Task task)
                {
                    await task;
                }

                await FormsAsync();
            }
            finally
            {
                // One by one: a job may start another, or open a form.
                while (done < _jobs.Count && !_stop.IsCancellationRequested)
                {
                    await _jobs[done++];
                    if (done == _jobs.Count)
                    {
                        await FormsAsync();
                    }
                }
            }
        }

        // A form that is open is something to wait for. Once you close the last one, the script is over, whatever it was
        // still doing for it. If the script closed it itself, it may finish what it is doing.
        async Task FormsAsync()
        {
            while (_forms.Find(form => form.IsOpen) is { } open)
            {
                await open.Closed;
            }

            if (_forms is [.., { ByPlayer: true }])
            {
                Exit();
            }
        }
    }

    /// <summary>What went wrong, and on which line of the script.</summary>
    private static string Explain(Exception problem)
    {
        var line = new StackTrace(problem, true).GetFrames().FirstOrDefault(frame => frame.GetFileName() == ScriptCompiler.FileName)?.GetFileLineNumber();
        return (line is > 0 ? $"line {line}: " : string.Empty) + problem.Message;
    }

    // ---- what the toolkit calls -----------------------------------------------------------

    public Form OpenForm(string name, bool? popup)
    {
        _stop.Token.ThrowIfCancellationRequested();
        if (_forms.Find(form => form.IsOpen && form.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } open)
        {
            return open;
        }

        var design = FormText.Read(_source, ruby: false).Forms.Find(form => form.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                     ?? throw new ArgumentException($"There is no form called \"{name}\" in this script.");
        var made = new Form(this, ++_lastForm, design);
        _forms.Add(made);
        made.Show(popup ?? design.PopUp, design.Width);
        return made;
    }

    public void TellMenu(FromHost message)
    {
        _stop.Token.ThrowIfCancellationRequested();
        _tell(message with { Say = "menu", Id = Id });
    }

    public void TellForm(FromHost message) => _tell(message with { Say = "form", Id = Id });

    /// <summary>The player did something with a form. The script hears it between its own steps, like everything else.</summary>
    public void TakeForm(ToHost message) => _pump.Post(
        _ =>
        {
            if (!_stop.IsCancellationRequested)
            {
                _forms.Find(form => form.Number == message.At)?.Take(message.Name, message.Code);
            }
        },
        null);

    public Task StartJob(Func<Task> job)
    {
        _stop.Token.ThrowIfCancellationRequested();
        var strand = NewStrand();
        var before = Current.Value;
        Current.Value = strand;
        var running = RunAsync();
        Current.Value = before;
        _jobs.Add(running);
        return running;

        async Task RunAsync()
        {
            try
            {
                await Task.Yield();
                await job();
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                // Stopped, like the rest.
            }
            catch (Exception ex)
            {
                _jobFailed ??= ex;
                Stop();
            }
            finally
            {
                lock (_strands)
                {
                    _strands.Remove(strand);
                }
            }
        }
    }

    public void Exit()
    {
        _exited = true;
        Stop();
        _stop.Token.ThrowIfCancellationRequested();
    }

    /// <summary>A loop gone wrong must not flood the game: ten at once, and then five a second.</summary>
    public async Task SendAsync(string command)
    {
        var token = Token;
        await _sending.WaitAsync(token);
        try
        {
            if (Behind(ref _sendFreeAt, BetweenSends, QuickSends) is var wait && wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, token);
            }

            // What came before this is no answer to it.
            Current.Value?.Text.Clear();
            Current.Value?.Raw.Clear();
            _sentAt = Stopwatch.GetTimestamp();
            _tell(new FromHost { Say = "send", Id = Id, Text = command });
        }
        finally
        {
            _sending.Release();
        }
    }

    public async Task<JsonElement> AskLichAsync(string ruby, double seconds)
    {
        var token = Token;
        var number = Interlocked.Increment(ref _lastQuestion);
        var answer = _questions[number] = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _tell(new FromHost { Say = "lich", Id = Id, Start = number, Text = ruby });
            using var json = JsonDocument.Parse(await answer.Task.WaitAsync(TimeSpan.FromSeconds(seconds), token));
            return json.RootElement.TryGetProperty("error", out var error)
                ? throw new InvalidOperationException($"Lich: {error.GetString()}")
                : json.RootElement.GetProperty("ok").Clone();
        }
        catch (TimeoutException)
        {
            throw new TimeoutException("Lich did not answer.");
        }
        finally
        {
            _questions.TryRemove(number, out _);
        }
    }

    public void Answer(int number, string json) => _questions.GetValueOrDefault(number)?.TrySetResult(json);

    public void Echo(string text)
    {
        _stop.Token.ThrowIfCancellationRequested();
        if (Behind(ref _echoFreeAt, BetweenEchoes, QuickEchoes) is var wait && wait > TimeSpan.Zero)
        {
            Thread.Sleep(wait);
        }

        _tell(new FromHost { Say = "echo", Id = Id, Text = text });
    }

    /// <summary>How long to hold the next one back so that no more than some go at once.</summary>
    private static TimeSpan Behind(ref long freeAt, TimeSpan each, int atOnce)
    {
        var now = Environment.TickCount64;
        freeAt = Math.Max(freeAt, now) + (long)each.TotalMilliseconds;
        return TimeSpan.FromMilliseconds(Math.Max(0, freeAt - now - (atOnce * each.TotalMilliseconds)));
    }

    /// <summary>Gives lines to this strand's test until one passes. Null when the time is up.</summary>
    public async Task<T?> WaitAsync<T>(Func<string, T?> test, double? seconds, bool raw = false)
        where T : class
    {
        var token = Token;
        var inbox = raw ? Current.Value!.Raw : Current.Value!.Text;
        inbox.Open();
        var until = seconds is { } most ? DateTime.UtcNow.AddSeconds(most) : (DateTime?)null;
        while (true)
        {
            var arrived = inbox.Arrived();
            while (inbox.Take() is { } line)
            {
                if (test(line) is { } found)
                {
                    return found;
                }
            }

            token.ThrowIfCancellationRequested();
            if (until is not { } end)
            {
                await arrived.WaitAsync(token);
                continue;
            }

            if (end - DateTime.UtcNow is var left && left <= TimeSpan.Zero)
            {
                return null;
            }

            try
            {
                await arrived.WaitAsync(left, token);
            }
            catch (TimeoutException)
            {
                return null;
            }
        }
    }

    public async Task UntilAsync(Func<Snapshot, bool> test)
    {
        while (!test(State))
        {
            await Task.Delay(50, Token);
        }
    }

    public async Task WaitForRoundtimeAsync(Func<Snapshot, DateTime> ends)
    {
        // The roundtime of what was just sent comes with the answer.
        while (_sentAt >= 0 && Stopwatch.GetElapsedTime(_sentAt) < TimeSpan.FromSeconds(2))
        {
            await Task.Delay(25, Token);
        }

        while (Left(ends(State)) is var left and > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(left + 0.05, 1)), Token);
        }
    }

    // ---- what the game says ---------------------------------------------------------------

    public void Hear(List<string>? lines, List<string>? raw, bool prompt)
    {
        lock (_strands)
        {
            foreach (var strand in _strands)
            {
                strand.Text.Add(lines);
                strand.Raw.Add(raw);
            }
        }

        if (prompt)
        {
            _sentAt = -1;
        }
    }

    private Strand NewStrand()
    {
        var strand = new Strand(this);
        strand.Text.Open();
        lock (_strands)
        {
            _strands.Add(strand);
        }

        return strand;
    }

    /// <summary>The script itself or one of its jobs. Each hears every line, so they do not take each other's.</summary>
    private sealed class Strand(ScriptRun run)
    {
        public ScriptRun Run => run;

        public Inbox Text { get; } = new();

        /// <summary>Shut until the script first asks for it: few do, and it is a lot.</summary>
        public Inbox Raw { get; } = new();
    }

    private sealed class Inbox
    {
        private bool _open;
        private readonly Queue<string> _lines = [];
        private TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Open()
        {
            lock (_lines)
            {
                _open = true;
            }
        }

        public void Add(List<string>? lines)
        {
            if (lines is not { Count: > 0 })
            {
                return;
            }

            lock (_lines)
            {
                if (!_open)
                {
                    return;
                }

                foreach (var line in lines)
                {
                    _lines.Enqueue(line);
                    if (_lines.Count > MostLines)
                    {
                        _lines.Dequeue();
                    }
                }

                _arrived.TrySetResult();
            }
        }

        public string? Take()
        {
            lock (_lines)
            {
                return _lines.TryDequeue(out var line) ? line : null;
            }
        }

        public void Clear()
        {
            lock (_lines)
            {
                _lines.Clear();
            }
        }

        /// <summary>Ask before taking the lines there are, so none slips in between.</summary>
        public Task Arrived()
        {
            lock (_lines)
            {
                if (_arrived.Task.IsCompleted)
                {
                    _arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }

                return _arrived.Task;
            }
        }
    }

    /// <summary>Does the script's steps one at a time, on its own thread.</summary>
    private sealed class Pump : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Step, object? With)> _steps = [];

        public override void Post(SendOrPostCallback step, object? with) => _steps.Add((step, with));

        public override void Send(SendOrPostCallback step, object? with) => throw new NotSupportedException();

        public override SynchronizationContext CreateCopy() => this;

        public void RunUntil(Task done)
        {
            done.ContinueWith(_ => Post(_ => { }, null), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            while (!done.IsCompleted)
            {
                var (step, with) = _steps.Take();
                step(with);
            }
        }
    }
}
