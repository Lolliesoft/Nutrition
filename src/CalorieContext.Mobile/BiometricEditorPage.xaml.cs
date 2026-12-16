using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class BiometricEditorPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly BiometricReading? original;
    private readonly Action<DateOnly>? saved;
    private static readonly Measurement[] Types = Measurement.All.Where(m => m.Metric != BioMetric.Weight).ToArray();
    private bool saving;

    internal BiometricEditorPage(DiaryStore diary, DateOnly day, BioMetric? metric = null,
        BiometricReading? original = null, string? unit = null, Action<DateOnly>? saved = null)
    {
        this.diary = diary;
        this.original = original;
        this.saved = saved;
        InitializeComponent();
        ProfileKeyboard.Attach(this, ReadingScroll);
        Title = original == null ? "Log biometric" : "Edit reading";
        When.Date = (original?.Day ?? day).ToDateTime(TimeOnly.MinValue);
        var now = DateTime.Now;
        At.Time = TimeSpan.FromMinutes(original?.Minute ?? now.Hour * 60 + now.Minute);
        Notes.MaxLength = BiometricReading.MaxNotes;
        Delete.IsVisible = original != null;
        Kind.ItemsSource = Types.Select(m => m.Name).ToArray();
        Kind.IsEnabled = original == null && metric == null;
        Kind.SelectedIndex = Array.FindIndex(Types, t => t.Metric == (original?.Metric ?? metric ?? BioMetric.Pressure));
        if ((original?.Unit ?? unit) is string selected && Unit.Items.Contains(selected)) Unit.SelectedItem = selected;
        if (original == null) return;
        Amount.Text = original.Value.ToString("0.##");
        Lower.Text = original.Diastolic?.ToString("0");
        Pulse.Text = original.Pulse?.ToString("0");
        Notes.Text = original.Note;
        if (original.Context.Length > 0) ReadingContext.SelectedItem = original.Context;
    }

    private void KindChanged(object? sender, EventArgs e)
    {
        if (Kind.SelectedIndex < 0) return;
        var type = Types[Kind.SelectedIndex];
        Error.IsVisible = false;
        Prompt.Text = type.Prompt;
        SemanticProperties.SetDescription(Amount, type.Prompt);
        Amount.Text = Lower.Text = Pulse.Text = "";
        PressureFields.IsVisible = type.Metric == BioMetric.Pressure;
        if (PressureFields.IsVisible) ProfileKeyboard.SetOrder(Amount, Lower, Pulse);
        else ProfileKeyboard.SetOrder(Amount);
        Unit.ItemsSource = type.Units;
        Unit.SelectedIndex = 0;
        Unit.IsEnabled = type.Units.Length > 1;
        ContextBox.IsVisible = type.Contexts.Length > 0;
        ContextLabel.Text = type.Metric switch
        {
            BioMetric.Pressure => "Position (optional)",
            BioMetric.Glucose => "Meal timing (optional)",
            _ => "Activity (optional)"
        };
        ReadingContext.ItemsSource = new[] { "Unspecified" }.Concat(type.Contexts).ToArray();
        ReadingContext.SelectedIndex = 0;
    }

    private void ShowError(string message)
    {
        Error.Text = message;
        Error.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving) return;
        if (When.Date is not DateTime date || At.Time is not TimeSpan time || Kind.SelectedIndex < 0 ||
            Unit.SelectedItem is not string unit || !BiometricReading.TryNumber(Amount.Text, out double value))
        {
            ShowError("Check the date, time, unit and numeric value. Use up to two decimal places.");
            return;
        }
        double? lower = null, pulse = null;
        if (PressureFields.IsVisible)
        {
            if (!BiometricReading.TryNumber(Lower.Text, out double second))
            {
                ShowError("Enter diastolic pressure.");
                return;
            }
            lower = second;
            if (!string.IsNullOrWhiteSpace(Pulse.Text))
            {
                if (!BiometricReading.TryNumber(Pulse.Text, out double beats))
                {
                    ShowError("Check the pulse or leave it blank.");
                    return;
                }
                pulse = beats;
            }
        }
        var reading = new BiometricReading(original?.Id ?? 0, Types[Kind.SelectedIndex].Metric, DateOnly.FromDateTime(date),
            (int)time.TotalMinutes, value, unit, lower, pulse, ReadingContext.SelectedIndex > 0 ?
                (string)ReadingContext.SelectedItem! : "", Notes.Text?.Trim() ?? "");
        if (reading.ValidationError() is string problem) ShowError(problem);
        else await WriteAsync(reading);
    }

    private async void DeleteClicked(object? sender, EventArgs e)
    {
        if (!saving && original != null && await DisplayAlertAsync("Delete reading?",
                $"{original.Day:D} · {original.Time}\n{original.Amount} {original.Unit}", "Delete", "Cancel"))
            await WriteAsync(null);
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private async void CancelClicked(object? sender, EventArgs e)
    {
        if (!saving) await Navigation.PopAsync();
    }

    private async Task WriteAsync(BiometricReading? reading)
    {
        saving = true;
        Save.IsEnabled = Delete.IsEnabled = false;
        try
        {
            if (!await Task.Run(() => diary.TrySaveBiometric(original, reading)))
            {
                ShowError("This reading changed. Reopen it to review the latest values.");
                return;
            }
            if (reading != null) saved?.Invoke(reading.Day);
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) await Navigation.PopAsync();
        }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException)
        {
            ShowError("Couldn’t save this change. Please try again.");
        }
        finally
        {
            Save.IsEnabled = Delete.IsEnabled = true;
            saving = false;
        }
    }
}
