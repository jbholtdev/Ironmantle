using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>A row of the list of copies.</summary>
public sealed class BackupCopyViewModel(BackupCopy copy)
{
    public BackupCopy Copy { get; } = copy;

    public string When => $"{Copy.When:yyyy-MM-dd HH:mm}";

    public string About => MainWindowViewModel.SizeText(Copy.Size) + (Copy.Computer == Backups.Computer ? string.Empty : $", from {Copy.Computer}");
}

/// <summary>The Backups page, and making a backup when it is time.</summary>
public sealed partial class MainWindowViewModel
{
    private static readonly string[] HourNames = ["Every 6 hours", "Every day", "Every week", "Every month"];

    private BackupSettings _backups = new();
    private DispatcherTimer? _backupTimer;
    private string _backupNote = string.Empty;
    private string _backupTotal = string.Empty;
    private string? _backupTrouble;
    private bool _backingUp;

    public IRelayCommand OpenProfileBackupsCommand { get; private set; } = null!;

    public IAsyncRelayCommand BackUpNowCommand { get; private set; } = null!;

    public ObservableCollection<BackupCopyViewModel> BackupCopies { get; } = [];

    public bool IsBackupsSectionVisible => _profileSection == ProfileSection.Backups;

    public bool HasBackupCopies => BackupCopies.Count > 0;

    public string BackupNote
    {
        get => _backupNote;
        private set => SetProperty(ref _backupNote, value);
    }

    public string BackupTotal
    {
        get => _backupTotal;
        private set => SetProperty(ref _backupTotal, value);
    }

    public bool BackupOn
    {
        get => _backups.On;
        set
        {
            ChangeBackups(backups => backups.On = value);
            if (value)
            {
                _ = BackUpAsync(asked: false);
            }
        }
    }

    public string[] BackupHourOptions => HourNames;

    public int BackupHourIndex
    {
        get => Array.IndexOf(BackupSettings.HourChoices, _backups.Hours);
        set
        {
            if (value >= 0 && value != BackupHourIndex)
            {
                ChangeBackups(backups => backups.Hours = BackupSettings.HourChoices[value]);
            }
        }
    }

    public int[] BackupKeepOptions => BackupSettings.KeepChoices;

    public int BackupKeepIndex
    {
        get => Array.IndexOf(BackupSettings.KeepChoices, _backups.Keep);
        set
        {
            if (value >= 0 && value != BackupKeepIndex)
            {
                ChangeBackups(backups => backups.Keep = BackupSettings.KeepChoices[value]);
            }
        }
    }

    public string BackupFolder => _backups.Home;

    public bool HasOwnBackupFolder => _backups.Folder is not null;

    public bool BackupIronmantle
    {
        get => _backups.Ironmantle;
        set => ChangeBackups(backups => (backups.Ironmantle, backups.Lich) = (value, backups.Lich || !value));
    }

    public bool BackupLich
    {
        get => _backups.Lich;
        set => ChangeBackups(backups => (backups.Lich, backups.Ironmantle) = (value, backups.Ironmantle || !value));
    }

    public bool BackupLogins
    {
        get => _backups.Logins;
        set => ChangeBackups(backups => backups.Logins = value);
    }

    /// <summary>Also when it is on but Lich has gone, so it can be switched off.</summary>
    public bool ShowBackupLich => HasLich || BackupLich;

    public string BackupLichFolder => LichRoot ?? "No Lich folder found";

    internal static string SizeText(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MB",
        _ => $"{Math.Max(1, bytes >> 10)} KB"
    };

    /// <summary>Null goes back to the usual folder. Copies that are already made stay where they are.</summary>
    public void SetBackupFolder(string? folder)
    {
        try
        {
            if (folder is not null)
            {
                var probe = Path.Combine(folder, $"ironmantle-{Environment.ProcessId}.tmp");
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            BackupNote = $"Backups cannot be saved there: {ex.Message}";
            return;
        }

        ChangeBackups(backups => backups.Folder = folder);
        _ = ListBackupsAsync();
    }

    public void SayAboutBackups(string? note) => BackupNote = note ?? string.Empty;

    /// <summary>Opens the import page with what is in a copy, so you can tick what to put back.</summary>
    public void RestoreSettings(BackupCopy copy)
    {
        string? path = null;
        try
        {
            path = Backups.TakeSettings(copy);
            if (path is null)
            {
                BackupNote = "That copy has no Ironmantle settings in it, only the Lich folder.";
                return;
            }

            SettingsFile.StartImport(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            BackupNote = $"Could not read that copy: {ex.Message}";
        }
        finally
        {
            if (path is not null)
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The next restore writes over it.
                }
            }
        }
    }

