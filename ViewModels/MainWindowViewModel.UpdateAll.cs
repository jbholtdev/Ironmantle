using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>
/// "Update all" on the Scripts page. Ironmantle works out what is out of date and Lich does the installing:
/// core scripts with ;lich5-update, jinx's own with ;jinx, the rest from the script repository.
/// Only a newer version replaces a script, and every replaced script is backed up first.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private CancellationTokenSource? _updateAll;
    private Action<string>? _updateWatch;

    public IAsyncRelayCommand UpdateAllScriptsCommand { get; private set; } = null!;

    public bool IsUpdatingAll => _updateAll is not null;

    public string UpdateAllText => IsUpdatingAll ? "Stop" : "Update all";

    private void InitializeUpdateAll() =>
        UpdateAllScriptsCommand = new AsyncRelayCommand(ToggleUpdateAllAsync, AsyncRelayCommandOptions.AllowConcurrentExecutions);

    private async Task ToggleUpdateAllAsync()
    {
        if (_updateAll is { } running)
        {
            await running.CancelAsync();
            return;
        }

        if (!IsThroughLich || LichScriptsFolder is not { } folder)
        {
            return;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _updateAll = stop;
        _updating = null;
        OnUpdateAllChanged();
        var copies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var kept = new List<string>();
        var troubles = new List<string>();
        try
        {
            await UpdateEverythingAsync(folder, copies, kept, troubles, stop.Token);
        }
        catch (OperationCanceledException)
        {
            troubles.Add("Stopped early.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            troubles.Add($"Stopped early: {ex.Message}");
        }

        _updateWatch = null;
        var note = FinishUpdateAll(copies, kept, troubles);
        _updateAll = null;
        LoadScripts();
        ScriptsNote = note;
        OnUpdateAllChanged();
    }

    private async Task UpdateEverythingAsync(string folder, Dictionary<string, string> copies, List<string> kept, List<string> troubles, CancellationToken stop)
    {
        void Keep(LichScriptFile script) => copies.TryAdd(script.Path, LichScripts.BackUp(script.Path));

        ScriptsNote = "Checking which scripts have newer versions...";
        var scripts = LichScripts.List(folder).Where(script => script.CanUpdate).ToList();
        var jinx = scripts.Where(script => LichScripts.IsFromJinx(folder, script.Name)).ToList();
        var rest = scripts.Except(jinx).ToList();

        UpdatePlan plan;
        try
        {
            plan = await ScriptUpdates.CheckCoreAsync(rest, stop);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException || (ex is TaskCanceledException && !stop.IsCancellationRequested))
        {
            // Without the list there is no telling core scripts from the rest, so go no further.
            troubles.Add($"Could not reach Lich's core scripts, so nothing was checked. {ex.Message}");
            return;
        }

        kept.AddRange(plan.Kept);
        for (var i = 0; i < plan.Newer.Count; i++)
        {
            var script = plan.Newer[i];
            ScriptsNote = $"Core scripts: {i + 1} of {plan.Newer.Count}, {script.Name}...";
            Keep(script);
            await AskLichAsync($";lich5-update --script={ScriptUpdates.Spelled(plan.Core, script.Name)}.lic", text => text.Contains($"{script.Name}.lic", StringComparison.OrdinalIgnoreCase), 45, stop);

            // Lich may say what it is about to do before it does it.
            await Task.Delay(300, stop);
        }

        if (jinx.Count > 0)
        {
            ScriptsNote = "Scripts from jinx...";
            jinx.ForEach(Keep);
            if (!await RunToEndAsync("jinx", "auto-update", _ => { }, 90, stop))
            {
                troubles.Add("jinx did not finish.");
            }
        }

        // The repository goes by date: it lists files changed there since yours was last saved.
        ScriptsNote = "Asking the script repository what is newer...";
        var others = rest.Where(script => !plan.Core.Contains(script.Name)).ToDictionary(script => script.Name, StringComparer.OrdinalIgnoreCase);
        var listed = new List<LichScriptFile>();
        var trouble = false;
        void Read(string text)
        {
            trouble |= RepositoryTrouble().IsMatch(text);
            if (ListedScript().Match(text) is { Success: true } match && others.Remove(match.Groups[1].Value, out var script))
            {
                listed.Add(script);
            }
        }

        var finished = await RunToEndAsync("repository", "list-updates", Read, 60, stop);
        for (var i = 0; i < listed.Count && finished && !trouble; i++)
        {
            ScriptsNote = $"Script repository: {i + 1} of {listed.Count}, {listed[i].Name}...";
            Keep(listed[i]);
            finished = await RunToEndAsync("repository", $"download {listed[i].Name}.lic", text => trouble |= RepositoryTrouble().IsMatch(text), 90, stop);
        }

        if (trouble || !finished)
        {
            troubles.Add("The script repository did not answer properly, so scripts from there may still be old.");
        }
    }

    /// <summary>Runs a Lich script and waits for Lich to say it has ended. False if it never did, or was already running.</summary>
    private async Task<bool> RunToEndAsync(string script, string arguments, Action<string> onLine, int seconds, CancellationToken stop)
    {
        var refused = false;
        try
        {
            var ended = await AskLichAsync($";{script} {arguments}", text =>
            {
                onLine(text);
                refused |= text.Contains($"Lich: {script} is already running", StringComparison.Ordinal);
                return refused || text.Contains($"Lich: {script} has exited", StringComparison.Ordinal);
            }, seconds, stop);
            if (!ended && IsThroughLich)
            {
                await SendRawCommandAsync($";kill {script}", appendLocalEcho: true);
            }

            return ended && !refused;
        }
        catch (OperationCanceledException) when (!refused && IsThroughLich && !_lifetime.IsCancellationRequested)
        {
            await SendRawCommandAsync($";kill {script}", appendLocalEcho: true);
            throw;
        }
    }

    /// <summary>Sends Lich a command and waits for a line that settles it. False when none came in time.</summary>
    private async Task<bool> AskLichAsync(string command, Func<string, bool> settles, int seconds, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        if (!IsThroughLich)
        {
            throw new IOException("the connection through Lich ended.");
        }

        var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _updateWatch = text =>
        {
            if (settles(text))
            {
                settled.TrySetResult();
            }
        };
        try
        {
            await SendRawCommandAsync(command, appendLocalEcho: true);
            await settled.Task.WaitAsync(TimeSpan.FromSeconds(seconds), stop);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        finally
        {
            _updateWatch = null;
        }
    }

    /// <summary>Compares each script with the copy kept of it, undoes any step backwards, and says what happened.</summary>
    private static string FinishUpdateAll(Dictionary<string, string> copies, List<string> kept, List<string> troubles)
    {
        var updated = new List<string>();
        var unchanged = new List<string>();
        foreach (var (path, copy) in copies)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            try
            {
                if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(File.ReadAllBytes(copy)))
                {
                    File.Delete(copy);
                    unchanged.Add(name);
                }
                else if (!File.Exists(path) || ScriptUpdates.Compare(LichScripts.VersionIn(copy), LichScripts.VersionIn(path)) > 0)
                {
                    // Dated now, or the repository would offer the older one again every time.
                    File.Copy(copy, path, overwrite: true);
                    File.SetLastWriteTime(path, DateTime.Now);
                    File.Delete(copy);
                    kept.Add(name);
                }
                else
                {
                    updated.Add(name);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                troubles.Add($"{name}: {ex.Message}");
            }
        }

        static string Names(List<string> names) => string.Join(", ", names.Order(StringComparer.OrdinalIgnoreCase));
        var note = new List<string>(troubles);
        note.Add(updated.Count > 0
            ? $"Updated {updated.Count}: {Names(updated)}. The old copies are in {Path.Combine(AppPaths.Root, "script-backups")}."
            : troubles.Count > 0 ? "No scripts were changed." : "Every script that can be checked is up to date.");
        if (kept.Count > 0)
        {
            note.Add($"Left alone because yours is not clearly older: {Names(kept)}. Select one and press Update to replace it anyway.");
        }

        if (unchanged.Count > 0)
        {
            note.Add($"No change: {Names(unchanged)}.");
        }

        return string.Join("\n", note);
    }

    private void OnUpdateAllChanged()
    {
        OnPropertyChanged(nameof(IsUpdatingAll));
        OnPropertyChanged(nameof(UpdateAllText));
        OnScriptButtonsChanged();
    }

    [GeneratedRegex(@"(?:^|\s)([^\s:]+)\.lic(?:\s{2,}|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ListedScript();

    [GeneratedRegex(@"the script repository at|server says:|list is missing headers")]
    private static partial Regex RepositoryTrouble();
}
