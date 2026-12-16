namespace CalorieContext.Mobile;

public partial class CookingPage : ContentPage
{
    private readonly CookingSession session;
    private bool? initialWake;
    private bool moving;

    internal CookingPage(Recipe recipe)
    {
        InitializeComponent();
        session = new(recipe);
        RecipeName.Text = recipe.Name;
        YieldSummary.Text = $"Full batch · {recipe.Yield}";
        NotesHeading.IsVisible = Notes.IsVisible = recipe.Info.Notes.Length > 0;
        Notes.Text = recipe.Info.Notes;
        for (int i = 0; i < recipe.Ingredients.Count; i++)
        {
            int index = i;
            var item = recipe.Ingredients[index];
            var label = new Label { Text = $"{item.Portion}  ·  {item.Name}", VerticalOptions = LayoutOptions.Center };
            var check = new CheckBox { AutomationId = $"IngredientCheck{index}", MinimumHeightRequest = 48 };
            check.SetDynamicResource(CheckBox.ColorProperty, "Accent");
            SemanticProperties.SetDescription(check, label.Text);
            check.CheckedChanged += (_, e) =>
            {
                session.Checked[index] = e.Value;
                label.TextDecorations = e.Value ? TextDecorations.Strikethrough : TextDecorations.None;
                UpdateCount();
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => check.IsChecked = !check.IsChecked;
            label.GestureRecognizers.Add(tap);
            var row = new Grid { ColumnDefinitions = [new ColumnDefinition(48), new ColumnDefinition(GridLength.Star)] };
            row.Add(check);
            row.Add(label, 1);
            Checklist.Add(row);
        }
        UpdateCount();
        ShowStep();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        initialWake = DeviceDisplay.Current.KeepScreenOn;
        if (KeepAwake.IsToggled) DeviceDisplay.Current.KeepScreenOn = true;
    }

    protected override void OnDisappearing()
    {
        if (initialWake is bool prior) DeviceDisplay.Current.KeepScreenOn = prior;
        initialWake = null;
        base.OnDisappearing();
    }

    private void WakeChanged(object? sender, ToggledEventArgs e)
    {
        if (initialWake is bool prior) DeviceDisplay.Current.KeepScreenOn = prior || e.Value;
    }

    private void UpdateCount() =>
        IngredientCount.Text = $"Ingredients · {session.Checked.Count(c => c)} of {session.Checked.Length} ready";

    private void ShowStep()
    {
        int count = session.Steps.Length;
        StepCount.Text = count == 0 ? "Preparation" : $"Step {session.Index + 1} of {count}";
        StepProgress.IsVisible = count > 0;
        StepProgress.Progress = count == 0 ? 0 : (session.Index + 1d) / count;
        StepText.Text = count == 0 ? "Check off ingredients below. Add directions in Edit recipe, one step per line."
            : session.Steps[session.Index];
        Previous.IsEnabled = session.Index > 0;
        Next.Text = session.HasNext ? "Next step" : "Finish";
    }

    private async void StepClicked(object? sender, EventArgs e)
    {
        if (moving) return;
        moving = true;
        try
        {
            if (sender == Next && !session.HasNext) { await Navigation.PopAsync(); return; }
            session.Move(sender == Next ? 1 : -1);
            ShowStep();
            await StepsScroll.ScrollToAsync(0, 0, false);
            SemanticScreenReader.Default.Announce($"{StepCount.Text}. {StepText.Text}");
        }
        finally { moving = false; }
    }
}
