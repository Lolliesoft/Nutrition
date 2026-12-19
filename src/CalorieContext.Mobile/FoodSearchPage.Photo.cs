namespace CalorieContext.Mobile;

public partial class FoodSearchPage
{
    private bool settingPhotoQuery;

    private async void PhotoSearchClicked(object? sender, EventArgs e)
    {
        if (opening || !initialized || !CanLogHere) return;
        const string take = "Take photo", pick = "Choose photo", type = "Type a name";
        opening = true;
        SearchBox.Unfocus();
        try
        {
            var source = await DisplayActionSheetAsync("Center one dish in the photo. Processed on this phone.",
                "Cancel", null, take, pick);
            if (source is not (take or pick)) return;
            PhotoBusy.IsVisible = true;
            var suggestions = await AndroidDishSearch.FindAsync(source == take);
            if (suggestions == null || !Here()) return;
            PhotoBusy.IsVisible = false;
            var choice = suggestions.Length == 0
                ? await DisplayActionSheetAsync("No clear match. Try a closer photo of one dish or type its name.",
                    "Cancel", null, type)
                : await DisplayActionSheetAsync("Possible matches · Choose a name to search offline",
                    "Cancel", null, [.. suggestions, type]);
            if (!Here()) return;
            if (choice == type)
            {
                await SetPhotoQueryAsync("");
                SearchBox.Focus();
            }
            else if (suggestions.Contains(choice))
                await SetPhotoQueryAsync(choice);
        }
        catch (OperationCanceledException) { }
        catch (PermissionException)
        {
            if (Here()) await DisplayAlertAsync("Camera access", "Allow camera access or use Choose photo.", "OK");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or Java.Lang.Exception or Java.Lang.LinkageError or Java.Lang.OutOfMemoryError or NotSupportedException
            or InvalidOperationException)
        {
            if (Here()) await DisplayAlertAsync("Photo search unavailable",
                "Try a different photo or search by typing the food name.", "OK");
        }
        finally
        {
            PhotoBusy.IsVisible = false;
            opening = false;
        }

        bool Here() => Navigation.NavigationStack.LastOrDefault() == this;
    }

    // Search all local sources once, without replacing the user's preferred source.
    // From here the usual food selection, portion and diary checks apply.
    private async Task SetPhotoQueryAsync(string term)
    {
        settingPhotoQuery = true;
        try
        {
            SetScope(FoodScope.All);
            FoodSourcePicker.SelectedIndex = 0;
            SearchBox.Text = term;
            Results.ItemsSource = null;
        }
        finally { settingPhotoQuery = false; }
        await RefreshResultsAsync();
    }
}
