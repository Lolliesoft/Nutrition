using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

internal partial class DiaryColumnsDialog : Window
{
    sealed class Choice(DiaryColumnPreference column)
    {
        public string Label => column.Nutrient.Label;
        public bool Visible { get; set; } = column.Visible;
        public DiaryColumnPreference Preference => column with { Visible = Visible };
    }

    readonly ObservableCollection<Choice> choices;
    public IReadOnlyList<DiaryColumnPreference> Columns => choices.Select(choice => choice.Preference).ToArray();

    public DiaryColumnsDialog(Window owner, IReadOnlyList<DiaryColumnPreference> columns)
    {
        choices = new(columns.Select(column => new Choice(column)));
        InitializeComponent();
        Owner = owner;
        ColumnList.ItemsSource = choices;
        ColumnList.SelectedIndex = 0;
    }

    void Selection_Changed(object sender, SelectionChangedEventArgs e)
    {
        int index = ColumnList.SelectedIndex;
        MoveUp.IsEnabled = index > 0;
        MoveDown.IsEnabled = index >= 0 && index < choices.Count - 1;
    }

    void Move_Click(object sender, RoutedEventArgs e)
    {
        int index = ColumnList.SelectedIndex;
        int next = index + (sender == MoveUp ? -1 : 1);
        if (index < 0 || next < 0 || next >= choices.Count) return;
        choices.Move(index, next);
        ColumnList.SelectedIndex = next;
        ColumnList.ScrollIntoView(choices[next]);
    }

    void Apply_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
