using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ironmantle.Models;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>Export and import of settings, and noticing files that another window has changed.</summary>
public sealed partial class MainWindowViewModel
{
    // What each file looked like when this window last read or wrote it.
    private readonly Dictionary<string, FileMark> _fileMarks = [];

    public SettingsFileViewModel SettingsFile { get; private set; } = null!;

    private static string[] SharedFiles => [Path.Combine(AppPaths.Root, "colors.json"), Path.Combine(AppPaths.Root, "fonts.json"), Path.Combine(AppPaths.Root, "alerts.json"), LogSettings.FilePath, BackupSettings.FilePath, Themes.FilePath];

    private void InitializeSettingsFile()
    {
        foreach (var path in SharedFiles)
        {
            _fileMarks[path] = MarkOf(path);
        }

        SettingsFile = new SettingsFileViewModel(() => LichScriptsFolder, GetHotkeyCharacterScope, SaveHud, () =>
        {
            ShowQuickLogins(LoginSettings.Load());
            ReloadAliases();
            LoadScripts();
            OnPropertyChanged(nameof(ClickableLinks));
            OnPropertyChanged(nameof(StoryLinesIndex));
            ReadHud();
            ReadChangedSettings();
        });
    }

    /// <summary>Another window may have imported settings, or changed some, since you were last here.</summary>
    public void ReadChangedSettings()
    {
        RefreshKeyBindings();
        var character = GetHotkeyCharacterScope();
        if (HasChanged(HighlightStore.PathFor(null)) | (character is not null && HasChanged(HighlightStore.PathFor(character))))
        {
            ReloadHighlights();
        }

        if (SharedFiles.Count(HasChanged) > 0)
        {
            ShowGameSettings();
            ShowThemes();
            ShowLogs();
            ShowBackups();
        }

        // Windows that nobody has signed in to share one file, and each keeps its own layout until then.
        if (_hudCharacter is { Length: > 0 } && HasChanged(HudSettings.PathFor(_hudCharacter)))
        {
            ReadHud();
        }
    }

    /// <summary>True once for each change. A file not seen before counts as known, for it has only just been read.</summary>
    private bool HasChanged(string path)
    {
        var now = MarkOf(path);
        var changed = _fileMarks.TryGetValue(path, out var known) && known != now;
        _fileMarks[path] = now;
        return changed;
    }

    private void ReadHud()
    {
        _savePending = false;
        MarkHud();
        Hud = HudSettings.Load(_hudCharacter);
        HudLoaded?.Invoke();
    }

    private void MarkHighlights(string? character)
    {
        foreach (var path in new[] { HighlightStore.PathFor(null), HighlightStore.PathFor(character) })
        {
            _fileMarks[path] = MarkOf(path);
        }
    }

    private void MarkHud() => _fileMarks[HudSettings.PathFor(_hudCharacter)] = MarkOf(HudSettings.PathFor(_hudCharacter));
}