    private void InitializeBackups()
    {
        _backups = BackupSettings.Load();
        OpenProfileBackupsCommand = new RelayCommand(() => OpenProfileSection(ProfileSection.Backups));
        BackUpNowCommand = new AsyncRelayCommand(() => BackUpAsync(asked: true));

        // Not while the characters are still logging in.
        _backupTimer = new DispatcherTimer(TimeSpan.FromMinutes(3), DispatcherPriority.Background, (_, _) => _ = BackUpAsync(asked: false));
        _backupTimer.Start();
    }

    private void ShowBackups()
    {
        _backups = BackupSettings.Load();
        OnBackupsChanged();
        _ = ListBackupsAsync();
    }

    private void ChangeBackups(Action<BackupSettings> change)
    {
        try
        {
            // Another window may have changed the rest.
            var settings = BackupSettings.Load();
            change(settings);
            settings.Save();
            _backups = settings;
            BackupNote = "Saved.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            BackupNote = $"Could not save: {ex.Message}";
        }

        OnBackupsChanged();
    }

    private void OnBackupsChanged()
    {
        foreach (var name in new[]
        {
            nameof(BackupOn), nameof(BackupHourIndex), nameof(BackupKeepIndex), nameof(BackupFolder), nameof(HasOwnBackupFolder),
            nameof(BackupIronmantle), nameof(BackupLich), nameof(ShowBackupLich), nameof(BackupLogins), nameof(BackupLichFolder)
        })
        {
            OnPropertyChanged(name);
        }
    }

    private async Task ListBackupsAsync()
    {
        var folder = _backups.Home;
        List<BackupCopy> copies = [];
        try
        {
            copies = await Task.Run(() => Backups.List(folder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            BackupNote = $"Could not look in the backup folder: {ex.Message}";
        }

        if (folder != _backups.Home)
        {
            return;
        }

        BackupCopies.Clear();
        copies.ForEach(copy => BackupCopies.Add(new BackupCopyViewModel(copy)));
        BackupTotal = copies.Count == 0 ? "No copies yet." : $"{(copies.Count == 1 ? "1 copy" : $"{copies.Count} copies")}, {SizeText(copies.Sum(copy => copy.Size))} in all";
        OnPropertyChanged(nameof(HasBackupCopies));
    }

    /// <summary>Makes a copy if it is time for one, or right away when asked.</summary>
    public async Task BackUpAsync(bool asked)
    {
        // The settings are read again, for another window may have changed them.
        var settings = BackupSettings.Load();
        if (_backingUp || _disposed || (!asked && !settings.On))
        {
            return;
        }

        _backingUp = true;
        FileStream? turn = null;
        try
        {
            // Of several windows only one makes the copy.
            try
            {
                turn = new FileStream(Path.Combine(AppPaths.Root, "backup.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                BackupNote = asked ? "Another Ironmantle window is making a backup right now." : BackupNote;
                return;
            }

            var home = settings.Home;
            if (!asked && !await Task.Run(() => Backups.IsDue(Backups.List(home), settings.Hours, DateTime.Now)))
            {
                return;
            }

            BackupNote = "Making a backup. You can keep playing.";
            List<SettingsEntry>? entries = null;
            var problems = new List<string>();
            if (settings.Ironmantle)
            {
                SaveHud();
                entries = SettingsParts.Gather(LichScriptsFolder, problems);
            }

            var pictures = ArtLibrary.Root is { } library ? Path.Combine(library, ArtLibrary.OwnLooks) : null;
            var lich = settings.Lich ? LichRoot : null;
            var stop = _lifetime.Token;
            var result = await Task.Factory.StartNew(() =>
            {
                Thread.CurrentThread.Priority = ThreadPriority.Lowest;
                var made = Backups.Make(home, entries, pictures, lich, settings.Logins, DateTime.Now, stop);
                Backups.Prune(home, settings.Keep);
                return made;
            }, stop, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            var missed = problems.Count + result.Missed.Count;
            BackupNote = $"Backed up, {SizeText(result.Copy.Size)}." +
                (settings.Lich && lich is null ? " There was no Lich folder to copy." : string.Empty) +
                (missed > 0 ? $" {(missed == 1 ? "1 file" : $"{missed} files")} could not be read: {string.Join(", ", problems.Concat(result.Missed).Take(3))}{(missed > 3 ? "..." : string.Empty)}" : string.Empty);
            if (_backupTrouble is not null)
            {
                _backupTrouble = null;
                AppendLines(StatusLines, DimTextBrush, "Backups are being made again.");
            }

            await ListBackupsAsync();
        }
        catch (OperationCanceledException)
        {
            // Ironmantle is closing. The next start makes the copy.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            BackupNote = $"The backup could not be made: {ex.Message}";
            if (_backupTrouble != ex.Message)
            {
                // Once, not every time it tries again.
                _backupTrouble = ex.Message;
                AppendLines(StatusLines, WarningBrush, BackupNote);
            }
        }
        finally
        {
            turn?.Dispose();
            _backingUp = false;
        }
    }
}
