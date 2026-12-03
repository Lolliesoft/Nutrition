using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NutritionDiary.Wpf;

internal sealed partial class MealPlannerWindow
{
    private const string DraftDragFormat = "NutritionDiary.Wpf.MealPlannerDrag";
    private (ListBox Source, object Item, Point Start)? dragCandidate;
    private bool draggingDraftItem;
    private (string Date, string? Meal)? draftDrop;
    private bool draftAreaHighlighted;
    private DataGridRow? highlightedDraftRow;

    private void Library_DragStart(object sender, MouseButtonEventArgs e)
    {
        dragCandidate = null;
        if (dateKey is null || sender is not ListBox source || e.OriginalSource is not DependencyObject hit ||
            ItemsControl.ContainerFromElement(source, hit) is not ListBoxItem { Content: Food or SavedMeal } row) return;

        dragCandidate = (source, row.Content, e.GetPosition(source));
    }

    private void Library_DragEnd(object sender, MouseButtonEventArgs e) => dragCandidate = null;

    private void Library_DragMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            dragCandidate = null;
            return;
        }
        if (draggingDraftItem || dateKey is null || dragCandidate is not { } drag || sender != drag.Source) return;

        Point position = e.GetPosition(drag.Source);
        if (Math.Abs(position.X - drag.Start.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(position.Y - drag.Start.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        dragCandidate = null;
        draggingDraftItem = true;
        (string Date, string? Meal)? target = null;
        try
        {
            // The dragged item stays in this window. The data format identifies the local gesture.
            if (DragDrop.DoDragDrop(drag.Source, new DataObject(DraftDragFormat, true), DragDropEffects.Copy) == DragDropEffects.Copy)
                target = draftDrop;
        }
        finally
        {
            draggingDraftItem = false;
            draftDrop = null;
            HighlightDraftDrop(false);
        }

        // Open the confirmation after Windows releases drag capture.
        if (target is not { } destination || dateKey != destination.Date) return;
        if (drag.Item is Food food) AddFoodToDraft(food, destination.Meal);
        else if (drag.Item is SavedMeal meal) AddSavedMealToDraft(meal, destination.Meal);
    }

    private bool CanDropOnDraft(DragEventArgs e) => draggingDraftItem && dateKey is not null &&
        (e.AllowedEffects & DragDropEffects.Copy) != 0 && e.Data.GetDataPresent(DraftDragFormat, autoConvert: false);

    private DataGridRow? DraftDropRow(DragEventArgs e) => e.OriginalSource is DependencyObject hit
        ? ItemsControl.ContainerFromElement(DraftGrid, hit) as DataGridRow
        : null;

    private void Draft_DragOver(object sender, DragEventArgs e)
    {
        bool accepted = CanDropOnDraft(e);
        HighlightDraftDrop(accepted, accepted ? DraftDropRow(e) : null);
        e.Effects = accepted ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Draft_DragLeave(object sender, DragEventArgs e) => HighlightDraftDrop(false);

    private void Draft_Drop(object sender, DragEventArgs e)
    {
        draftDrop = dateKey is string date && CanDropOnDraft(e)
            ? (date, (DraftDropRow(e)?.Item as DiaryEntry)?.Meal)
            : null;
        HighlightDraftDrop(false);
        e.Effects = draftDrop.HasValue ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void HighlightDraftDrop(bool active, DataGridRow? row = null)
    {
        if (draftAreaHighlighted != active)
        {
            draftAreaHighlighted = active;
            if (active) DraftDropArea.SetResourceReference(Border.BorderBrushProperty, "FocusBorder");
            else DraftDropArea.ClearValue(Border.BorderBrushProperty);
        }

        if (highlightedDraftRow == row) return;
        highlightedDraftRow?.ClearValue(DataGridRow.BackgroundProperty);
        highlightedDraftRow = row;
        row?.SetResourceReference(DataGridRow.BackgroundProperty, "DropHighlight");
    }
}
