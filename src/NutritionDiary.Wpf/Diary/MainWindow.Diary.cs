using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace NutritionDiary.Wpf;

internal enum DiaryRowKind { Meal, Food, Total, ExerciseGroup, Exercise }

internal sealed record DiaryGridRow(
    DiaryRowKind Kind, string Label, string Detail, string[] Values,
    DiaryMealSection? Section = null, DiaryEntry? Entry = null, Exercise? Exercise = null)
{
    public bool AcceptsExercise => Kind is DiaryRowKind.ExerciseGroup or DiaryRowKind.Exercise;
    public string? FibreCoverage { get; init; }
    public string FibreToolTip => FibreCoverage ?? Values[DiaryNutrient.FibreIndex];
}

public partial class MainWindow
{
    static readonly (SnackLayout Mode, string Label)[] SnackChoices =
    [
        (SnackLayout.Together, "Display all snacks together"),
        (SnackLayout.BetweenMeals, "Group snacks between meals"),
        (SnackLayout.AfterMeals, "Group snacks after meals")
    ];

    static readonly string[] EmptyDiaryValues = new string[DiaryNutrient.All.Count];
    static readonly string[] UnknownDiaryValues = DiaryNutrient.All.Select(_ => DiaryNutrient.Format(null)).ToArray();
    DiaryLayout diaryLayout = DiaryLayout.Default;
    IReadOnlyList<Exercise> diaryExercises = [];
    readonly Dictionary<DataGridColumn, DiaryNutrient> diaryNutrientColumns = [];
    DataGridRow? highlightedDropTarget;

