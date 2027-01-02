using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

public class AssistWaitTests
{
    [AvaloniaFact]
    public void Typing_half_a_second_and_spinning_by_tenths_updates_shared_settings()
    {
        var saved = AssistSettings.Load();
        var theme = new Avalonia.Themes.Fluent.FluentTheme();
        Application.Current!.Styles.Add(theme);
        var window = new Window { Width = 320, Height = 140 };
        try
        {
            new AssistSettings { Pull = false, Excluded = ["Elwen"] }.Save();
            using var vm = new MainWindowViewModel([]);
            new HudSettings().Save("Vesryn");
            vm.ActivateCharacter("Vesryn");
            var wait = new HudView(vm).AssistWait();
            var other = new TextBox();
            window.Content = new StackPanel { Children = { wait, other } };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var input = wait.GetVisualDescendants().OfType<TextBox>().Single();
            void Type(string value)
            {
                input.Focus();
                input.SelectAll();
                foreach (var digit in value) window.KeyTextInput(digit.ToString());
                other.Focus();
                Dispatcher.UIThread.RunJobs();
            }

            Assert.Equal(0.1m, wait.Minimum);
            Assert.Equal(10m, wait.Value);
            Type(".5");
            Assert.Equal(0.5m, wait.Value);
            Assert.Equal(0.5, vm.Assist.Wait);
            var loaded = AssistSettings.Load();
            Assert.Equal(0.5, loaded.Wait);
            Assert.False(loaded.Pull);
            Assert.Equal(["Elwen"], loaded.Excluded);
            var increase = wait.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "PART_IncreaseButton");
            var point = increase.TranslatePoint(new Point(increase.Bounds.Width / 2, increase.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0.6m, wait.Value);
            Assert.Equal(0.6, AssistSettings.Load().Wait);
            Type("2.75");
            Assert.Equal(2.75, AssistSettings.Load().Wait);
            Type("2.759");
            Assert.Equal(2.75m, wait.Value);
            Assert.Equal("2.75", input.Text);
            Assert.Equal(2.75, AssistSettings.Load().Wait);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2.85m, wait.Value);
            Assert.Equal(2.85, AssistSettings.Load().Wait);
            Type("1.15");
            Assert.Equal(1.15m, wait.Value);
            Assert.Equal(1.15, AssistSettings.Load().Wait);
            Type("0.5");
            Assert.Equal(0.5, AssistSettings.Load().Wait);
            Type("0.19");
            Assert.Equal(0.19m, wait.Value);
            Assert.Equal(0.19, AssistSettings.Load().Wait);
            Type("0.199");
            Assert.Equal(0.19m, wait.Value);
            Assert.Equal("0.19", input.Text);
            Assert.Equal(0.19, AssistSettings.Load().Wait);
            Type("0");
            Assert.Equal(0.1m, wait.Value);
            Assert.Equal(0.1, AssistSettings.Load().Wait);
            Type("121");
            Assert.Equal(120m, wait.Value);
        }
        finally
        {
            window.Close();
            Application.Current.Styles.Remove(theme);
            saved.Save();
        }
    }

    [Theory]
    [InlineData("{}", 10)]
    [InlineData("""{"Wait":17}""", 17)]
    [InlineData("""{"Wait":0.5}""", 0.5)]
    [InlineData("""{"Wait":5,"WaitSeconds":0.5}""", 0.5)]
    [InlineData("""{"WaitSeconds":0.5,"Wait":5}""", 0.5)]
    [InlineData("""{"Wait":2.759}""", 2.75)]
    [InlineData("""{"WaitSeconds":1.159,"Wait":5}""", 1.15)]
    [InlineData("""{"Wait":0}""", 0.1)]
    [InlineData("""{"WaitSeconds":-1}""", 0.1)]
    [InlineData("""{"WaitSeconds":0.001}""", 0.1)]
    [InlineData("""{"WaitSeconds":130}""", 120)]
    [InlineData("""{"Wait":300}""", 120)]
    public void Old_and_new_files_use_the_most_precise_wait_within_limits(string json, double expected) =>
        Assert.Equal(expected, JsonSerializer.Deserialize<AssistSettings>(json)!.Repair().Wait);

    [Theory]
    [InlineData(2.759, 2750)]
    [InlineData(1.15, 1150)]
    [InlineData(0.19, 190)]
    [InlineData(0.001, 100)]
    public void The_planner_uses_whole_hundredths_of_a_second(double wait, int milliseconds)
    {
        var settings = new AssistSettings { Wait = wait };
        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), AssistPlanner.Rest(settings, AssistKind.Pull, 1, isGuest: false));
    }

    private sealed record OlderSettings(int Wait, bool Rally, bool Pull, string[] Excluded);

    [AvaloniaFact]
    public void A_fractional_wait_survives_transfer_and_older_windows_can_read_the_other_choices()
    {
        var saved = AssistSettings.Load();
        try
        {
            new AssistSettings { Wait = 0.5, Pull = false, Rally = true, Excluded = ["Olryn"] }.Save();
            var old = JsonSerializer.Deserialize<OlderSettings>(File.ReadAllText(AssistSettings.FilePath))!;
            Assert.Equal(5, old.Wait);
            Assert.False(old.Pull);
            Assert.True(old.Rally);
            Assert.Equal(["Olryn"], old.Excluded);

            var entry = SettingsParts.Gather(null, []).Single(item => item.Kind == "game" && item.Name == "Group Assist");
            new AssistSettings().Save();
            SettingsParts.Apply([entry], null, null);
            var restored = AssistSettings.Load();
            Assert.Equal(0.5, restored.Wait);
            Assert.True(restored.Rally);
            Assert.Equal(["Olryn"], restored.Excluded);

            restored.Wait = 12.759;
            restored.Save();
            Assert.Equal(12.75, AssistSettings.Load().Wait);
            Assert.Equal(13, JsonSerializer.Deserialize<OlderSettings>(File.ReadAllText(AssistSettings.FilePath))!.Wait);

            restored.Wait = 12;
            restored.Save();
            Assert.Equal(12, AssistSettings.Load().Wait);
            Assert.DoesNotContain("WaitSeconds", File.ReadAllText(AssistSettings.FilePath));
        }
        finally
        {
            saved.Save();
        }
    }
}
