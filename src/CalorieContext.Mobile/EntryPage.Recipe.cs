using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class EntryPage
{
    private async void ShowRecipe(Recipe item)
    {
        RecipeSummary.IsVisible = true;
        if (item.Info.Category.Length > 0) CatalogSource.Text = $"{item.Info.Category} · {item.Yield}";
        DisplayStar(item.Info.Favorite);
        IngredientsList.Text = string.Join("\n", item.Ingredients.Select(i => $"{i.Portion}  ·  {i.Name}"));
        DirectionsText.Text = item.Directions;
        DirectionsTitle.IsVisible = DirectionsText.IsVisible = item.Directions.Length > 0;
        RecipeNotes.Text = item.Info.Notes;
        NotesTitle.IsVisible = RecipeNotes.IsVisible = item.Info.Notes.Length > 0;
        try
        {
            if (await Task.Run(() => diary.ReadRecipePhoto(item.Id)) is { } photo)
            {
                RecipeCover.Source = AndroidFoodPhoto.Source(photo.Jpeg);
                CoverFrame.IsVisible = true;
            }
        }
        catch (Exception e) when (e is SqliteException or InvalidDataException)
        {
            // The photo is optional. Keep all recipe and diary actions available.
            CoverFrame.IsVisible = false;
        }
    }

    private void DisplayStar(bool favorite)
    {
        RecipeStar.Text = favorite ? "★" : "☆";
        SemanticProperties.SetDescription(RecipeStar, favorite ? "Remove from favorites" : "Add to favorites");
    }

    private async void RecipeStarClicked(object? sender, EventArgs args)
    {
        if (saving || recipe is not { } item) return;
        saving = true;
        try
        {
            bool favorite = !item.Info.Favorite;
            await Task.Run(() => diary.SetRecipeFavorite(item.Id, favorite));
            recipe = item with { Info = item.Info with { Favorite = favorite } };
            DisplayStar(favorite);
        }
        catch (Exception e) when (e is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Favorite", "Couldn’t update this recipe. Reopen the library and try again.", "OK");
        }
        finally { saving = false; }
    }

    private void IngredientsClicked(object? sender, EventArgs e)
    {
        RecipeContent.IsVisible = !RecipeContent.IsVisible;
        ShowIngredients.Text = RecipeContent.IsVisible ? "Ingredients ▴" : "Ingredients ▾";
    }

    private async void CookingClicked(object? sender, EventArgs e)
    {
        if (saving || recipe is null) return;
        saving = true;
        try { await Navigation.PushAsync(new CookingPage(recipe)); }
        finally { saving = false; }
    }
}