    void ApplyDiaryColumns()
    {
        if (DiaryGrid.ColumnHeaderStyle == null)
        {
            var headerStyle = new Style(typeof(DataGridColumnHeader));
            headerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 2, 6, 2)));
            DiaryGrid.ColumnHeaderStyle = headerStyle;
        }

        DiaryFoodColumn.MinWidth = DiaryLayout.MinimumFoodWidth;
        DiaryFoodColumn.MaxWidth = DiaryLayout.MaximumFoodWidth;
        DiaryFoodColumn.Width = GetWidth(diaryLayout.FoodWidth, 3.7);
        foreach (var column in diaryNutrientColumns.Keys) DiaryGrid.Columns.Remove(column);
        diaryNutrientColumns.Clear();

        var numberStyle = new Style(typeof(TextBlock));
        numberStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
        numberStyle.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        numberStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(6, 0, 6, 0)));
        numberStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        numberStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding("Text") { RelativeSource = RelativeSource.Self }));
        var fibreStyle = new Style(typeof(TextBlock), numberStyle);
        fibreStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(nameof(DiaryGridRow.FibreToolTip))));
        fibreStyle.Setters.Add(new Setter(AutomationProperties.HelpTextProperty,
            new Binding(nameof(DiaryGridRow.FibreCoverage)) { TargetNullValue = "" }));

        foreach (var preference in diaryLayout.Columns.Where(column => column.Visible))
        {
            var nutrient = preference.Nutrient;
            var heading = new TextBlock
            {
                Text = nutrient.ShortName + (nutrient.Unit.Length == 0 ? "" : $"\n({nutrient.Unit})"),
                FontSize = 11, ToolTip = nutrient.Label, TextTrimming = TextTrimming.CharacterEllipsis
            };
            AutomationProperties.SetName(heading, nutrient.Label);
            var column = new DataGridTextColumn
            {
                Header = heading, Binding = new Binding($"Values[{nutrient.Index}]"),
                ElementStyle = nutrient.Index == DiaryNutrient.FibreIndex ? fibreStyle : numberStyle,
                MinWidth = nutrient.MinimumWidth, MaxWidth = DiaryLayout.MaximumNutrientWidth,
                Width = GetWidth(preference.Width, nutrient.MinimumWidth / 60d)
            };
            diaryNutrientColumns.Add(column, nutrient);
            DiaryGrid.Columns.Add(column);
        }

        static DataGridLength GetWidth(double? width, double weight) =>
            width is double pixels ? new(pixels) : new(weight, DataGridLengthUnitType.Star);
    }

    void RefreshDiaryRows(bool keepSelection = false)
    {
        var previousEntry = keepSelection ? selectedEntry?.Id : null;
        var previousExercise = keepSelection ? selectedExercise?.Id : null;
        var rows = new List<DiaryGridRow>();
        foreach (var section in DiaryMeals.Group(entries, diaryLayout.Snacks))
        {
            var fibre = section.Fibre;
            var total = section.Total;
            rows.Add(new(DiaryRowKind.Meal, section.Name,
                section.Entries.Count == 0 ? "Drag a food here" : "",
                total is null ? EmptyDiaryValues : DisplayValues(total, fibre), section)
            { FibreCoverage = fibre.CoverageNote });

            foreach (var entry in section.Entries)
            {
                var detail = $"{F(entry.Quantity)} × {entry.Serving}";
                if (section.Combined) detail += $"  ·  {entry.Meal}";
                rows.Add(new(DiaryRowKind.Food, entry.Name, detail, DisplayValues(entry.Nutrition), section, entry));
            }
        }

        var dayFibre = DiaryFibreTotal.From(entries);
        string dayDetail = dayFibre.CoverageNote is string note && diaryLayout.Columns.Any(column => column.Key == "fiber" && column.Visible)
            ? $"* {note}" : "";
        rows.Add(new(DiaryRowKind.Total, "Daily total", dayDetail, DisplayValues(
            entries.Count == 0 ? null : Nutrients.Sum(entries.Select(entry => entry.Nutrition)), dayFibre))
        { FibreCoverage = dayFibre.CoverageNote });
        rows.Add(new(DiaryRowKind.ExerciseGroup, "Exercises",
            diaryExercises.Count == 0 ? "Drag an exercise here" :
            $"{F(diaryExercises.Sum(exercise => exercise.Minutes))} min  ·  {F(Exercise.TotalLoggedCalories(diaryExercises))} Calories logged",
            EmptyDiaryValues));
        foreach (var exercise in diaryExercises)
            rows.Add(new(DiaryRowKind.Exercise, exercise.Name,
                $"{F(exercise.Minutes)} min  ·  {F(exercise.LoggedCalories)} Cal  ·  {exercise.SourceLabel}",
                EmptyDiaryValues, Exercise: exercise));

        DiaryGrid.ItemsSource = rows;
        DiaryGrid.SelectedItem = rows.FirstOrDefault(row =>
            (previousEntry.HasValue && row.Entry?.Id == previousEntry) ||
            (previousExercise.HasValue && row.Exercise?.Id == previousExercise));

        static string[] DisplayValues(Nutrients? nutrients, DiaryFibreTotal? fibre = null)
        {
            if (nutrients is null) return UnknownDiaryValues;
            var values = nutrients.DiaryValues().Select(DiaryNutrient.Format).ToArray();
            if (fibre is { } total) values[DiaryNutrient.FibreIndex] = total.Display;
            return values;
        }
    }

    void DiarySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var row = DiaryGrid.SelectedItem as DiaryGridRow;
        selectedEntry = row?.Entry;
        selectedExercise = row?.Exercise;
    }

    void DiaryDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject) is
            { DataContext: DiaryGridRow { Entry: not null } or DiaryGridRow { Exercise: not null } })
            RibbonEdit_Click(sender, e);
    }

    void DiaryLayout_Click(object sender, RoutedEventArgs e)
    {
        if (ready) OpenDiaryLayoutMenu(DiaryLayoutButton, PlacementMode.Bottom);
    }

    void ViewMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (ready && e.Source == sender) PopulateDiaryLayoutMenu(DiaryLayoutMenu.Items);
    }

    void OpenDiaryLayoutMenu(FrameworkElement target, PlacementMode placement, DataGridColumn? column = null)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = placement };
        PopulateDiaryLayoutMenu(menu.Items, column);
        menu.IsOpen = true;
    }

    void PopulateDiaryLayoutMenu(ItemCollection items, DataGridColumn? column = null)
    {
        items.Clear();
        Add("Customize columns…", () =>
        {
            var dialog = new DiaryColumnsDialog(this, diaryLayout.Columns);
            if (dialog.ShowDialog() == true)
                ChangeDiaryLayout(diaryLayout with { Columns = dialog.Columns }, rebuildColumns: true);
        });

        if (column != null && diaryNutrientColumns.TryGetValue(column, out var nutrient))
        {
            Add($"Hide {nutrient.Name}", () => ChangeDiaryLayout(diaryLayout with
            {
                Columns = diaryLayout.Columns.Select(option => option.Key == nutrient.Key
                    ? option with { Visible = false } : option).ToArray()
            }, rebuildColumns: true));

            var hidden = diaryLayout.Columns.Where(option => !option.Visible).ToArray();
            if (hidden.Length > 0)
            {
                var replace = new MenuItem { Header = $"Replace {nutrient.Name} with" };
                foreach (var option in hidden)
                    Add(option.Nutrient.Label, () => ReplaceDiaryColumn(nutrient.Key, option.Key), replace.Items);
                items.Add(replace);
            }
        }

        Add("Fit columns to pane", () => ChangeDiaryLayout(diaryLayout.FitColumns(), rebuildColumns: true));
        Add("Restore default columns", () => ChangeDiaryLayout(
            DiaryLayout.Default with { Snacks = diaryLayout.Snacks }, rebuildColumns: true));
        items.Add(new Separator());
        foreach (var (mode, label) in SnackChoices)
        {
            var item = Add(label, () => ChangeDiaryLayout(diaryLayout with { Snacks = mode }));
            item.IsCheckable = true;
            item.IsChecked = diaryLayout.Snacks == mode;
        }
        items.Add(new Separator());
        var print = Add("Print diary…", () => PrintDiary_Click(this, new RoutedEventArgs()));
        print.InputGestureText = "Ctrl+P";
        MenuItem Add(string label, Action action, ItemCollection? submenu = null)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => Run(action);
            (submenu ?? items).Add(item);
            return item;
        }
    }

    void ReplaceDiaryColumn(string currentKey, string replacementKey)
    {
        var columns = diaryLayout.Columns.ToList();
        int current = columns.FindIndex(column => column.Key == currentKey);
        int replacement = columns.FindIndex(column => column.Key == replacementKey);
        (columns[current], columns[replacement]) = (columns[replacement] with { Visible = true }, columns[current] with { Visible = false });
        ChangeDiaryLayout(diaryLayout with { Columns = columns }, rebuildColumns: true);
    }

    void ChangeDiaryLayout(DiaryLayout layout, bool rebuildColumns = false)
    {
        layout.Save(S.LocalPath);
        bool regroup = diaryLayout.Snacks != layout.Snacks;
        diaryLayout = layout;
        if (rebuildColumns) ApplyDiaryColumns();
        if (regroup) RefreshDiaryRows(keepSelection: true);
    }

    void Diary_ColumnReordered(object? sender, DataGridColumnEventArgs e)
    {
        if (!ready) return;
        var byKey = diaryLayout.Columns.ToDictionary(column => column.Key);
        var visible = DiaryGrid.Columns.Where(diaryNutrientColumns.ContainsKey).OrderBy(column => column.DisplayIndex)
            .Select(column => byKey[diaryNutrientColumns[column].Key]).ToArray();
        int index = 0;
        var columns = diaryLayout.Columns.Select(column => column.Visible ? visible[index++] : column).ToArray();
        Run(() => ChangeDiaryLayout(diaryLayout with { Columns = columns }));
    }

    void Diary_ResizeCompleted(object sender, DragCompletedEventArgs e)
    {
        if (!e.Canceled) SaveDiaryWidthAfterLayout(e.OriginalSource);
    }

    void Diary_ResizeDoubleClick(object sender, MouseButtonEventArgs e) => SaveDiaryWidthAfterLayout(e.OriginalSource);

    void SaveDiaryWidthAfterLayout(object? source)
    {
        if (!ready || source is not Thumb { Name: "PART_LeftHeaderGripper" or "PART_RightHeaderGripper" } grip
            || FindAncestor<DataGridColumnHeader>(grip)?.Column is not { } adjacent)
            return;
        var column = grip.Name == "PART_RightHeaderGripper" ? adjacent :
            DiaryGrid.Columns.FirstOrDefault(item => item.DisplayIndex == adjacent.DisplayIndex - 1);
        if (column is not { CanUserResize: true }) return;

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => Run(() =>
        {
            if (!ready || !DiaryGrid.Columns.Contains(column)) return;
            var width = new DataGridLength(Math.Clamp(column.ActualWidth, column.MinWidth, column.MaxWidth));
            var layout = column == DiaryFoodColumn ? diaryLayout with { FoodWidth = width.Value } :
                diaryLayout with
                {
                    Columns = diaryLayout.Columns.Select(preference => preference.Key == diaryNutrientColumns[column].Key
                        ? preference with { Width = width.Value } : preference).ToArray()
                };
            ChangeDiaryLayout(layout);
            column.Width = width;
        })));
    }

    ScrollViewer? DiaryScrollViewer() => DiaryGrid.Template?.FindName("DG_ScrollViewer", DiaryGrid) as ScrollViewer;

    // Continue scrolling while the pointer stays at a viewport edge during a drag.
    void DragScrollTick(object? sender, EventArgs e)
    {
        if (!dragging || !DiaryGrid.IsVisible || DiaryScrollViewer() is not { } scroll || !GetCursorPos(out var cursor)) return;
        var position = scroll.PointFromScreen(new Point(cursor.X, cursor.Y));
        double top = DiaryGrid.ColumnHeaderHeight;
        double bottom = top + scroll.ViewportHeight;
        if (position.X < 0 || position.X >= scroll.ViewportWidth || position.Y < top || position.Y >= bottom)
        {
            HighlightDropTarget(null);
            return;
        }
        double edge = Math.Min(44, scroll.ViewportHeight / 3);
        if (edge > 0)
        {
            double delta = position.Y < top + edge ? -18 * (1 - (position.Y - top) / edge) :
                position.Y > bottom - edge ? 18 * (1 - (bottom - position.Y) / edge) : 0;
            if (delta != 0) scroll.ScrollToVerticalOffset(Math.Clamp(scroll.VerticalOffset + delta, 0, scroll.ScrollableHeight));
        }
        var row = FindAncestor<DataGridRow>(scroll.InputHitTest(position) as DependencyObject);
        HighlightDropTarget(AcceptsDrop(row, draggingExercise) ? row : null);
    }

    void HighlightDropTarget(DataGridRow? target)
    {
        if (highlightedDropTarget == target) return;
        highlightedDropTarget?.ClearValue(BackgroundProperty);
        highlightedDropTarget = target;
        target?.SetResourceReference(BackgroundProperty, "DropHighlight");
    }

    static bool AcceptsDrop(DataGridRow? target, bool exercise) => target?.DataContext is DiaryGridRow row &&
        (exercise ? row.AcceptsExercise : row.Section != null);

    DataGridRow? DiaryDropTarget(DragEventArgs e)
    {
        if (!ready || !e.AllowedEffects.HasFlag(DragDropEffects.Copy)) return null;
        var row = FindAncestor<DataGridRow>(DiaryGrid.InputHitTest(e.GetPosition(DiaryGrid)) as DependencyObject);
        bool exercise = e.Data.GetDataPresent(ActivityDragFormat);
        return (exercise || e.Data.GetDataPresent(FoodDragFormat) || e.Data.GetDataPresent(SavedMealDragFormat)) &&
            AcceptsDrop(row, exercise) ? row : null;
    }

    void Diary_DragOver(object sender, DragEventArgs e)
    {
        var row = DiaryDropTarget(e);
        HighlightDropTarget(row);
        e.Effects = row == null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    void Diary_DragLeave(object sender, DragEventArgs e) => HighlightDropTarget(null);

    void Diary_Drop(object sender, DragEventArgs e)
    {
        var target = DiaryDropTarget(e);
        StopDragScroll();
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (target?.DataContext is not DiaryGridRow row) return;

        Run(() =>
        {
            if (row.Section is not null && e.Data.GetData(SavedMealDragFormat) is SavedMeal mealToReuse)
            {
                if (AddSavedMealToDiary(mealToReuse, row)) e.Effects = DragDropEffects.Copy;
            }
            else if (row.Section is { } section && e.Data.GetData(FoodDragFormat) is Food food)
            {
                var servings = S.Servings(food);
                if (servings.Count == 0) throw new ArgumentException("No serving options for this food.");
                var serving = selectedFood == food ? ServingBox.SelectedItem as Serving : null;
                var quantity = double.TryParse(QuantityBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var q) &&
                    double.IsFinite(q) && q > 0 ? q : 1;
                var date = DateKey;
                var preferred = row.Entry?.Meal ?? Combo(MealBox);
                var meal = section.Combined && section.Meals.Contains(preferred) ? preferred : section.Name;
                var dialog = new FoodDropDialog(this, food, meal, servings, serving, quantity, FoodHealthFor(date, food),
                    section.Combined ? section.Meals : null, RecallsFor(food));
                if (dialog.ShowDialog() != true) return;
                SaveFoodEntry(date, dialog.SelectedMeal, food, dialog.SelectedServing, dialog.Quantity, dialog.ReferenceNutrition);
                e.Effects = DragDropEffects.Copy;
            }
            else if (row.AcceptsExercise && e.Data.GetData(ActivityDragFormat) is Activity activity && LogActivity(activity))
            {
                e.Effects = DragDropEffects.Copy;
            }
        });
    }

    void PrintDiary_Click(object sender, RoutedEventArgs e)
    {
        if (ready) Run(() => new DiaryPrintWindow(this, S, Day.SelectedDate ?? DateTime.Today, diaryLayout).ShowDialog());
    }
}
