using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.Input;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

/// <summary>Adding a script on the Scripts page, to whichever of the two lists is showing.</summary>
public sealed partial class MainWindowViewModel
{
    private bool _isAddingScript;
    private string _newScriptName = string.Empty;
    private bool _newScriptIsCSharp = true;

    public IRelayCommand AddScriptCommand { get; private set; } = null!;

    public IRelayCommand CreateScriptCommand { get; private set; } = null!;

    public IRelayCommand CancelAddScriptCommand { get; private set; } = null!;

    public IRelayCommand RunTypedScriptCommand { get; private set; } = null!;

    public bool IsAddingScript
    {
        get => _isAddingScript;
        private set => SetProperty(ref _isAddingScript, value);
    }

    public string NewScriptName
    {
        get => _newScriptName;
        set => SetProperty(ref _newScriptName, value ?? string.Empty);
    }

    /// <summary>A new script on the built-in list is a C# one, if those are on.</summary>
    public bool NewScriptIsCSharp
    {
        get => _newScriptIsCSharp && CSharpScripts.On;
        set => SetProperty(ref _newScriptIsCSharp, value);
    }

    public bool CanRunTypedScript => SelectedTypedScript is not null && _client?.IsConnected == true;

    private void InitializeNewScript()
    {
        AddScriptCommand = new RelayCommand(() =>
        {
            NewScriptName = string.Empty;
            Deleting = null;
            IsAddingScript = true;
        });
        CancelAddScriptCommand = new RelayCommand(() => IsAddingScript = false);
        CreateScriptCommand = new RelayCommand(() => AddScript(NewScriptName, null));
        RunTypedScriptCommand = new RelayCommand(() =>
        {
            if (SelectedTypedScript is { } script)
            {
                CloseProfileOverlay();
                _ = RunCommandAsync(script.Display);
            }
        });
    }

    /// <summary>Copies in a script you already have as a file.</summary>
    public void AddScriptFile(string path) => AddScript(Path.GetFileNameWithoutExtension(path), path);

    private void AddScript(string name, string? from)
    {
        name = Regex.Replace(name.Trim().TrimStart('.', ';', '#'), @"\.(lic|txt|cmd|wiz|cs)$", string.Empty, RegexOptions.IgnoreCase);
        if (!NameRegex().IsMatch(name))
        {
            ScriptsNote = "Use letters, digits, - and _ in a script's name, with no spaces.";
            return;
        }

        var typed = ShowTypedScripts;
        var csharp = typed && (from is null ? NewScriptIsCSharp : CSharpScripts.IsOne(from));
        if (csharp ? CSharpScripts.Exists(name) : typed ? TypedScripts.Exists(name) : _lichScripts.Any(script => script.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            ScriptsNote = $"There is already a script called {name}. Nothing was changed.";
            return;
        }

        string path;
        try
        {
            if (typed)
            {
                path = csharp ? CSharpScripts.PathFor(name) : TypedScripts.PathFor(name);
            }
            else if (LichScriptsFolder is { } folder && Directory.Exists(folder))
            {
                path = LichScripts.PathForNew(folder, name);
            }
            else
            {
                ScriptsNote = "Could not find Lich's scripts folder.";
                return;
            }

            AppPaths.WriteWhole(path, from is not null ? File.ReadAllBytes(from)
                : System.Text.Encoding.UTF8.GetBytes(csharp ? CSharpScripts.Starter(name) : typed ? TypedScripts.Starter(name) : LichScripts.Starter(name)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ScriptsNote = $"Could not add {name}: {ex.Message}";
            return;
        }

        IsAddingScript = false;
        ScriptFilter = string.Empty;
        LoadScripts();
        SelectedLichScript = typed ? SelectedLichScript : LichScriptList.FirstOrDefault(script => script.Path == path);
        SelectedTypedScript = typed ? TypedScriptList.FirstOrDefault(script => script.Path == path) : SelectedTypedScript;
        ScriptsNote = $"Added {path}. Start it with {(csharp ? "#" : typed ? "." : ";")}{name}.{(csharp && from is not null ? " " + CSharpScripts.Warning : string.Empty)}";
        if (from is null)
        {
            EditorRequested?.Invoke(path);
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9][\w\-]*$")]
    private static partial Regex NameRegex();
}
