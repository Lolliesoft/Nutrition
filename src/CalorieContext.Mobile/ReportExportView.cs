using Android.Content;

namespace CalorieContext.Mobile;

// An in-page chooser keeps the live data bound to the visible review and
// makes inclusion of connected measurements an explicit, per-export choice.
internal sealed class ReportExportView : ContentView
{
    private readonly Dictionary<RecapSections, Switch> choices = [];
    private readonly Label status = new() { FontSize = 14, IsVisible = false };
    private readonly Button save = new() { Text = "Save PDF", AutomationId = "ConfirmReportPdf" };
    private readonly Button show = new() { Text = "Save PDF…", AutomationId = "SaveReviewPdf" };
    private readonly VerticalStackLayout options = new() { Spacing = 4 };
    private readonly ScrollView scroll;
    private readonly Border panel;
    internal bool Saving { get; private set; }
    internal Func<RecapSections, ReviewDocument>? Create { get; set; }
    internal string Filename { get; set; } = "";
    private ScrollView? review;

    internal void Attach(ScrollView owner)
    {
        review = owner;
        if (Parent is Grid grid)
            grid.SizeChanged += (_, _) => scroll.MaximumHeightRequest = Math.Clamp(grid.Height - 184, 80, 380);
    }

    public ReportExportView()
    {
        var heading = new Label { Text = "Include in PDF", FontSize = 20, FontAttributes = FontAttributes.Bold };
        var cancel = new Button { Text = "Cancel", Padding = 0, BackgroundColor = Colors.Transparent };
        cancel.SetDynamicResource(Button.TextColorProperty, "Accent");
        var top = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        heading.VerticalOptions = LayoutOptions.Center;
        top.Add(heading);
        top.Add(cancel, 1);
        options.Add(top);
        AddOption(RecapSections.Nutrition, "Food and nutrition", true);
        AddOption(RecapSections.Water, "Water", true);
        AddOption(RecapSections.Targets, "Daily targets & calorie budget");
        options.Add(new Label { Text = "Includes calorie totals and macro targets. Select Water to include water targets.", FontSize = 13 });
        AddOption(RecapSections.Workouts, "Saved workouts");
        AddOption(RecapSections.Weight, "Weight and target");
        AddOption(RecapSections.Health, "Health logs");
        AddOption(RecapSections.Connected, "Health Connect and sources");
        options.Add(new Label { Text = "Anyone with the file can read the sections you include.", FontSize = 13 });
        scroll = new ScrollView { Content = options, MaximumHeightRequest = 360 };
        panel = new Border { Content = scroll, IsVisible = false };
        panel.SetDynamicResource(StyleProperty, "ReviewCard");
        show.Clicked += (_, _) => { status.IsVisible = false; Toggle(true); };
        cancel.Clicked += (_, _) => Close();
        save.IsVisible = false;
        save.Clicked += SaveClicked;
        Content = new VerticalStackLayout { Spacing = 6, Children = { panel, status, show, save } };
        SetAvailable(RecapSections.Connected, false);
    }

    private void AddOption(RecapSections section, string text, bool enabled = false)
    {
        var line = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        line.Add(new Label { Text = text, VerticalOptions = LayoutOptions.Center });
        var toggle = new Switch { IsToggled = enabled, AutomationId = "Pdf" + section };
        toggle.SetDynamicResource(Switch.OnColorProperty, "WaterAccent");
        SemanticProperties.SetDescription(toggle, "Include " + text);
        choices[section] = toggle;
        line.Add(toggle, 1);
        options.Add(line);
    }

    internal void SetAvailable(RecapSections section, bool available)
    {
        var toggle = choices[section];
        if (!available) toggle.IsToggled = false;
        ((Grid)toggle.Parent!).IsVisible = available;
    }

    private void Toggle(bool editing)
    {
        panel.IsVisible = save.IsVisible = editing;
        show.IsVisible = !editing;
        if (review != null)
        {
            review.IsEnabled = !editing;
            review.Opacity = editing ? .48 : 1;
        }
    }

    internal bool Close()
    {
        if (Saving) return true;
        if (!panel.IsVisible) return false;
        status.IsVisible = false;
        Toggle(false);
        return true;
    }

    private async void SaveClicked(object? sender, EventArgs args)
    {
        if (Saving || Platform.CurrentActivity is not MainActivity activity || Create == null) return;
        var sections = choices.Where(pair => pair.Value.IsToggled).Aggregate((RecapSections)0, (all, pair) => all | pair.Key);
        if (sections == 0) { Notice("Choose at least one section."); return; }
        var owner = Window?.Page is NavigationPage nav ? nav.CurrentPage : null;
        if (owner == null || !await PremiumAccess.RequireAsync(owner, PremiumFeature.Progress)) return;
        Saving = true;
        options.IsEnabled = save.IsEnabled = false;
        if (owner != null) NavigationPage.SetHasBackButton(owner, false);
        status.IsVisible = false;
        try
        {
            var document = Create(sections);
            if (await AndroidFileDocument.SavePdfAsync(activity, Filename, stream => WeeklyReportPdf.Write(document, stream),
                PremiumFeature.Progress))
            {
                Toggle(false);
                Notice("PDF saved.");
            }
        }
        catch (InvalidOperationException ex) { Notice(ex.Message); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ActivityNotFoundException
            or Java.IO.IOException or Java.Lang.RuntimeException)
        {
            Notice("Couldn’t save the PDF. Try another location.");
        }
        finally
        {
            if (owner != null) NavigationPage.SetHasBackButton(owner, true);
            Saving = false;
            options.IsEnabled = save.IsEnabled = true;
            foreach (var option in choices)
                if (option.Key is not (RecapSections.Nutrition or RecapSections.Water)) option.Value.IsToggled = false;
        }
    }

    private void Notice(string message)
    {
        status.Text = message;
        status.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
