using Microsoft.Data.Sqlite;
using Microsoft.Maui.Controls.Shapes;

namespace CalorieContext.Mobile;

internal static class BiometricRow
{
    internal static string Tint(BioMetric metric) => metric switch
    {
        BioMetric.Glucose or BioMetric.Sleep => "HealthInfo",
        BioMetric.HeartRate or BioMetric.Waist => "WaterAccent",
        _ => "Accent"
    };

    internal static View Create(BiometricHistory history, BioMetric metric, Func<Task> open, bool mini = true)
    {
        var type = Measurement.For(metric);
        var rows = history.For(metric);
        var latest = rows.FirstOrDefault();
        string caption = latest == null ? "No readings" : latest.Day == history.Last ? latest.Time : $"{latest.Day:MMM d}";
        if (latest != null && rows.Count(r => r.Day == latest.Day) is int count && count > 1)
            caption += $" · {count} entries";
        var icon = new GlyphView
        {
            Symbol = metric switch
            {
                BioMetric.Pressure => AppGlyph.Pressure, BioMetric.HeartRate => AppGlyph.Pulse,
                BioMetric.Glucose => AppGlyph.Water, BioMetric.Weight => AppGlyph.CheckIn,
                BioMetric.Sleep => AppGlyph.Clock, BioMetric.Mood => AppGlyph.Health,
                _ => AppGlyph.Target
            },
            HeightRequest = 21, WidthRequest = 21, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center
        };
        icon.SetDynamicResource(GlyphView.TintProperty, Tint(metric));
        var badge = new Border
        {
            StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 11 },
            WidthRequest = 33, HeightRequest = 35, VerticalOptions = LayoutOptions.Center, Content = icon
        };
        badge.SetDynamicResource(VisualElement.BackgroundColorProperty, metric == BioMetric.HeartRate ? "WaterSurface" : "AccentSurface");
        var line = new BoxView { HeightRequest = 1, VerticalOptions = LayoutOptions.Start };
        line.SetDynamicResource(BoxView.ColorProperty, "Divider");
        var content = new Grid
        {
            ColumnDefinitions = [new(33), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)],
            ColumnSpacing = 7, Padding = new Thickness(0, 9), InputTransparent = true, MinimumHeightRequest = 61
        };
        var title = new Label { Text = type.Name, FontAttributes = FontAttributes.Bold, FontSize = 15 };
        content.Add(badge, 0);
        content.Add(new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center, Spacing = 2,
            Children = { title, Caption(caption) }
        }, 1);
        if (mini && latest != null && history.Daily(metric, latest.Unit) is { Length: > 1 } daily)
        {
            var chart = new GraphicsView
            {
                HeightRequest = 32, WidthRequest = 48, VerticalOptions = LayoutOptions.Center,
                Drawable = new BiometricPlot(history.First, history.Last, daily, mini: true)
            };
            content.Add(chart, 2);
            content.SizeChanged += (_, _) => chart.IsVisible = content.Width >= 305;
        }
        var result = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.End,
            Children = { new Label { Text = latest?.Amount ?? "—", FontAttributes = FontAttributes.Bold,
                FontSize = 18, HorizontalTextAlignment = TextAlignment.End },
                Caption(latest?.Unit ?? type.Units[0], TextAlignment.End) }
        };
        content.Add(result, 3);
        var tap = new Button { Padding = 0, BackgroundColor = Colors.Transparent, AutomationId = $"OpenBio{metric}" };
        SemanticProperties.SetDescription(tap, $"{type.Name}, {latest?.Amount} {latest?.Unit}, {caption}. Open history");
        tap.Clicked += async (_, _) => await open();
        return new Grid { Children = { line, content, tap } };
    }

    private static Label Caption(string text, TextAlignment alignment = TextAlignment.Start)
    {
        var label = new Label { Text = text, FontSize = 13, HorizontalTextAlignment = alignment };
        label.SetDynamicResource(VisualElement.StyleProperty, "Caption");
        return label;
    }
}

internal sealed class MeasurementsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly VerticalStackLayout list = new() { Padding = new Thickness(16, 8, 16, 18) };
    private bool busy;
    private int generation;

    internal MeasurementsPage(DiaryStore diary, DateOnly day)
    {
        this.diary = diary;
        this.day = day;
        Title = "All measurements";
        Content = new ScrollView { Content = list };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        generation++;
        base.OnDisappearing();
    }

    private async Task RefreshAsync()
    {
        int request = ++generation;
        try
        {
            var data = await Task.Run(() => diary.ReadBiometrics(day, 90));
            if (request != generation) return;
            list.Clear();
            list.Add(new Label { Text = "Your favorites", FontSize = 21, FontAttributes = FontAttributes.Bold });
            var description = new Label { Text = $"Tap a star to change the three readings on Health. Latest values in the 90 days through {day:MMM d, yyyy}.",
                Margin = new Thickness(0, 6, 0, 10) };
            description.SetDynamicResource(StyleProperty, "Caption");
            list.Add(description);
            foreach (var metric in data.Pins.Concat(Measurement.All.Select(m => m.Metric).Except(data.Pins)))
            {
                var pinned = data.Pins.Contains(metric);
                var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(46)], ColumnSpacing = 4 };
                row.Add(BiometricRow.Create(data, metric, () => OpenAsync(metric), false), 0);
                var favorite = new Button { Text = pinned ? "★" : "☆", AutomationId = $"FavoriteBio{metric}", Padding = 0, FontSize = 23 };
                favorite.SetDynamicResource(StyleProperty, "SecondaryButton");
                SemanticProperties.SetDescription(favorite, (pinned ? "Replace favorite " : "Favorite ") + Measurement.For(metric).Name);
                favorite.Clicked += async (_, _) => await ChooseAsync(metric, data.Pins);
                row.Add(favorite, 1);
                list.Add(row);
            }
            list.Add(new Button { Text = "+ Reading", AutomationId = "AllAddBiometric" });
            ((Button)list.Children[^1]).Clicked += async (_, _) => await OpenAsync(null);
        }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException)
        {
            await DisplayAlertAsync("Couldn’t load readings", "Reopen measurements to try again.", "Close");
        }
    }

    private async Task OpenAsync(BioMetric? metric)
    {
        if (busy) return;
        busy = true;
        try
        {
            await Navigation.PushAsync(metric is BioMetric kind ?
                new BiometricTrendPage(diary, day, kind) : new BiometricEditorPage(diary, day));
        }
        finally { busy = false; }
    }

    private async Task ChooseAsync(BioMetric metric, BioMetric[] pins)
    {
        if (busy) return;
        busy = true;
        try
        {
            bool pinned = pins.Contains(metric);
            var choices = Measurement.All.Where(m => pins.Contains(m.Metric) != pinned).ToArray();
            var name = Measurement.For(metric).Name;
            var selected = await DisplayActionSheetAsync(pinned ? $"Replace {name} with" : $"Choose a favorite to replace with {name}",
                "Cancel", null, choices.Select(m => m.Name).ToArray());
            if (choices.FirstOrDefault(m => m.Name == selected) is not { } other) return;
            var replacement = pins.ToArray();
            replacement[Array.IndexOf(pins, pinned ? metric : other.Metric)] = pinned ? other.Metric : metric;
            await Task.Run(() => diary.SaveBiometricFavorites(replacement));
            await RefreshAsync();
        }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException)
        {
            await DisplayAlertAsync("Couldn’t save favorites", "Please try again.", "Close");
        }
        finally { busy = false; }
    }
}
