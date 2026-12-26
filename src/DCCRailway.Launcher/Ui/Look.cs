using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using DCCRailway.Launcher.Core;

namespace DCCRailway.Launcher.Ui;

/// <summary>The launcher's few shapes, as the web app has them: a lamp (green on, red off, amber worth knowing, grey unknown), a row, a card.</summary>
internal static class Look {
    public static readonly IBrush Green = new SolidColorBrush(Color.Parse("#16A34A"));
    public static readonly IBrush Red = new SolidColorBrush(Color.Parse("#DC2626"));
    public static readonly IBrush Amber = new SolidColorBrush(Color.Parse("#D97706"));
    public static readonly IBrush Grey = new SolidColorBrush(Color.Parse("#9CA3AF"));
    public static readonly IBrush Faint = new SolidColorBrush(Color.Parse("#526072"));   // the web app's --dcc-muted
    // The web app's Cobalt style (dcc.css), so the launcher looks like the railway it starts.
    public static readonly Color AccentColour = Color.Parse("#2952E3");                    // --dcc-accent
    public static readonly IBrush Accent = new SolidColorBrush(AccentColour);
    public static readonly IBrush Page = new SolidColorBrush(Color.Parse("#F2F4F8"));       // --dcc-bg
    public static readonly IBrush Card = Brushes.White;                                    // --dcc-panel
    public static readonly IBrush Line = new SolidColorBrush(Color.Parse("#D7DBE0"));       // --dcc-line
    public static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#15202E"));        // --dcc-text
    public static readonly IBrush TopBar = new SolidColorBrush(Color.Parse("#17202B"));     // --dcc-topbar
    public static readonly IBrush OnTopBar = new SolidColorBrush(Color.Parse("#A9B4C2"));   // quiet words on the top bar
    public static readonly IBrush Soft = new SolidColorBrush(Color.Parse("#EAF0FF"));       // --dcc-soft
    public static readonly FontFamily Mono = new("Menlo, Consolas, DejaVu Sans Mono, monospace");

    public static Ellipse Lamp(IBrush colour, double size = 10) => new() { Width = size, Height = size, Fill = colour, VerticalAlignment = VerticalAlignment.Center };

    public static IBrush Of(CheckState state) => state switch {
        CheckState.Ok => Green, CheckState.Warning => Amber, CheckState.Problem => Red, _ => Grey
    };

    public static IBrush Of(ServerState state) => state switch {
        ServerState.Running => Green, ServerState.Starting or ServerState.Stopping => Amber, ServerState.Exited => Red, _ => Grey
    };

    /// <summary>A connection's lamp: green connected, amber connecting, red faulted or disconnected.</summary>
    public static IBrush OfConnection(string state) => state.ToLowerInvariant() switch {
        "connected" => Green, "connecting" => Amber, "disconnected" or "faulted" => Red, _ => Grey
    };

    public static TextBlock Text(string text, double size = 13, FontWeight weight = FontWeight.Normal, IBrush? colour = null) {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        if (colour is not null) block.Foreground = colour; // else the theme's text colour (a null brush would draw nothing)
        return block;
    }

    /// <summary>A section's name, as the web app's card headings: small capitals, muted.</summary>
    public static TextBlock Heading(string text) => new() {
        Text = text.ToUpperInvariant(), FontSize = 11.5, FontWeight = FontWeight.Bold, Foreground = Faint, LetterSpacing = 0.6, Margin = new Thickness(0, 0, 0, 6)
    };

    /// <summary>A white card with the web app's thin border and round corners, holding its heading and content.</summary>
    public static Border CardOf(string? heading, Control content) => new() {
        Background = Card, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
        Padding = new Thickness(14, 12), Child = heading is null ? content : Down(0, Heading(heading), content)
    };

    /// <summary>Makes a button the red Stop, or back to the blue accent.</summary>
    public static void Danger(Button button, bool danger) {
        button.Classes.Set("accent", !danger);
        if (danger) {
            button.Background = Red;
            button.Foreground = Brushes.White;
        } else {
            button.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty);
            button.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.ForegroundProperty);
        }
    }

    public static Button Button(string text, Action click, bool accent = false) {
        var b = new Button { Content = text, Padding = new Thickness(14, 6) };
        if (accent) b.Classes.Add("accent");
        b.Click += (_, _) => click();
        return b;
    }

    public static StackPanel Across(params Control[] items) {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var i in items) row.Children.Add(i);
        return row;
    }

    public static StackPanel Down(double spacing, params Control[] items) {
        var col = new StackPanel { Spacing = spacing };
        foreach (var i in items) col.Children.Add(i);
        return col;
    }

    /// <summary>A lamp, a name and its detail, with an optional button at the end.</summary>
    public static Grid LampRow(IBrush lamp, string name, string detail, Control? end = null) {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 4) };
        var l = Lamp(lamp);
        l.Margin = new Thickness(2, 4, 10, 0);
        l.VerticalAlignment = VerticalAlignment.Top;
        grid.Children.Add(l);
        var words = Down(1, Text(name, 13, FontWeight.SemiBold), Text(detail, 12, colour: Faint));
        Grid.SetColumn(words, 1);
        grid.Children.Add(words);
        if (end is not null) {
            end.Margin = new Thickness(10, 0, 0, 0);
            end.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(end, 2);
            grid.Children.Add(end);
        }
        return grid;
    }

    /// <summary>A label above its field, with a line of help under it.</summary>
    public static StackPanel Field(string label, Control field, string? help = null) {
        var col = Down(4, Text(label, 13, FontWeight.SemiBold), field);
        if (help is not null) col.Children.Add(Text(help, 11, colour: Faint));
        return col;
    }

    /// <summary>A text box with a button beside it (a folder and its Choose… button).</summary>
    public static Grid WithButton(TextBox box, Button button) {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(box);
        button.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(button, 1);
        grid.Children.Add(button);
        return grid;
    }
}
