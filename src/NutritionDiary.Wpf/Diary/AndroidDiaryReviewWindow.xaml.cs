using System.ComponentModel;
using System.Globalization;
using System.Windows;
using CalorieContext.Core;
using static NutritionDiary.Wpf.AndroidDiaryImportWindow;

namespace NutritionDiary.Wpf;

internal partial class AndroidDiaryReviewWindow : Window
{
    private readonly ReviewRow[] reviews;

    internal AndroidDiaryReviewWindow(Window owner, IReadOnlyList<AndroidDiaryChange> changes,
        IReadOnlyDictionary<Guid, AndroidDiaryChoice>? previous, Guid? selected)
    {
        InitializeComponent();
        Owner = owner;
        reviews = changes.Select(change => new ReviewRow(change, previous?.GetValueOrDefault(change.Android.Id)?.UseAndroid == true)).ToArray();
        ChangeList.ItemsSource = reviews;
        ChangeList.SelectedItem = reviews.FirstOrDefault(row => row.Change.Android.Id == selected) ?? reviews[0];
        Loaded += (_, _) => ChangeList.ScrollIntoView(ChangeList.SelectedItem);
    }

    internal IReadOnlyDictionary<Guid, AndroidDiaryChoice> Choices { get; private set; } = new Dictionary<Guid, AndroidDiaryChoice>();

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        Choices = reviews.ToDictionary(row => row.Change.Android.Id, row => new AndroidDiaryChoice(row.Change, row.SelectedIndex == 1));
        DialogResult = true;
    }

    private sealed record ComparisonLine(string Field, string Windows, string Android);

    private sealed class ReviewRow : INotifyPropertyChanged
    {
        private static readonly string[] Versions = ["Keep Windows", "Use Android"];
        private static readonly (string Label, string Unit, Func<DiaryTransferNutrition, double?> Amount)[] NutrientFields =
        [
            ("Protein", "g", n => n.Protein),
            ("Carbs", "g", n => n.Carbs),
            ("Fat", "g", n => n.Fat),
            ("Saturated fat", "g", n => n.SaturatedFat),
            ("Trans fat", "g", n => n.Additional.TransFat),
            ("Cholesterol", "mg", n => n.Cholesterol),
            ("Sodium", "mg", n => n.Sodium),
            ("Fibre", "g", n => n.Fiber),
            ("Total sugars", "g", n => n.TotalSugars),
            ("Added sugars", "g", n => n.AddedSugars),
            ("Calcium", "mg", n => n.Calcium),
            ("Potassium", "mg", n => n.Potassium),
            ("Phosphorus", "mg", n => n.Phosphorus),
            ("Vitamin D", "mcg", n => n.Additional.VitaminD),
            ("Iron", "mg", n => n.Additional.Iron),
            ("Magnesium", "mg", n => n.Additional.Magnesium),
            ("Zinc", "mg", n => n.Additional.Zinc),
            ("Selenium", "mcg", n => n.Additional.Selenium),
            ("Vitamin C", "mg", n => n.Additional.VitaminC),
            ("Vitamin B12", "mcg", n => n.Additional.VitaminB12),
            ("Total folate", "mcg", n => n.Additional.TotalFolate),
            ("Copper", "mg", n => n.Additional.Copper),
            ("Manganese", "mg", n => n.Additional.Manganese)
        ];
        private int selectedIndex;

        internal ReviewRow(AndroidDiaryChange change, bool useAndroid)
        {
            Change = change;
            selectedIndex = useAndroid ? 1 : 0;
            var windows = change.Windows;
            var android = change.Android;
            var current = AndroidDiaryImport.Snapshot(windows.Nutrition);
            DateOnly date = DateOnly.ParseExact(windows.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            Differences =
            [
                new("Food", windows.Name, android.Name),
                new("Date", date.ToString("d"), android.Day.ToString("d")),
                new("Meal", windows.Meal, android.Meal),
                new("Portion", FormatPortion(windows.Serving, windows.Quantity), FormatPortion(android.Serving, android.Quantity)),
                AmountLine("Calories", "kcal", current.Calories, android.Nutrition.Calories),
                .. NutrientFields.Select(field => (field.Label, field.Unit, Windows: field.Amount(current), Android: field.Amount(android.Nutrition)))
                    .Where(field => field.Windows != field.Android)
                    .Select(field => AmountLine(field.Label, field.Unit, field.Windows, field.Android))
            ];
        }

        internal AndroidDiaryChange Change { get; }
        public string Name => Change.Android.Name;
        public string EntryDate => $"{Change.Android.Day:d} · {Change.Android.Meal}";
        public IReadOnlyList<ComparisonLine> Differences { get; }
        public string[] Options => Versions;
        public string ChoiceLabel => Versions[SelectedIndex];

        public int SelectedIndex
        {
            get => selectedIndex;
            set
            {
                if (value is < 0 or > 1 || value == selectedIndex) return;
                selectedIndex = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedIndex)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ChoiceLabel)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private static ComparisonLine AmountLine(string label, string unit, double? windows, double? android)
        {
            string left = Format(windows), right = Format(android);
            if (windows != android && left == right)
                return new(label, $"{windows:G} {unit}", $"{android:G} {unit}");
            return new(label, left, right);

            string Format(double? amount) => amount is double known ? $"{known:0.####} {unit}" : "—";
        }
    }
}
