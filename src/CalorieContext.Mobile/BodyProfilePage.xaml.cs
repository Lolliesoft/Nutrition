using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class BodyProfilePage : ContentPage
{
    private readonly DiaryStore diary;
    private bool saving;

    internal BodyProfilePage(DiaryStore diary, BodyProfileStatus original)
    {
        this.diary = diary;
        InitializeComponent();
        ProfileKeyboard.Attach(this, BodyScroll);
        Form.Load(original);
        Form.Edited += (_, _) => Status.IsVisible = false;
        Form.ValidationFailed += (_, message) => ShowError(message);
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving) return;
        if (!Form.TryRead(out var edit, out var errorText))
        {
            ShowError(errorText);
            return;
        }
        saving = true;
        Status.IsVisible = false;
        SaveButton.IsEnabled = Form.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        try
        {
            var review = await Task.Run(() => diary.SaveBodyProfile(edit.Original, edit.Settings, edit.FirstWeight));
            await DailyTargetsPage.OfferAsync(this, diary, review);
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PopAsync();
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            ShowError(error.Message);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError("Body measurements could not be saved. Try again.");
        }
        finally
        {
            saving = false;
            SaveButton.IsEnabled = Form.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
        }
    }

    private void ShowError(string text)
    {
        Status.Text = text;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);
    }
}
