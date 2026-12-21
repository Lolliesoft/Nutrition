using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class GroceryReplyPage : ContentPage
{
    private sealed class Choice(int index, GroceryDecision decision)
    {
        internal int Index => index;
        internal GroceryDecision Decision => decision;
        internal bool Selected { get; set; }
    }

    internal GroceryReplyPage(DiaryStore diary, GroceryReviewSnapshot preview)
    {
        Title = "Review Windows changes";
        var choices = preview.Rows.Select((d, i) => new Choice(i, d)).OrderByDescending(c => c.Decision.Conflict)
            .ThenByDescending(c => c.Decision.Available).ToArray();
        int conflicts = choices.Count(c => c.Decision.Conflict), eligible = choices.Count(c => c.Decision.Available);
        static string Conflicts(int count) => count == 1 ? "1 conflict" : $"{count} conflicts";
        var description = PlannerSheet.Note($"{preview.Week.DateRange} · {eligible} available · {Conflicts(conflicts)}\n" +
            "Select edits to accept. Unchecked items stay as they are. Prices also apply to future lists with the same name and unit.");
        var list = new CollectionView { ItemsSource = choices, SelectionMode = SelectionMode.None };
        var apply = new Button { AutomationId = "ApplyGroceryChanges" };
        apply.SetDynamicResource(StyleProperty, "ActionButton");
        void Count()
        {
            int n = choices.Count(c => c.Selected);
            apply.Text = n == 0 ? "Select changes to apply" : $"Apply selected · {n}";
            apply.IsEnabled = n > 0;
        }
        Count();
        list.ItemTemplate = new DataTemplate(() =>
        {
            var title = PlannerSheet.Heading("");
            var text = PlannerSheet.Note("");
            var message = new Label { FontSize = 14, FontAttributes = FontAttributes.Bold };
            var check = new CheckBox();
            var card = PlannerSheet.Panel(PlannerSheet.Pair(title, check, auto: true), text, message);
            card.Margin = new Thickness(0, 0, 0, 8);
            Choice? current = null;
            card.BindingContextChanged += (_, _) =>
            {
                current = null;
                if (card.BindingContext is not Choice item) return;
                var line = item.Decision;
                title.Text = line.Change.Before.Name;
                text.Text = line.Preview;
                message.Text = line.Description;
                message.SetDynamicResource(Label.TextColorProperty, "Accent");
                check.IsVisible = line.Available;
                check.IsChecked = item.Selected;
                SemanticProperties.SetDescription(check, $"Use Windows changes for {title.Text}, {line.Description}");
                current = item;
            };
            check.CheckedChanged += (_, e) =>
            {
                if (current == null) return;
                current.Selected = e.Value;
                Count();
            };
            return card;
        });
        var layout = new Grid { Padding = 14, RowSpacing = 10, RowDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)] };
        layout.Add(description);
        layout.Add(list, 0, 1);
        layout.Add(apply, 0, 2);
        Content = layout;
        apply.Clicked += async (_, _) =>
        {
            if (!apply.IsEnabled) return;
            var selected = choices.Where(c => c.Selected).ToArray();
            int overrides = selected.Count(c => c.Decision.Conflict);
            if (!await DisplayAlertAsync("Use Windows edits?", $"{selected.Length} selected · {Conflicts(overrides)}. Only the selected changes will be applied. Your meal plan and pantry stay unchanged.", "Apply", "Cancel")) return;
            apply.IsEnabled = list.IsEnabled = false;
            try
            {
                bool applied = await Task.Run(() => diary.ApplyGroceryChanges(preview, selected.Select(c => c.Index).ToArray()));
                await DisplayAlertAsync("Windows groceries", applied ? "Saved the selected changes." :
                    "Your groceries changed during review. Nothing was saved. Open the file again.", "OK");
                if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PopAsync();
            }
            catch (Exception ex) when (ex is SqliteException or InvalidDataException or IOException)
            {
                await DisplayAlertAsync("Windows groceries", "Couldn’t apply these changes. Review the list and try again.", "OK");
            }
            finally { list.IsEnabled = true; Count(); }
        };
    }
}
