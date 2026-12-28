using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Ironmantle.Controls;
using Ironmantle.Services;
using Ironmantle.ViewModels;

namespace Ironmantle.Views;

public partial class LoginView : UserControl
{
    // Fades instead of hiding so the text under the bar doesn't jump.
    public static readonly IValueConverter BusyOpacity = new FuncValueConverter<bool, double>(busy => busy ? 1 : 0);

    public LoginView()
    {
        InitializeComponent();
    }

    private async void FindLich_OnClick(object? sender, RoutedEventArgs e)
    {
        if (await FilePick.OpenAsync(this, "Find Lich", "Lich", "lich.rbw") is { } file && DataContext is MainWindowViewModel viewModel)
        {
            viewModel.UseLich(file);
        }
    }

    // Later, because saving rebuilds the cards and one of them may be what closed this.
    private void QuickOptions_OnClosed(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => (DataContext as MainWindowViewModel)?.SaveQuickLoginGroups());

    private void Form_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.Source is TextBox && DataContext is MainWindowViewModel { IsLoginBusy: false } viewModel)
        {
            viewModel.FetchCharactersCommand.Execute(null);
            e.Handled = true;
        }
    }
}

/// <summary>Forged plate behind the login: riveted iron, lit from above, with a brass edge.</summary>
public sealed class LoginBackdrop : Control
{
    private static IBrush Glow() => new RadialGradientBrush
    {
        Center = new RelativePoint(0.5, 0.18, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(0.5, 0.18, RelativeUnit.Relative),
        RadiusX = new RelativeScalar(0.75, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(0.7, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Themes.Now("#2B333D"), 0),
            new GradientStop(Themes.Now("#151A20"), 0.5),
            new GradientStop(Themes.Now("#080A0D"), 1)
        }
    }.ToImmutable();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Themes.Changed += InvalidateVisual;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Themes.Changed -= InvalidateVisual;
    }

    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        context.FillRectangle(Glow(), all);

        const double width = 132, height = 152;
        var dark = new Pen(HudTheme.Solid("#59000000"), 1.5);
        var light = new Pen(HudTheme.Solid("#0DFFFFFF"));
        var rivet = HudTheme.Solid("#24D3AB58");
        for (var row = 0; row * height * 0.75 < all.Height + height; row++)
        {
            for (var column = -1; column * width < all.Width + width; column++)
            {
                var x = (column * width) + (row % 2 * width / 2);
                var y = (row * height * 0.75) - (height / 4);
                var top = new Point(x + (width / 2), y);
                var left = new Point(x, y + (height / 4));
                var foot = new Point(x, y + (height * 0.75));
                context.DrawLine(dark, top, left);
                context.DrawLine(dark, left, foot);
                context.DrawLine(dark, top, new Point(x + width, y + (height / 4)));
                context.DrawLine(light, top + new Point(0, 1.5), left + new Point(0, 1.5));
                context.DrawEllipse(rivet, null, left, 2.5, 2.5);
            }
        }

        context.DrawRectangle(new Pen(HudTheme.Solid("#6B5A36"), 1), all.Deflate(5.5));
        context.DrawRectangle(new Pen(HudTheme.Solid("#33D3AB58"), 1), all.Deflate(8.5));
    }
}
