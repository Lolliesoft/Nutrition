using Microsoft.Maui.Controls.Shapes;

namespace CalorieContext.Mobile;

// One layer on the existing dashboard. Read the rendered bounds, including the Android
// collection header and its clipping, instead of assuming a default shortcut order.
internal sealed class GuideOverlay : AbsoluteLayout
{
    private readonly Func<View?> target;
    private readonly Spotlight mask = new();
    private readonly GraphicsView shade;
    private readonly Border bubble;
    private readonly VerticalStackLayout body;
    private readonly Button focus;
    private bool showDetails;

    internal GuideOverlay(int index, bool invitation, bool single, Func<View?> target,
        Action advance, Action previous, Action pause, Action disable, Func<Task> explore,
        Func<Task> tryHighlight)
    {
        this.target = target;
        var lesson = DiaryGuide.Lessons[index];
        var tour = DiaryGuide.ExtraFor(index);
        var actionText = !invitation && lesson.RequiredFeature is { } feature && !PremiumAccess.Allows(feature)
            ? "View Premium" : lesson.Action;
        bool first = index < DiaryGuide.PerDay;
        var title = invitation ? (index == 0 ? "Take a guided tour?" : "Continue your guided tour?") : lesson.Title;
        var message = invitation
            ? (index == 0
                ? "Learn to log food, edit portions, read your calorie gauge and track water. Explore recipes and Health in part two. Find the Trial & Premium tour in Help Centre to check your dates and set reminders."
                : $"Pick up at “{lesson.Title}”. Your progress is saved in Settings → Help Centre.")
            : lesson.Summary;

        shade = new GraphicsView { Drawable = mask };
        shade.GestureRecognizers.Add(new TapGestureRecognizer()); // eat background taps
        AutomationProperties.SetIsInAccessibleTree(shade, false);
        AbsoluteLayout.SetLayoutFlags(shade, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.All);
        AbsoluteLayout.SetLayoutBounds(shade, new Rect(0, 0, 1, 1));
        Add(shade);

        focus = new Button { BackgroundColor = Colors.Transparent, MinimumHeightRequest = 0, MinimumWidthRequest = 0,
            Padding = 0, AutomationId = "GuideSpotlight", IsVisible = false };
        SemanticProperties.SetDescription(focus, lesson.Destination switch
        {
            GuideTopic.Nutrients or GuideTopic.TargetBars => "Try the other nutrition tab",
            GuideTopic.Plans => "Try another mode or open meal plan",
            _ => actionText
        });
        focus.Clicked += async (_, _) => await tryHighlight();
        Add(focus);

        string section = tour?.Name ?? (first ? "Getting started" : "Discover more");
        int count = tour?.Count ?? DiaryGuide.PerDay;
        int current = (tour == null ? index % DiaryGuide.PerDay : index - tour.Start) + 1;
        string step = invitation ? "HELP CENTRE   /   TWO PARTS" :
            single ? lesson.Category : $"{section}   ·   {current} of {count}";
        var caption = new Label { Text = step, FontAttributes = FontAttributes.Bold, FontSize = 13, AutomationId = "GuidePosition" };
        caption.SetDynamicResource(Label.TextColorProperty, "Accent");
        var heading = new Label { Text = title, FontAttributes = FontAttributes.Bold, FontSize = 21, AutomationId = "GuideTitle" };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        body = new VerticalStackLayout { Spacing = 7, Padding = new Thickness(16, 14, 16, 10), Children = { caption } };
        if (!invitation && !single)
        {
            var meter = new ProgressBar { Progress = (double)current / count };
            meter.SetDynamicResource(ProgressBar.ProgressColorProperty, "Accent");
            body.Add(meter);
        }
        body.Add(heading);
        body.Add(new Label { Text = message, FontSize = 15 });
        if (invitation)
        {
            var detail = new Label { Text = "You’ll use your own diary. Changes you save will stay. Skip to turn off prompts, or resume later in Help Centre." };
            detail.SetDynamicResource(StyleProperty, "Caption");
            body.Add(detail);
        }
        else
        {
            var extra = new VerticalStackLayout { IsVisible = false, Spacing = 8 };
            var where = new Label { Text = lesson.Where, FontSize = 14, FontAttributes = FontAttributes.Bold };
            where.SetDynamicResource(Label.TextColorProperty, "Accent");
            extra.Add(where);
            extra.Add(new Label { Text = lesson.Try, FontSize = 15 });
            var tip = new Label { Text = lesson.Tip };
            tip.SetDynamicResource(StyleProperty, "Caption");
            extra.Add(tip);
            var details = Command("Show steps  ⌄", "GuideDetails", true);
            details.Clicked += (_, _) =>
            {
                showDetails = !showDetails;
                extra.IsVisible = showDetails;
                details.Text = showDetails ? "Hide steps  ⌃" : "Show steps  ⌄";
                Dispatcher.Dispatch(Place);
            };
            var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 4 };
            caption.VerticalOptions = LayoutOptions.Center;
            body.Remove(caption);
            row.Add(caption);
            row.Add(details, 1);
            body.Insert(0, row);
            body.Add(extra);
            var action = Command(actionText + "   ›", "GuideExplore", secondary: true);
            action.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
            action.Clicked += async (_, _) => await explore();
            body.Add(action);
        }

