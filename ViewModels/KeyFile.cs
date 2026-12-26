using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Input;
using Ironmantle.Services;

namespace Ironmantle.ViewModels;

internal sealed record PersistedHotkeyBinding(string Key, string Modifiers, string ActionText, bool IsBuiltIn);

/// <summary>The files key bindings are kept in: one for every character and one for each.</summary>
internal static class KeyFile
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string Folder => Path.Combine(AppPaths.Root, "Profiles");

    /// <summary>No character means the Global set.</summary>
    public static string PathFor(string? character) => Path.Combine(Folder, $"hotkeys.{(character is null ? "global" : character.ToLowerInvariant())}.json");

    private static bool IsGlobal(string path) => Path.GetFileName(path).Equals("hotkeys.global.json", StringComparison.OrdinalIgnoreCase);

    /// <summary>Null for a key this version does not know.</summary>
    public static HotkeyBindingViewModel? Open(PersistedHotkeyBinding saved, string bindingSet = "Global")
    {
        if (!Enum.TryParse<Key>(saved.Key, ignoreCase: true, out var key))
        {
            return null;
        }

        Enum.TryParse<KeyModifiers>(saved.Modifiers, ignoreCase: true, out var modifiers);
        return new HotkeyBindingViewModel(bindingSet, key, modifiers, saved.ActionText, saved.IsBuiltIn);
    }

    public static PersistedHotkeyBinding Saved(HotkeyBindingViewModel binding) => new(binding.Key.ToString(), binding.Modifiers.ToString(), binding.ActionText, binding.IsBuiltIn);

    /// <summary>With no file, Global has the standard keypad directions.</summary>
    public static List<HotkeyBindingViewModel> Read(string? path, string bindingSet = "Global") =>
        path is null || !File.Exists(path)
            ? bindingSet == "Global" && (path is null || IsGlobal(path)) ? MainWindowViewModel.DefaultKeyBindings() : []
            : (JsonSerializer.Deserialize<List<PersistedHotkeyBinding>>(File.ReadAllText(path), Options) ?? [])
                .Select(saved => Open(saved, bindingSet))
                .OfType<HotkeyBindingViewModel>()
                .ToList();

    /// <summary>Reads the file, makes the change and writes it back. Throws rather than writing over a file it cannot read.</summary>
    public static void Change(string path, Action<List<HotkeyBindingViewModel>> change)
    {
        List<HotkeyBindingViewModel> bindings;
        try
        {
            bindings = Read(path);
        }
        catch (JsonException ex)
        {
            throw new IOException($"{path} is damaged ({ex.Message})", ex);
        }

        change(bindings);
        if (bindings.Count == 0)
        {
            // With no file, Global goes back to the standard keypad directions.
            File.Delete(path);
            return;
        }

        AppPaths.WriteWhole(path, JsonSerializer.Serialize(bindings.OrderBy(binding => binding.GestureDisplay, StringComparer.OrdinalIgnoreCase).Select(Saved).ToList(), Options));
    }
}
