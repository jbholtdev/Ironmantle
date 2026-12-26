using System;
using System.IO;
using System.Threading.Tasks;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>What the Lich menu says about the Lich that is running.</summary>
public sealed partial class MainWindowViewModel
{
    private const string VersionAnswer = "ironmantle-version ";

    private string? _runningLich;
    private string? _runningRuby;
    private string? _newestLich;

    /// <summary>Something about the versions became known.</summary>
    public event Action? LichVersionsChanged;

    public string? LichRoot => AppPaths.FindLichRoot();

    /// <summary>The newest Lich if it is newer than the one installed, otherwise null.</summary>
    public string? NewerLich => LichVersions.IsNewer(_newestLich, LichVersions.Installed(LichRoot) ?? _runningLich) ? _newestLich : null;

    public string LichVersionLine
    {
        get
        {
            var installed = LichVersions.Installed(LichRoot);
            var line = (_runningLich ?? installed) is { } version ? $"Lich {version}" : "Lich";
            line += _runningRuby is null ? string.Empty : $", Ruby {_runningRuby}";
            return LichVersions.IsNewer(installed, _runningLich) ? $"{line}. Log in again to use {installed}"
                : NewerLich is { } newer ? $"{line}. {newer} is out"
                : _newestLich is not null ? line + " (newest)"
                : line;
        }
    }

    /// <summary>Whether Lich has a script by this name, for menu items that need one.</summary>
    public bool HasLichScript(string name) => LichScriptsFolder is { } folder && File.Exists(Path.Combine(folder, name + ".lic"));

    /// <summary>Asks the running Lich what it is, and GitHub for the newest one.</summary>
    public void AskLichVersions()
    {
        if (_runningLich is null && IsThroughLich)
        {
            // Answers with one line that TakeLichLine keeps out of the story.
            _ = SendRawCommandAsync($";eq respond \"{LichPrefix}{VersionAnswer}#{{LICH_VERSION}} #{{RUBY_VERSION}}\"", appendLocalEcho: false);
        }

        if (AppUpdates.Automatic)
        {
            _ = AskNewestAsync();
        }
    }

    private async Task AskNewestAsync()
    {
        _newestLich = await LichVersions.LatestAsync(_lifetime.Token);
        LichVersionsChanged?.Invoke();
    }

    private bool TakeLichVersion(string text)
    {
        if (!text.StartsWith(VersionAnswer, StringComparison.Ordinal))
        {
            return false;
        }

        var parts = text[VersionAnswer.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        (_runningLich, _runningRuby) = (parts.Length > 0 ? parts[0] : null, parts.Length > 1 ? parts[1] : null);
        LichVersionsChanged?.Invoke();
        return true;
    }

    private void ForgetLichVersions() => _runningLich = _runningRuby = null;
}