        var controls = new Grid { ColumnSpacing = 8 };
        string label = single ? "Done" : invitation ? (index > 0 ? "Resume" : "Start tour")
            : index == (tour?.End ?? DiaryGuide.CoreCount - 1) ? "Finish"
            : index == DiaryGuide.PerDay - 1 ? "Start part 2" : "Next";
        var next = Command(label, "GuideNext");
        next.Clicked += (_, _) => advance();
        if (!single && !invitation && index != (tour?.Start ?? 0))
        {
            var back = Command("Back", "GuideBack", true);
            back.Clicked += (_, _) => previous();
            controls.ColumnDefinitions = [new(GridLength.Star), new(new GridLength(1.5, GridUnitType.Star))];
            controls.Add(back);
            controls.Add(next, 1);
        }
        else controls.Add(next);
        body.Add(controls);
        if (!single)
        {
            var later = Command("Finish later", "GuideLater", true);
            later.Clicked += (_, _) => pause();
            if (tour != null)
                body.Add(later);
            else
            {
                var off = Command("Skip tour", "GuideSkip", true);
                off.Clicked += (_, _) => disable();
                var dismiss = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 4 };
                dismiss.Add(later);
                dismiss.Add(off, 1);
                body.Add(dismiss);
            }
        }
        bubble = new Border { StrokeThickness = 0, Padding = 0, StrokeShape = new RoundRectangle { CornerRadius = 20 },
            Content = new ScrollView { Content = body } };
        bubble.SetDynamicResource(BackgroundColorProperty, "CardSurface");
        Add(bubble);
        SizeChanged += (_, _) => Place();
        Loaded += (_, _) =>
        {
            Place();
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(220), Place);
            if (IsLoaded) heading.SetSemanticFocus();
        };
    }

    private static Button Command(string label, string id, bool secondary = false)
    {
        var button = new Button { Text = label, AutomationId = id, MinimumWidthRequest = 0, MinimumHeightRequest = 44,
            Padding = new Thickness(5, 5), LineBreakMode = LineBreakMode.WordWrap, CornerRadius = 12, FontSize = 14 };
        if (secondary) button.SetDynamicResource(StyleProperty, "SecondaryButton");
        return button;
    }

    private Rect? BoundsOnScreen()
    {
        if (Handler?.PlatformView is not Android.Views.View host ||
            target()?.Handler?.PlatformView is not Android.Views.View control ||
            !control.IsShown || !control.IsAttachedToWindow) return null;
        using var rect = new Android.Graphics.Rect();
        using var origin = new Android.Graphics.Rect();
        if (!control.GetGlobalVisibleRect(rect) || !host.GetGlobalVisibleRect(origin)) return null;
        double density = host.Resources?.DisplayMetrics?.Density ?? 1;
        double left = Math.Max(3, (rect.Left - origin.Left) / density - 3);
        double right = Math.Min(Width - 3, (rect.Right - origin.Left) / density + 3);
        double top = Math.Max(3, (rect.Top - origin.Top) / density - 3);
        double bottom = Math.Min(Height - 3, (rect.Bottom - origin.Top) / density + 3);
        if (right - left < 28 || bottom - top < 28) return null;
        return new Rect(left, top, right - left, bottom - top);
    }

    internal void Place()
    {
        if (Handler == null || Width < 100 || Height < 100) return;
        double width = Math.Min(450, Width - 24);
        double wanted = ((IView)body).Measure(width, double.PositiveInfinity).Height + 4;
        var rect = BoundsOnScreen();
        double above = (rect?.Top ?? 0) - 26, below = Height - (rect?.Bottom ?? Height) - 26;
        // Leave enough space to scroll through the instructions on a compact or rotated display.
        if (Math.Max(above, below) < Math.Min(wanted, 242) || showDetails) rect = null;
        double height = Math.Min(wanted, rect == null ? Height - 24 : Math.Max(above, below));
        double y = rect == null ? (Height - height) / 2 : below >= above ? rect.Value.Bottom + 15 : rect.Value.Top - height - 15;
        var card = new Rect((Width - width) / 2, y, width, height);
        mask.Focus = rect;
        mask.Bubble = card;
        AbsoluteLayout.SetLayoutBounds(bubble, card);
        focus.IsVisible = rect != null;
        if (rect is Rect hit) AbsoluteLayout.SetLayoutBounds(focus, hit);
        shade.Invalidate();
    }

    private sealed class Spotlight : IDrawable
    {
        internal Rect? Focus { get; set; }
        internal Rect Bubble { get; set; }

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.FillColor = Color.FromRgba(9, 19, 31, 159);
            if (Focus is not { } f)
            {
                canvas.FillRectangle(dirtyRect);
                return;
            }

            float x = (float)f.Left, y = (float)f.Top, w = (float)f.Width, h = (float)f.Height;
            canvas.FillRectangle(0, 0, dirtyRect.Width, y);
            canvas.FillRectangle(0, y, x, h);
            canvas.FillRectangle(x + w, y, dirtyRect.Width - x - w, h);
            canvas.FillRectangle(0, y + h, dirtyRect.Width, dirtyRect.Height - y - h);
            var resources = Application.Current!.Resources;
            canvas.StrokeColor = (Color)resources["Accent"];
            canvas.StrokeSize = 2;
            canvas.DrawRoundedRectangle(x, y, w, h, 8);
            bool below = Bubble.Top > f.Bottom;
            float center = (float)Math.Clamp(f.Center.X, Bubble.Left + 25, Bubble.Right - 25);
            float edge = (float)(below ? Bubble.Top + 1 : Bubble.Bottom - 1);
            var pointer = new PathF();
            pointer.MoveTo(center - 11, edge);
            pointer.LineTo(center, edge + (below ? -12 : 12));
            pointer.LineTo(center + 11, edge);
            pointer.Close();
            canvas.FillColor = (Color)resources["CardSurface"];
            canvas.FillPath(pointer);
        }
    }
}
