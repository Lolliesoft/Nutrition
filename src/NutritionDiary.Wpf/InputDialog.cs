using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
namespace NutritionDiary.Wpf;
public sealed class InputDialog : Window
{
    private readonly Dictionary<string, TextBox> fields = new();
    private readonly CheckBox? optionBox;

    public InputDialog(Window owner, string title, IEnumerable<(string Key, string Label, string Value)> inputs)
        : this(owner, title, inputs, null) { }

    internal InputDialog(Window owner, string title, IEnumerable<(string Key, string Label, string Value)> inputs,
        (string Label, bool IsChecked)? option)
    {
        SetResourceReference(StyleProperty, "AppWindow");
        Owner = owner;
        Title = title;
        Width = 470;
        SizeToContent = SizeToContent.Height;
        MaxHeight = owner.ActualHeight - 30;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        var body = new StackPanel();
        foreach (var (key, label, value) in inputs)
        {
            var caption = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 6, 3, 0) };
            var field = new TextBox { Text = value };
            AutomationProperties.SetLabeledBy(field, caption);
            fields.Add(key, field);
            body.Children.Add(caption);
            body.Children.Add(field);
        }
        if (option is { } choice)
        {
            optionBox = new() { Content = choice.Label, IsChecked = choice.IsChecked, Margin = new Thickness(3, 7, 3, 2) };
            body.Children.Add(optionBox);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true });
        var save = new Button { Content = "Save", IsDefault = true };
        save.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(save);

        var layout = new Grid { Margin = new Thickness(16) };
        layout.RowDefinitions.Add(new RowDefinition());
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Grid.SetRow(buttons, 1);
        layout.Children.Add(buttons);
        Content = layout;
        if (fields.Count > 0) FocusFieldOnLoad(fields.Keys.First());
    }

    public string Get(string key) => fields[key].Text.Trim();
    internal bool OptionChecked => optionBox?.IsChecked == true;

    internal void FocusFieldOnLoad(string key)
    {
        var field = fields[key];
        Loaded += (_, _) => { field.Focus(); field.SelectAll(); };
    }
}
