using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal sealed class HealthGuidanceView : StackPanel
{
    public bool Compact { get; init; }

    public void ShowMessage(string message)
    {
        Children.Clear();
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
        Children.Add(text);
    }

    public void ShowNotes(IReadOnlyList<HealthNote> notes)
    {
        Children.Clear();
        foreach (var group in notes.GroupBy(note => note.Topic))
        {
            var card = new Border { Margin = new Thickness(0, 0, 0, 8) };
            card.SetResourceReference(StyleProperty, "Panel");
            var body = new StackPanel();
            card.Child = body;
            var heading = new TextBlock
            {
                Text = group.Key, FontWeight = FontWeights.SemiBold, FontSize = Compact ? 14 : 16,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4)
            };
            AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
            body.Children.Add(heading);

            var firstReferences = group.First().References;
            bool shareReferences = group.All(note => note.References.SequenceEqual(firstReferences));
            foreach (var note in group)
            {
                if (note.Level is not ("Information" or "Unknown"))
                {
                    var label = new TextBlock
                    {
                        Text = note.Level, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
                    };
                    if (note.Level is "Over budget" or "Review portion" or "High in this portion")
                        label.SetResourceReference(TextBlock.ForegroundProperty, "WarningText");
                    body.Children.Add(label);
                }
                body.Children.Add(new TextBlock
                {
                    Text = note.Message, TextWrapping = TextWrapping.Wrap, FontSize = Compact ? 12 : 14,
                    Margin = new Thickness(0, 0, 0, 5)
                });
                if (!shareReferences && note.References.Count > 0)
                    body.Children.Add(ReferenceLine(note.References));
            }

            if (shareReferences && firstReferences.Count > 0)
                body.Children.Add(ReferenceLine(firstReferences));
            Children.Add(card);
        }

        if (Compact)
        {
            var notice = new TextBlock { Text = HealthAdvisor.Disclaimer, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            notice.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
            Children.Add(notice);
        }
    }

    public static TextBlock ReferenceLink(HealthReference reference) => ReferenceLine([reference]);

    private static TextBlock ReferenceLine(IReadOnlyList<HealthReference> references)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 7) };
        for (int i = 0; i < references.Count; i++)
        {
            if (i > 0) text.Inlines.Add(new Run("  ·  "));
            text.Inlines.Add(CreateLink(text, references[i]));
        }
        return text;
    }

    private static Hyperlink CreateLink(TextBlock owner, HealthReference reference)
    {
        var link = new Hyperlink(new Run(reference.Title))
        {
            NavigateUri = new Uri(reference.Url), ToolTip = reference.Url, Focusable = true
        };
        link.SetResourceReference(TextElement.ForegroundProperty, "InfoText");
        link.RequestNavigate += (_, e) =>
        {
            try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                MessageBox.Show(Window.GetWindow(owner), $"Copy this address into your browser.\n\n{reference.Url}",
                    "Open health reference", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            e.Handled = true;
        };
        return link;
    }
}
