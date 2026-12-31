using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ironmantle.Controls;
using Ironmantle.Models;
using Ironmantle.Services;
using Ironmantle.ViewModels;
using Ironmantle.Views;

namespace Ironmantle.Tests;

/// <summary>
/// Takes the pictures in the guides from the real panels, with made-up characters. Only when asked to:
/// set IRONMANTLE_PICTURES to a folder and run the tests with --filter Pictures. The Battlefield needs the artwork.
/// </summary>
public class Pictures
{
    public static string? Folder { get; } = Environment.GetEnvironmentVariable("IRONMANTLE_PICTURES") is { Length: > 0 } folder ? folder : null;

    private const string Setting =
        "<nav rm='7120'/>\n<roommeta terrain='1' climate='4' inside='0'/>\n<streamWindow id='room' title='Room' subtitle=\" - [Darkstone Castle, Courtyard - 6100]\"/>\n" +
        "<dialogData id='minivitals'><progressBar id='health' value='82' text='health 148/180'/><progressBar id='mana' value='64' text='mana 121/189'/>" +
        "<progressBar id='stamina' value='90' text='stamina 104/115'/><progressBar id='spirit' value='100' text='spirit 11/11'/></dialogData>\n" +
        "<dialogData id='expr'><progressBar id='mindState' value='40' text='clear' field_exp='412' max_field_exp='1005'/><label id='yourLvl' value='Level 42'/><progressBar id='nextLvlPB' value='38' text='21,480 until next level'/></dialogData>\n" +
        "<dialogData id='stance'><progressBar id='pbarStance' value='100' text='defensive (100%)'/></dialogData>\n<dialogData id='encum'><progressBar id='encumlevel' value='5' text='None'/></dialogData>\n" +
        "<dialogData id='injuries'><image id='leftArm' name='Injury2'/><image id='head' name='Scar1'/><image id='rightLeg' name='Injury1'/></dialogData>\n" +
        "<dialogData id='Active Spells'><progressBar id='101' value='80' text='Spirit Warding I' time='2:41:10'/><progressBar id='103' value='80' text='Spirit Defense' time='2:41:10'/><progressBar id='107' value='78' text='Spirit Warding II' time='2:36:40'/><progressBar id='401' value='60' text='Elemental Defense I' time='1:58:02'/></dialogData>\n" +
        "<dialogData id='Buffs'><progressBar id='115' value='55' text='Fasthr&apos;s Reward' time='0:21:30'/><progressBar id='9' value='30' text='Celerity' time='0:00:48'/></dialogData>\n" +
        "<dialogData id='Debuffs'><progressBar id='7' value='40' text='Dazed' time='0:00:09'/></dialogData>\n" +
        "<dialogData id='Cooldowns'><progressBar id='8' value='70' text='Berserk' time='0:01:42'/></dialogData>\n" +
        "<right exist=\"1\" noun=\"longsword\">vultite longsword</right><left exist=\"2\" noun=\"shield\">steel kite shield</left><spell>None</spell>\n" +
        "<compass><dir value=\"n\"/><dir value=\"e\"/><dir value=\"sw\"/><dir value=\"out\"/></compass><indicator id='IconSTANDING' visible='y'/>\n";

    private const string Fight =
        "<component id='room objs'>You also see <pushBold/>a <a exist=\"31\" noun=\"troll\">forest troll</a><popBold/>, <pushBold/>a <a exist=\"32\" noun=\"troll\">forest troll</a><popBold/> that appears stunned and <pushBold/>a <a exist=\"33\" noun=\"orc\">dark orc</a><popBold/>.</component>\n" +
        "<component id='room players'>Also here: <a exist=\"-1\" noun=\"Brielle\">Brielle</a>, <a exist=\"-2\" noun=\"Corwin\">Corwin</a></component>\n" +
        "<crtrStatus exist='31' health='74' maxhealth='180'/><crtrStatus exist='32' health='120' maxhealth='180' stunned='1'/><crtrStatus exist='33' health='95' maxhealth='95'/>\n" +
        "<dialogData id='combat'><dropDownBox id='dDBTarget' value='forest troll' content_value='#31,#32,#33' content_text='troll,troll,orc'/></dialogData>\n";

