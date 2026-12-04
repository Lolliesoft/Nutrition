using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace NutritionDiary.Wpf;

internal sealed partial class HelpWindow : Window
{
    private readonly Dictionary<HelpTopic, TreeViewItem> contents = [];
    private readonly List<HelpTopic> history = [];
    private int pageIndex = -1;
    private bool selectingTopic;

    internal HelpWindow(Window owner)
    {
        InitializeComponent();
        Owner = owner;
        foreach (var section in HelpTopics.All.GroupBy(topic => topic.Section))
        {
            var chapter = new TreeViewItem { Header = section.Key, IsExpanded = true };
            foreach (var topic in section)
            {
                var item = new TreeViewItem
                {
                    Header = new TextBlock { Text = topic.Title, TextWrapping = TextWrapping.Wrap }, Tag = topic
                };
                contents.Add(topic, item);
                chapter.Items.Add(item);
            }
            Contents.Items.Add(chapter);
        }
        IndexList.ItemsSource = HelpTopics.All.OrderBy(topic => topic.Title).ToArray();
        SearchStatus.Text = "Enter words to search the guide.";
        OpenTopic(HelpTopics.All[0]);
    }

    private void OpenTopic(HelpTopic topic)
    {
        if (pageIndex >= 0 && history[pageIndex] == topic) return;
        history.RemoveRange(pageIndex + 1, history.Count - pageIndex - 1);
        history.Add(topic);
        ShowPage(history.Count - 1);
    }

    private void ShowPage(int index)
    {
        pageIndex = index;
        HelpTopic topic = history[index];
        selectingTopic = true;
        contents[topic].IsSelected = true;
        IndexList.SelectedItem = topic;
        selectingTopic = false;

        var article = new FlowDocument { FontFamily = FontFamily, FontSize = 15, PagePadding = new Thickness(25), LineHeight = 23 };
        var section = new Paragraph(new Run(topic.Section)) { FontSize = 13, Margin = new Thickness(0, 0, 0, 5) };
        section.SetResourceReference(ForegroundProperty, "MutedText");
        article.Blocks.Add(section);
        var title = new Paragraph(new Run(topic.Title))
        {
            FontSize = 27, FontWeight = FontWeights.SemiBold, LineHeight = 34, Margin = new Thickness(0, 0, 0, 18)
        };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        article.Blocks.Add(title);
        foreach (string text in topic.Body.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
            article.Blocks.Add(new Paragraph(new Run(text)) { Margin = new Thickness(0, 0, 0, 13) });

        Article.Document = article;
        BackButton.IsEnabled = pageIndex > 0;
        ForwardButton.IsEnabled = pageIndex < history.Count - 1;
    }

    private void Contents_Changed(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (!selectingTopic && e.NewValue is TreeViewItem { Tag: HelpTopic topic }) OpenTopic(topic);
    }

    private void Contents_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double available = Math.Max(80, e.NewSize.Width - 68);
        foreach (var item in contents.Values)
            ((TextBlock)item.Header).MaxWidth = available;
    }

    private void Topic_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!selectingTopic && ((ListBox)sender).SelectedItem is HelpTopic topic) OpenTopic(topic);
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        string[] terms = SearchBox.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var matches = terms.Length == 0 ? [] : HelpTopics.All.Where(topic => terms.All(term =>
            topic.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            topic.Section.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            topic.Body.Contains(term, StringComparison.OrdinalIgnoreCase))).ToArray();
        SearchResults.ItemsSource = matches;
        SearchStatus.Text = terms.Length == 0 ? "Enter words to search the guide."
            : matches.Length == 0 ? "No topics match. Try another search."
            : matches.Length == 1 ? "1 matching topic." : $"{matches.Length} matching topics.";
    }

    private void Back_Click(object sender, RoutedEventArgs e) => ShowPage(pageIndex - 1);
    private void Forward_Click(object sender, RoutedEventArgs e) => ShowPage(pageIndex + 1);
    private void Home_Click(object sender, RoutedEventArgs e) => OpenTopic(HelpTopics.All[0]);

    private void Find_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        SearchTab.IsSelected = true;
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }
}
