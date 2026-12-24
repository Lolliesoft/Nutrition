using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class BarcodePage
{
    private async void MultipleClicked(object? sender, EventArgs e)
    {
        if (selecting || opening || discarding) return;
        if (DestinationFeature is { } feature && !await PremiumAccess.RequireAsync(this, feature)) return;
        if (fromBuilder)
        {
            StopContinuous();
            if (Navigation.NavigationStack.Count > 1 && Navigation.NavigationStack[^2] is FoodSearchPage picker)
                Navigation.RemovePage(picker);
            await Navigation.PopAsync();
            return;
        }
        if (scans == null)
        {
            if (pending != null) { ResumeClicked(sender, e); return; }
            scans = new(day, meal, destination);
            RefreshScans();
        }
        else if (scans.Items.Count == 0)
        {
            StopContinuous();
            scans = null;
            RefreshScans();
        }
        else
        {
            await OpenAsync(() => new ScanMealPage(diary, catalog, scans));
        }
    }

    private void RefreshScans()
    {
        if (ingredientPage != null || pantry) return;
        int count = scans?.Items.Count ?? 0;
        DateOnly date = scans?.Day ?? day;
        string? selected = scans?.Meal ?? meal;
        DiaryContext.Text = (destination == EntryDestination.Draft ? "Draft · " : "")
            + (selected == null ? $"{date:D}" : $"{selected} · {date:ddd, MMM d, yyyy}");
        Multiple.IsVisible = pending == null;
        Multiple.Text = scans == null ? "Scan several" : count == 0 ? (fromBuilder ? "Back to meal" : "Single scan") : $"Review ({count})";
        ScanStatus.IsVisible = scans != null;
        PauseScans.IsVisible = count > 0 && !fromBuilder;
        ScanSummary.Text = count == 0 ? "Scan or enter each barcode, then review the meal."
            : $"{Nutrition.FormatCalories(Nutrition.Total(scans!.Entries()).Calories)} · Saved to scan list";
        PendingCard.IsVisible = pending != null;
        if (pending != null)
            PendingText.Text = $"{pending.Day:ddd, MMM d, yyyy} · {pending.Meal}\n" +
                $"{pending.Items.Count} {(pending.Items.Count == 1 ? "food" : "foods")} · " +
                (destination == EntryDestination.Diary ? "Not logged yet" : "Not added to draft");
        if (lastUndo != null)
            UndoButton.Text = $"Undo last batch · {lastUndo.Meal} · {lastUndo.Day:MMM d} ({lastUndo.Count})";
        ShowResults();
    }

    private void PauseClicked(object? sender, EventArgs e)
    {
        if (scans is not { Items.Count: > 0 } || selecting || opening) return;
        StopContinuous();
        BarcodeInput.Text = "";
        pending = scans;
        scans = null;
        RefreshScans();
        _ = Body.ScrollToAsync(0, 0, false);
    }

    private void ResumeClicked(object? sender, EventArgs e)
    {
        if (pending == null || discarding || opening || selecting) return;
        BarcodeInput.Text = "";
        scans = pending;
        pending = null;
        RefreshScans();
    }

    private async void DiscardClicked(object? sender, EventArgs e)
    {
        if (discarding || pending == null) return;
        discarding = true;
        try
        {
            if (!await DisplayAlertAsync("Discard the scan list?", "This removes the unfinished portions from this phone.", "Discard", "Keep")) return;
            diary.UpdateScans(pending, []);
            pending = null;
            RefreshScans();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            ShowStatus("Couldn’t discard the list. Reopen Barcode lookup.");
        }
        finally { discarding = false; }
    }

    private void ForgetClicked(object? sender, EventArgs e)
    {
        if (resolvedBarcode is not string code || lookup != null) return;
        try
        {
            diary.ForgetScans(code);
            defaults = [];
            ShowResults();
            ShowStatus("Forgot the label and portions. Your saved foods are unchanged.");
        }
        catch (SqliteException) { ShowStatus("Couldn’t forget this selection. Try again."); }
    }

    private async void UndoClicked(object? sender, EventArgs e)
    {
        if (lastUndo is not { } undo || opening) return;
        opening = true;
        try
        {
            var where = destination == EntryDestination.Diary ? "diary" : "meal plan draft";
            if (!await DisplayAlertAsync("Undo last scanned meal?",
                $"Remove {undo.Count} scanned {(undo.Count == 1 ? "food" : "foods")} from your {where}?\n{undo.Meal} · {undo.Day:D}",
                "Undo", "Keep")) return;
            bool removed = await Task.Run(() => diary.TryUndoScans(undo));
            lastUndo = null;
            RefreshScans();
            ShowStatus(removed ? "Removed the last scanned batch." : "This meal changed. Nothing was removed.");
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            ShowStatus("Couldn’t undo the scanned meal. Try again.");
        }
        finally { opening = false; }
    }

    // Only create a camera after permission. Keep the same preview mounted between
    // quick adds. Pause decoding on a hit until the user accepts or skips it.
    private void StartContinuous()
    {
        if (DestinationFeature is { } feature && !PremiumAccess.Allows(feature))
        {
            StopContinuous();
            return;
        }
        CameraButton.Text = "Stop camera";
        NumberPanel.IsVisible = false;
        CameraHost.IsVisible = ContinuousControls.IsVisible = true;
        if (CameraHost.Content is not BarcodeFrame frame)
        {
            frame = new BarcodeFrame();
            frame.Detected += ContinuousDetected;
            CameraHost.Content = frame;
        }
        bool paused = resolvedBarcode != null;
        CameraHost.HeightRequest = paused ? 118 : 204;
        NextCode.IsVisible = paused || lastCode != null;
        NextCode.Text = paused ? "Skip" : "Scan again";
        CameraHint.Text = paused ? "Check the label or skip this code."
            : lastCode == null ? "Line up the package barcode." : "Ready for a different barcode.";
        if (!paused) frame.Start(lastCode);
    }

    private async void ContinuousDetected(string code)
    {
        if (!continuous || !IsTopPage || resolvedBarcode != null) return;
        lastCode = code;
        CameraHost.HeightRequest = 118;
        CameraHint.Text = "Checking this barcode…";
        NextCode.Text = "Skip";
        NextCode.IsVisible = true;
        await UseScanAsync(code);
    }

    private void NextCodeClicked(object? sender, EventArgs e)
    {
        if (selecting || !continuous) return;
        if (resolvedBarcode == null) lastCode = null;
        BarcodeInput.Text = "";
        StartContinuous();
    }

    private void DetachCamera()
    {
        if (CameraHost.Content is not BarcodeFrame frame) return;
        frame.Detected -= ContinuousDetected;
        frame.Close();
        CameraHost.Content = null;
    }

    private void StopContinuous()
    {
        continuous = false;
        lastCode = null;
        DetachCamera();
        CameraButton.Text = "Scan with camera";
        NumberPanel.IsVisible = true;
        CameraHost.IsVisible = ContinuousControls.IsVisible = false;
    }
}