    private const string Story =
        "<style id=\"roomName\"/>[Darkstone Castle, Courtyard - 6100]<style id=\"\"/>\n<style id=\"roomDesc\"/>Weeds push up between the flagstones, and one tower leans over the broken gate.<style id=\"\"/>\n" +
        "You also see <pushBold/>a <a exist=\"31\" noun=\"troll\">forest troll</a><popBold/>, <pushBold/>a <a exist=\"32\" noun=\"troll\">forest troll</a><popBold/> and <pushBold/>a <a exist=\"33\" noun=\"orc\">dark orc</a><popBold/>.\n" +
        "Obvious paths: <d>north</d>, <d>east</d>, <d>southwest</d>, <d>out</d>\n" +
        "<prompt time=\"1\">&gt;</prompt>\nYou swing a <a exist=\"1\" noun=\"longsword\">vultite longsword</a> at <pushBold/>a <a exist=\"31\" noun=\"troll\">forest troll</a><popBold/>!\n" +
        "  AS: +214 vs DS: +118 with AvD: +36 + d100 roll: +61 = +193\n   ... and hit for 46 points of damage!\n   Strong slash across the chest!\n<prompt time=\"2\">&gt;</prompt>\n" +
        "<pushBold/>A <a exist=\"33\" noun=\"orc\">dark orc</a><popBold/> swings a rusty waraxe at you!\n  AS: +142 vs DS: +231 with AvD: +31 + d100 roll: +40 = -18\n   A clean miss.\n<prompt time=\"3\">&gt;</prompt>\n" +
        "<preset id=\"speech\"><a exist=\"-1\" noun=\"Brielle\">Brielle</a> says, \"That one is stunned.\"</preset>\n<prompt time=\"4\">&gt;</prompt>\n";

