using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

namespace NutritionDiary.Wpf;

internal sealed class DailyTargetTile : Border
{
    private const double RingDiameter = 64;
    private readonly string label;
    private readonly string unit;
    private readonly TargetRing ring = new();
    private readonly TextBlock percent = Text(12, bold: true);
    private readonly TextBlock amount = Text(11, bold: true);
    private readonly TextBlock status = Text(11);
    private readonly Button[] waterButtons = [];

    public DailyTargetTile(string label, string unit, RoutedEventHandler? removeWater = null, RoutedEventHandler? addWater = null)
    {
        this.label = label;
        this.unit = unit;
        Margin = new Thickness(2, 0, 2, 0);
        Padding = new Thickness(2, 3, 2, 4);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(7);
        SetResourceReference(BackgroundProperty, "AlternateSurface");
        SetResourceReference(BorderBrushProperty, "BorderLine");

        var body = new StackPanel();
        var caption = Text(13, bold: true);
        caption.Text = label;
        caption.VerticalAlignment = VerticalAlignment.Center;
        var heading = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Height = 22
        };
        if (removeWater is not null && addWater is not null)
        {
            var remove = WaterButton("−", "Remove one cup of water", removeWater);
            var add = WaterButton("+", "Add one cup of water", addWater);
            waterButtons = [remove, add];
            heading.Children.Add(remove);
            heading.Children.Add(caption);
            heading.Children.Add(add);
        }
        else
            heading.Children.Add(caption);

        body.Children.Add(heading);
        var meter = new Grid { Width = RingDiameter, Height = RingDiameter };
        meter.Children.Add(ring);
        percent.TextTrimming = TextTrimming.None;
        meter.Children.Add(new Viewbox
        {
            Width = 46,
            Height = 20,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = percent
        });
        body.Children.Add(new Viewbox
        {
            MaxWidth = RingDiameter,
            MaxHeight = RingDiameter,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 1, 0, 2),
            Child = meter
        });
        body.Children.Add(amount);
        status.Margin = new Thickness(0, 1, 0, 0);
        body.Children.Add(status);
        Child = body;

        ring.SetResourceReference(TargetRing.TrackProperty, "TargetRingTrack");
        ring.SetResourceReference(TargetRing.TrackWidthProperty, "TargetRingTrackWidth");
    }

    public void Show(DailyTargetReading reading)
    {
        string tone = reading.Status switch
        {
            DailyTargetStatus.Over => "DangerText",
            DailyTargetStatus.Met => "PositiveText",
            DailyTargetStatus.Partial => "WarningText",
            _ => "Accent"
        };
        ring.Fraction = reading.Fraction;
        ring.SetResourceReference(TargetRing.FillProperty, tone);
        percent.Text = reading.PercentLabel;
        percent.SetResourceReference(TextBlock.ForegroundProperty, reading.Status == DailyTargetStatus.Over ? tone : "Ink");
        amount.Text = reading.AmountLabel(unit);
        status.Text = reading.StatusLabel(unit);
        status.SetResourceReference(TextBlock.ForegroundProperty, tone == "Accent" ? "MutedText" : tone);

        string description = reading.AccessibleText(label, unit);
        string previous = AutomationProperties.GetName(this);
        if (previous == description) return;
        AutomationProperties.SetName(this, description);
        ToolTip = description;
        UIElementAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, previous, description);
    }

    private static TextBlock Text(double size, bool bold = false)
    {
        var block = new TextBlock
        {
            FontSize = size, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        return block;
    }

    private static Button WaterButton(string glyph, string name, RoutedEventHandler click)
    {
        var button = new Button
        {
            Content = glyph, FontSize = 13, Padding = new Thickness(), Margin = new Thickness(1),
            Width = 20, MinHeight = 20, VerticalAlignment = VerticalAlignment.Center, ToolTip = name
        };
        button.SetResourceReference(StyleProperty, "DiaryDialogButton");
        AutomationProperties.SetName(button, name);
        button.Click += click;
        return button;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new TargetTilePeer(this);

    private sealed class TargetTilePeer(DailyTargetTile tile) : FrameworkElementAutomationPeer(tile)
    {
        protected override string GetClassNameCore() => nameof(DailyTargetTile);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
        protected override List<AutomationPeer> GetChildrenCore() =>
            tile.waterButtons.Select(CreatePeerForElement).OfType<AutomationPeer>().ToList();
    }
}

internal sealed class TargetRing : FrameworkElement
{
    private const double ArcWidth = 6;

    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register("Track", typeof(Brush),
        typeof(TargetRing), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush),
        typeof(TargetRing), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackWidthProperty = DependencyProperty.Register("TrackWidth", typeof(double),
        typeof(TargetRing), new FrameworkPropertyMetadata(ArcWidth, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty FractionProperty = DependencyProperty.Register(nameof(Fraction), typeof(double),
        typeof(TargetRing), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    internal double Fraction { get => (double)GetValue(FractionProperty); set => SetValue(FractionProperty, value); }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        double radius = Math.Min(center.X, center.Y) - ArcWidth / 2;
        if (radius <= 0) return;
        if (GetValue(TrackProperty) is Brush track)
            drawing.DrawEllipse(null, new Pen(track, (double)GetValue(TrackWidthProperty)), center, radius, radius);
        if (Fraction <= 0 || GetValue(FillProperty) is not Brush fill) return;

        var pen = new Pen(fill, ArcWidth);
        if (Fraction >= 1)
        {
            drawing.DrawEllipse(null, pen, center, radius, radius);
            return;
        }
        double angle = Fraction * 2 * Math.PI;
        var end = new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle));
        var arc = new StreamGeometry();
        using (var geometry = arc.Open())
        {
            geometry.BeginFigure(new Point(center.X, center.Y - radius), isFilled: false, isClosed: false);
            geometry.ArcTo(end, new Size(radius, radius), 0, Fraction > 0.5, SweepDirection.Clockwise, true, false);
        }
        drawing.DrawGeometry(null, pen, arc);
    }
}
