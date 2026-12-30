using System.Collections.Concurrent;
using System.Text;

namespace Ironmantle.Scripting;

/// <summary>
/// The process that runs one character's scripts, or helps the editor. It takes its orders from standard input and
/// ends when that does, so it never outlives its window.
/// </summary>
internal sealed class ScriptHost
{
    /// <summary>What Ironmantle starts itself with to be one of these.</summary>
    public const string Switch = "script-host";

    private readonly ConcurrentDictionary<int, ScriptRun> _runs = [];
    private readonly HashSet<int> _stopped = [];
    private readonly TextWriter _out;
    private readonly SemaphoreSlim _helping = new(1);
    private CodeHelper? _helper;
    private volatile Snapshot _state = new();
    private string _rawLeft = string.Empty;

    private ScriptHost(TextWriter to) => _out = to;

    public static void Run()
    {
        var utf8 = new UTF8Encoding(false);
        var host = new ScriptHost(new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true });

        // Breaking a script off after an await also throws the abort on a thread of the pool. It has done its work by then.
        System.Runtime.ExceptionServices.ExceptionHandling.SetUnhandledExceptionHandler(static ex => ex is ThreadAbortException);

        // Console.WriteLine in a script is an echo, and must not get between the messages.
        Console.SetOut(new EchoWriter());
        AppContext.SetData("REGEX_DEFAULT_MATCH_TIMEOUT", TimeSpan.FromSeconds(2));
        using var input = new StreamReader(Console.OpenStandardInput(), utf8);
        Console.SetIn(TextReader.Null);
        host.Tell(new FromHost { Say = "ready" });
        while (input.ReadLine() is { } line)
        {
            if (Wire.ReadToHost(line) is { } message)
            {
                host.Do(message);
            }
        }

        // A script that will not stop must not keep the process.
        Environment.Exit(0);
    }

    private void Tell(FromHost message)
    {
        var line = Wire.Write(message);
        lock (_out)
        {
            try
            {
                _out.WriteLine(line);
            }
            catch (IOException)
            {
                // The window is gone, and the end of the input says so too.
            }
        }
    }

    private void Do(ToHost message)
    {
        switch (message.Do)
        {
            case "feed":
                _state = message.State ?? _state;
                var raw = WholeLines(message.Raw);
                foreach (var run in _runs.Values)
                {
                    run.Hear(message.Lines, raw, message.Prompt);
                }

                break;
            case "answer":
                _runs.GetValueOrDefault(message.Id)?.Answer(message.At, message.Code);
                break;
            case "form":
                _runs.GetValueOrDefault(message.Id)?.TakeForm(message);
                break;
            case "start":
                _ = Task.Run(() => Start(message));
                break;
            case "stop":
                lock (_stopped)
                {
                    // It may still be compiling.
                    _stopped.Add(message.Id);
                    _runs.GetValueOrDefault(message.Id)?.Stop();
                }

                break;
            case "complete":
                _ = HelpAsync(message, helper => helper.CompleteAsync(message));
                break;
            case "describe":
                _ = HelpAsync(message, helper => helper.DescribeAsync(message));
                break;
            case "compile":
                // The very thing a start does first.
                _ = HelpAsync(message, _ => Task.FromResult(new FromHost { Say = "compiled", Id = message.Id, Problems = Compiled.Get(message.Name, message.Code).Problems }));
                break;
            case "check":
                _ = HelpAsync(message, helper => helper.CheckAsync(message));
                break;
        }
    }

    /// <summary>The game's text arrives in pieces that may end in the middle of a line. The rest waits for the next.</summary>
    private List<string>? WholeLines(string? piece)
    {
        if (piece is not { Length: > 0 })
        {
            return null;
        }

        var lines = (_rawLeft + piece).Split('\n').ToList();
        _rawLeft = lines[^1];
        lines.RemoveAt(lines.Count - 1);
        return lines.ConvertAll(line => line.TrimEnd('\r'));
    }

    private void Start(ToHost message)
    {
        try
        {
            var (code, symbols, problems) = Compiled.Get(message.Name, message.Code);
            if (code is null)
            {
                Tell(new FromHost { Say = "ended", Id = message.Id, Failed = true, Text = string.Join("\n", problems.Take(5).Select(problem => $"line {problem.Line}: {problem.Message}")) });
                return;
            }

            var run = new ScriptRun(message.Id, message.Name, message.Code, () => _state, Tell, message.Clicked);
            lock (_stopped)
            {
                if (_stopped.Contains(message.Id))
                {
                    Tell(new FromHost { Say = "ended", Id = message.Id });
                    return;
                }

                _runs[message.Id] = run;
            }

            Tell(new FromHost { Say = "started", Id = message.Id });
            run.Start(code, symbols, message.Args, () => _runs.TryRemove(message.Id, out _));
        }
        catch (Exception ex)
        {
            Tell(new FromHost { Say = "ended", Id = message.Id, Failed = true, Text = ex.Message });
        }
    }

    private async Task HelpAsync(ToHost question, Func<CodeHelper, Task<FromHost>> help)
    {
        await _helping.WaitAsync();
        try
        {
            Tell(await Task.Run(() => help(_helper ??= new CodeHelper())));
        }
        catch (Exception ex)
        {
            Tell(new FromHost { Say = "about", Id = question.Id, Failed = true, Text = ex.Message });
        }
        finally
        {
            _helping.Release();
        }
    }

    private sealed class EchoWriter : TextWriter
    {
        [ThreadStatic]
        private static StringBuilder? _line;

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            _line ??= new StringBuilder();
            if (value == '\n')
            {
                var text = _line.ToString();
                _line.Clear();
                if (ScriptRun.IsHere)
                {
                    ScriptRun.Here.Echo(text);
                }
            }
            else if (value != '\r')
            {
                _line.Append(value);
            }
        }
    }
}