    private static async Task SettleAsync(int turns = 12)
    {
        for (var turn = 0; turn < turns; turn++)
        {
            await Task.Delay(50);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static void Save(Window window, string name, Rect? part = null)
    {
        using var whole = window.CaptureRenderedFrame()!;
        var path = Path.Combine(Folder!, name + ".png");
        if (part is null)
        {
            whole.Save(path);
            return;
        }

        var scale = whole.PixelSize.Width / window.ClientSize.Width;
        var place = part.Value.Intersect(new Rect(window.ClientSize));
        var size = new PixelSize((int)(place.Width * scale), (int)(place.Height * scale));
        using var cut = new RenderTargetBitmap(size);
        using (var context = cut.CreateDrawingContext())
        {
            context.DrawImage(whole, new Rect(place.X * scale, place.Y * scale, size.Width, size.Height), new Rect(0, 0, size.Width, size.Height));
        }

        cut.Save(path);
    }

    private static HotButton Key(string name, string command, Avalonia.Input.Key key = Avalonia.Input.Key.None)
    {
        var button = new HotButton { Name = name, Command = command };
        button.SetKey(key, Avalonia.Input.KeyModifiers.None);
        return button;
    }

    /// <summary>The panel with its tabs around it.</summary>
    private static Rect Group(Visual content, double height)
    {
        var group = content.GetVisualAncestors().First(above => above.GetVisualDescendants().OfType<TabStrip>().Any());
        return new Rect(group.TranslatePoint(default, (Visual)group.GetVisualRoot()!)!.Value, group.Bounds.Size.WithHeight(Math.Min(height, group.Bounds.Height)));
    }

    private static void Call(object on, string method, params object[] with) =>
        on.GetType().GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(on, with);

    [AvaloniaFact]
    public async Task Picture_of_the_inventory()
    {
        if (Folder is null)
        {
            return;
        }

        Directory.CreateDirectory(Folder);
        var pack = new InventoryTests.Pack();
        pack.Things.Clear();
        string[] names = ["ayana leaf", "blue crystal", "flask of holy water", "glimmering opal", "gold ring", "rolled parchment", "ruby", "silver-edged mirror", "steel lockpick", "twisted iron wand", "vultite dagger"];
        for (var i = 0; i < names.Length; i++)
        {
            pack.Things[$"{100 + i}"] = (names[i], i % 3 == 1 ? "91" : "90");
        }

        for (var i = 0; i < 9; i++)
        {
            pack.Things[$"{200 + i}"] = i < 5 ? ("glimmering opal", "90") : ("gold ring", "91");
        }

        var window = new InventoryWindow(pack.Keeper, pack.State) { Height = 560 };
        window.Show();
        await SettleAsync();
        var many = window.GetVisualDescendants().OfType<TextBox>().First(box => Avalonia.Automation.AutomationProperties.GetName(box) == "How many: glimmering opal");
        many.Focus();
        many.Text = "2";
        window.GetVisualDescendants().OfType<TextBox>().First().Focus();

        await SettleAsync();
        Save(window, "inventory");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Pictures_for_the_guides()
    {
        if (Folder is null)
        {
            return;
        }

        Directory.CreateDirectory(Folder);
        var brielle = new GroupMember { Mind = new(38, ""), Stamina = new(57, "57/100"), Spirit = new(91, "10/11"), Effects = [.. Enumerable.Range(1, 9).Select(n => new GroupEffect("Buff " + n, false, null))], Name = "Brielle", Health = 46, HealthText = "71/154", Mana = 80, ManaText = "240/300", RoomId = "7120", Look = "cleric/female_1", Injuries = [new("chest", 2, false)], Indicators = ["STANDING", "BLEEDING"], Burden = 2, BurdenText = "Light", Bounty = new(BountyState.Active, "Cull", "forest troll", 13, 20), Spells = [108, 113, 114, 209] };
        var corwin = new GroupMember { Mind = new(100, ""), Stamina = new(96, "96/100"), Spirit = new(91, "10/11"), Effects = [.. Enumerable.Range(1, 16).Select(n => new GroupEffect("Buff " + n, false, null)), new("Slow", true, DateTime.UtcNow.AddSeconds(67)), new("Poison", true, null)], Name = "Corwin", Health = 100, HealthText = "163/163", Mana = 35, ManaText = "42/120", RoomId = "7120", Look = "ranger/male_1", Indicators = ["STANDING"], RoundtimeEnds = DateTime.UtcNow.AddMinutes(1), Bounty = new(BountyState.Done, "Bounty done", "", 0, 0), Spells = [108] };
        var daela = new GroupMember { Mind = new(72, ""), Stamina = new(84, "84/100"), Spirit = new(91, "10/11"), Effects = [.. Enumerable.Range(1, 12).Select(n => new GroupEffect("Buff " + n, false, null)), new("Dazed", true, DateTime.UtcNow.AddSeconds(28))], Name = "Daela", Health = 88, HealthText = "139/158", Mana = 91, ManaText = "310/340", RoomId = "7118", Look = "wizard/female_1", Indicators = ["PRONE", "STUNNED"], Bounty = new(BountyState.Active, "Rescue", "kidnapped son", 0, 0), Disarms = [new("runestaff", "7118", DateTime.UtcNow)] };
        using var vm = new MainWindowViewModel([]);
        var others = new[] { brielle, corwin, daela }.Select(member =>
        {
            var link = new LocalGroup();
            link.Start();
            link.Publish(member);
            return link;
        }).ToList();
        var window = new MainWindow { DataContext = vm, Width = 1400, Height = 900 };
        window.Show();
        vm.ActivateCharacter("Alaric");
        vm.Hud.Look = "warrior/male_1";
        vm.Hud.Layout = new DockLayout
        {
            LeftWidth = 250,
            RightWidth = 270,
            Left = [DockGroup.Of("mind"), DockGroup.Of("stance"), DockGroup.Of("enc"), DockGroup.Of("chips"), DockGroup.Of("hands"), DockGroup.Of("body"), DockGroup.Sized(330, "effects", "buffs")],
            Center = [DockGroup.Sized(390, "battle"), DockGroup.Of("story", "thoughts", "speech", "deaths")],
            Right = [DockGroup.Of("group"), DockGroup.Sized(150, "board"), DockGroup.Of("actions"), DockGroup.Of("xp", "bounty", "notes")]
        };
        vm.Hud.Bar.Buttons.Clear();
        vm.Hud.Bar.Buttons.AddRange([Key("Attack", "attack", Avalonia.Input.Key.F1), Key("Hide", "stand\\rhide", Avalonia.Input.Key.F2), Key("Loot", "loot", Avalonia.Input.Key.F3), Key("Defend", "stance defensive", Avalonia.Input.Key.F4), Key("Offense", "stance offensive", Avalonia.Input.Key.F5), Key("Stand", "stand"), Key("Stow", "stow right"), Key("Bank", ";go2 bank")]);
        vm.ButtonsWereChanged();
        vm.CloseLoginOverlayCommand.Execute(null);
        window.Hud!.Dock.SetLayout(vm.Hud.Layout);
        vm.ReceiveText(Setting);
        vm.ReceiveText(Fight);
        for (var turn = 0; turn < 60 && vm.GroupMembers.Count < 3; turn++)
        {
            await SettleAsync(2);
        }

        vm.FeedLines.Clear();
        vm.ReceiveText(Story);
        await SettleAsync(20);
        Save(window, "ironmantle");

        // Panels by themselves, a little larger than in use.
        Control Panel(string id) => window.Hud.Panels.First(panel => panel.Id == id).Content;
        Save(window, "effects", Group(Panel("effects"), 172));
        Save(window, "group", Group(Panel("group"), 400));
        Save(window, "battlefield", Group(Panel("battle"), 400));
        vm.SetGroupLayout(GroupLayout.Portraits);
        await SettleAsync(10);
        Save(window, "portraits", Group(Panel("group"), 400));
        vm.SetGroupLayout(GroupLayout.Party);
        await SettleAsync(5);
        Save(window, "party", Group(Panel("group"), 400));
        vm.SetGroupLayout(GroupLayout.Compact);
        await SettleAsync(4);

        Call(window.Hud, "TogglePicker");
        await SettleAsync(4);
        Save(window, "panels", new Rect(488, 0, 912, 506));
        Call(window.Hud, "TogglePicker");

        Call(window.Hud, "ShowAssist", Panel("group"));
        await SettleAsync(4);
        Save(window, "group-assist", new Rect(1024, 166, 376, 734));
        window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);

        vm.OpenProfileThemesCommand.Execute(null);
        await SettleAsync(4);
        Save(window, "themes", new Rect(401, 60, 879, 500));
        window.Close();

        var squares = new HotBar { Squares = true, Count = 10 };
        squares.Buttons.AddRange(vm.Hud.Bar.Buttons);
        var pads = new StackPanel { Spacing = 14, Margin = new Thickness(10), Children = { new ActionPad(vm, vm.Hud.Bar) { Width = 300, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left }, new ActionPad(vm, squares) } };
        var bars = new Window { Content = pads, Width = 640, SizeToContent = SizeToContent.Height };
        bars.Show();
        await SettleAsync(4);
        Save(bars, "action-buttons");
        bars.Close();

        var guide = new HelpWindow(_ => { }) { Width = 1080, Height = 700 };
        guide.Show();
        guide.Show("docs/hunting.md");
        await SettleAsync(4);
        Save(guide, "help");
        guide.Close();
        foreach (var link in others)
        {
            await link.DisposeAsync();
        }
    }

    [AvaloniaFact]
    public async Task Picture_of_the_form_builder()
    {
        if (Folder is null)
        {
            return;
        }

        const string script = """
            /* form heal "Group Heal"
              tabs main
                tab "Heal"
                  group "Who to heal" color=blue
                    field who "Name" value="Alaric"
                    row
                      choice spell "Spell" choices="Heal | Cure" value="Heal"
                      toggle full "Heal scars too" on
                  bar mana "Mana" value=64
                  row
                    button heal "Heal"
                    button stop "Stop" color=red
                  list log rows=5
                tab "Settings"
            */
            """;
        var window = new Ironmantle.Views.FormBuilderWindow(script, false) { Width = 1000, Height = 540 };
        window.Show();
        await SettleAsync(10);
        var heal = window.Where(window.Form.All().Single(part => part.Name == "heal")).Center;
        window.MouseDown(heal, Avalonia.Input.MouseButton.Left);
        window.MouseUp(heal, Avalonia.Input.MouseButton.Left);
        await SettleAsync(10);
        Save(window, "form-builder", new Rect(0, 0, 1000, 540));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Picture_of_the_script_editor()
    {
        if (Folder is null)
        {
            return;
        }

        CSharpScripts.Set(true);
        var path = Path.Combine(Setup.Folder("scripts"), "gems.cs");
        File.WriteAllText(path, "// Picks up every gem in the room\nforeach (var gem in GameObj.Loot.Where(item => item.IsType(\"gem\")))\n{\n    await Game.Send($\"get {gem.Ref}\");\n    await Me.WaitForRoundtime();\n}\n\nif (Me.Health < 50)\n{\n    Echo(\"Time to rest.\");\n}\n\n");
        var window = new ScriptEditorWindow(path) { Width = 860, Height = 560 };
        window.Show();
        window.Editor.CaretOffset = window.Editor.Text.Length;
        window.Editor.TextArea.PerformTextInput("GameObj");
        window.Editor.TextArea.PerformTextInput(".");
        for (var turn = 0; turn < 100 && window.Assist!.List is null; turn++)
        {
            await SettleAsync(2);
        }

        await SettleAsync(20);
        Save(window, "script-editor", new Rect(0, 46, 860, 514));
        CSharpScripts.Set(false);
        window.Editor.IsModified = false;
        window.Close();
    }
}
