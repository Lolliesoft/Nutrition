namespace CalorieContext.Mobile;

public enum AppGlyph
{
    Diary, Food, Health, Trends, Water, Streak, Profile, Barcode, Breakfast, Lunch, Dinner,
    CheckIn, Clock, Information, Pill, Alert, Notes, Plus, ChevronDown, ChevronUp, Customize, Settings, Copy, Bookmark, Recipes, Target, Brush,
    Pressure, Pulse, Steps, Moon, Scale, Flame, Workout, Pencil, ScanLabel, Camera, Minus, Pantry, Basket,
    DockDashboard, DockFoods, DockHealth, DockProgress, DockAdd
}

public sealed class GlyphView : GraphicsView
{
    public static readonly BindableProperty SymbolProperty = BindableProperty.Create(
        nameof(Symbol), typeof(AppGlyph), typeof(GlyphView), AppGlyph.Diary, propertyChanged: Redraw);

    public static readonly BindableProperty TintProperty = BindableProperty.Create(
        nameof(Tint), typeof(Color), typeof(GlyphView), Colors.Transparent, propertyChanged: Redraw);

    public static readonly BindableProperty DetailProperty = BindableProperty.Create(
        nameof(Detail), typeof(Color), typeof(GlyphView), Colors.Transparent, propertyChanged: Redraw);

    public Color Detail
    {
        get => (Color)GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    public AppGlyph Symbol
    {
        get => (AppGlyph)GetValue(SymbolProperty);
        set => SetValue(SymbolProperty, value);
    }

    public Color Tint
    {
        get => (Color)GetValue(TintProperty);
        set => SetValue(TintProperty, value);
    }

    public GlyphView()
    {
        Drawable = new GlyphDrawable(this);
        InputTransparent = true;
        AutomationProperties.SetIsInAccessibleTree(this, false);
    }

    private static void Redraw(BindableObject view, object oldValue, object newValue) => ((GlyphView)view).Invalidate();

    private sealed class GlyphDrawable(GlyphView view) : IDrawable
    {
        private static readonly PathF Cloche = new PathF()
            .MoveTo(4, 16).CurveTo(4, 5.33f, 20, 5.33f, 20, 16).LineTo(4, 16);
        private static readonly PathF Care = new PathF()
            .MoveTo(12, 21).LineTo(4, 13).CurveTo(-2, 5, 7, 0, 12, 6)
            .CurveTo(17, 0, 26, 5, 20, 13).LineTo(12, 21);
        private static readonly PathF Area = new PathF()
            .MoveTo(7, 15).LineTo(11.5f, 10).LineTo(15.3f, 13.1f).LineTo(21.3f, 5.1f)
            .LineTo(21.3f, 17).LineTo(7, 17).LineTo(7, 15);

        private static readonly PathF Apple = new PathF()
            .MoveTo(12, 8).CurveTo(8, 5.8f, 4, 7.8f, 4, 12.5f).CurveTo(4, 17, 7.5f, 21, 10, 21)
            .CurveTo(11, 21, 11, 20.5f, 12, 20.5f).CurveTo(13, 20.5f, 13, 21, 14, 21).CurveTo(16.5f, 21, 20, 17, 20, 12.5f)
            .CurveTo(20, 7.8f, 16, 5.8f, 12, 8).MoveTo(12, 7.8f).CurveTo(12, 4.4f, 14, 3.1f, 16.5f, 3);

        private static readonly PathF Heart = new PathF()
            .MoveTo(12, 20.3f).LineTo(4.8f, 13.5f).CurveTo(-0.2f, 8.2f, 6.5f, 2, 12, 7.2f)
            .CurveTo(17.5f, 2, 24.2f, 8.2f, 19.2f, 13.5f).LineTo(12, 20.3f)
            .MoveTo(3.6f, 12).LineTo(8, 12).LineTo(9.7f, 9.5f).LineTo(12, 14.6f).LineTo(13.8f, 12).LineTo(20.4f, 12);

        private static readonly PathF Drop = new PathF()
            .MoveTo(12, 3).CurveTo(10, 6.8f, 5.6f, 10.5f, 5.6f, 14.6f).CurveTo(5.6f, 18.4f, 8.4f, 21, 12, 21)
            .CurveTo(15.6f, 21, 18.4f, 18.4f, 18.4f, 14.6f).CurveTo(18.4f, 10.5f, 14, 6.8f, 12, 3)
            .MoveTo(8.5f, 14.5f).CurveTo(8.5f, 16.3f, 9.4f, 17.4f, 10.8f, 17.8f);

        private static readonly PathF Shoulders = new PathF()
            .MoveTo(6.1f, 18.5f).CurveTo(7.4f, 13.9f, 16.6f, 13.9f, 17.9f, 18.5f);

        private static readonly PathF Bookmark = new PathF()
            .MoveTo(6, 4).LineTo(18, 4).LineTo(18, 20).LineTo(12, 16).LineTo(6, 20).LineTo(6, 4);

        private static readonly PathF BarcodeFrame = new PathF()
            .MoveTo(3, 8).LineTo(3, 4).LineTo(7, 4)
            .MoveTo(17, 4).LineTo(21, 4).LineTo(21, 8)
            .MoveTo(21, 16).LineTo(21, 20).LineTo(17, 20)
            .MoveTo(7, 20).LineTo(3, 20).LineTo(3, 16);

        private static readonly PathF CoffeeCup = new PathF()
            .MoveTo(4, 9).LineTo(16, 9).LineTo(16, 13).CurveTo(16, 20, 4, 20, 4, 13).LineTo(4, 9)
            .MoveTo(16, 10).LineTo(18, 10).CurveTo(22, 10, 22, 15, 16, 15)
            .MoveTo(8, 6).LineTo(8, 3).MoveTo(12, 6).LineTo(12, 4).MoveTo(3, 21).LineTo(19, 21);

        private static readonly PathF DinnerDome = new PathF()
            .MoveTo(4, 16).CurveTo(4, 6, 20, 6, 20, 16).MoveTo(12, 8.5f).LineTo(12, 5.5f)
            .MoveTo(3, 17).LineTo(21, 17).MoveTo(6, 20).LineTo(18, 20);

        private static readonly PathF Handle = new PathF()
            .MoveTo(8, 11).LineTo(15.2f, 3.9f).CurveTo(17.1f, 2, 19.7f, 1.3f, 20.9f, 2.7f)
            .CurveTo(22.1f, 4, 21.4f, 6, 19.6f, 8).LineTo(13, 15.3f).MoveTo(11, 8.2f).LineTo(15.8f, 12.6f);
        private static readonly PathF Bristles = new PathF()
            .MoveTo(8, 11).CurveTo(4, 11.6f, 5, 17.9f, 2, 19.4f).CurveTo(7.5f, 21.9f, 13, 19.7f, 13, 15.3f).LineTo(8, 11);

        private static readonly PathF Pill = new PathF()
            .MoveTo(5.2f, 18.8f).CurveTo(3.4f, 17, 3.4f, 14, 5.2f, 12.2f).LineTo(12.2f, 5.2f)
            .CurveTo(14, 3.4f, 17, 3.4f, 18.8f, 5.2f).CurveTo(20.6f, 7, 20.6f, 10, 18.8f, 11.8f)
            .LineTo(11.8f, 18.8f).CurveTo(10, 20.6f, 7, 20.6f, 5.2f, 18.8f);

        private void DrawDockIcon(ICanvas canvas)
        {
            bool selected = view.Detail.Alpha > 0;
            canvas.StrokeSize = selected ? 2.1f : 1.85f;
            canvas.FillColor = view.Tint;
            switch (view.Symbol)
            {
                case AppGlyph.DockDashboard:
                    if (selected) canvas.FillRoundedRectangle(3, 3.5f, 18, 17, 3);
                    canvas.DrawRoundedRectangle(3, 3.5f, 18, 17, 3);
                    if (selected) canvas.StrokeColor = view.Detail;
                    canvas.DrawLine(4, 9, 20, 9);
                    canvas.DrawLine(10, 9, 10, 19);
                    break;
                case AppGlyph.DockFoods:
                    if (selected) canvas.FillPath(Cloche);
                    canvas.DrawPath(Cloche);
                    canvas.DrawLine(2, 16, 22, 16);
                    canvas.DrawLine(3.5f, 20, 20.5f, 20);
                    canvas.DrawLine(12, 8, 12, 5);
                    canvas.DrawLine(10, 5, 14, 5);
                    if (selected) canvas.StrokeColor = view.Detail;
                    canvas.DrawLine(8, 13, 10, 11);
                    break;
                case AppGlyph.DockHealth:
                    if (selected) canvas.FillPath(Care);
                    canvas.DrawPath(Care);
                    if (selected) canvas.StrokeColor = view.Detail;
                    canvas.DrawLine(9, 11.7f, 15, 11.7f);
                    canvas.DrawLine(12, 8.7f, 12, 14.7f);
                    break;
                case AppGlyph.DockProgress:
                    canvas.DrawLine(3, 3, 3, 21);
                    canvas.DrawLine(3, 21, 21, 21);
                    if (selected) canvas.FillPath(Area);
                    canvas.DrawPath(Area);
                    break;
            }
        }

        public void Draw(ICanvas canvas, RectF bounds)
        {
            float size = Math.Min(bounds.Width, bounds.Height);
            if (size <= 0)
                return;

            canvas.SaveState();
            canvas.Translate(bounds.X + (bounds.Width - size) / 2, bounds.Y + (bounds.Height - size) / 2);
            canvas.Scale(size / 24, size / 24);
            canvas.Antialias = true;
            canvas.StrokeColor = view.Tint;
            canvas.StrokeSize = 1.7f;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeLineJoin = LineJoin.Round;
            switch (view.Symbol)
            {
                case AppGlyph.DockAdd:
                    canvas.StrokeSize = 3;
                    canvas.DrawLine(4, 12, 20, 12);
                    canvas.DrawLine(12, 4, 12, 20);
                    break;
                case AppGlyph.DockDashboard:
                case AppGlyph.DockFoods:
                case AppGlyph.DockHealth:
                case AppGlyph.DockProgress:
                    DrawDockIcon(canvas);
                    break;
                case AppGlyph.Brush:
                    canvas.DrawPath(Handle);
                    canvas.FillColor = view.Detail;
                    canvas.FillPath(Bristles);
                    canvas.DrawPath(Bristles);
                    canvas.StrokeSize = 1.25f;
                    canvas.DrawLine(8, 17, 6.1f, 19.6f);
                    break;
                case AppGlyph.Workout:
                    canvas.DrawLine(6, 18, 18, 6);
                    canvas.DrawLine(3, 13, 11, 21);
                    canvas.DrawLine(1.5f, 16.5f, 7.5f, 22.5f);
                    canvas.DrawLine(13, 3, 21, 11);
                    canvas.DrawLine(16.5f, 1.5f, 22.5f, 7.5f);
                    break;
                case AppGlyph.Pencil:
                    canvas.DrawPath(new PathF().MoveTo(4, 15).LineTo(16, 3).LineTo(20, 7)
                        .LineTo(8, 19).LineTo(3, 20).LineTo(4, 15));
                    canvas.DrawLine(13, 6, 17, 10);
                    canvas.DrawLine(13, 20, 21, 20);
                    break;
                case AppGlyph.ScanLabel:
                    canvas.DrawPath(BarcodeFrame);
                    canvas.DrawRectangle(7, 7, 10, 10);
                    canvas.DrawLine(7, 10, 17, 10);
                    canvas.DrawLine(9.5f, 13.5f, 14.5f, 13.5f);
                    break;
                case AppGlyph.Camera:
                    canvas.DrawPath(new PathF().MoveTo(5, 7).LineTo(7, 7).LineTo(9, 4).LineTo(15, 4)
                        .LineTo(17, 7).LineTo(20, 7).CurveTo(22, 7, 22, 8, 22, 9)
                        .LineTo(22, 18).CurveTo(22, 20, 21, 20, 20, 20).LineTo(4, 20)
                        .CurveTo(2, 20, 2, 19, 2, 18).LineTo(2, 9).CurveTo(2, 7, 3, 7, 5, 7));
                    canvas.DrawCircle(12, 13, 4);
                    break;
                case AppGlyph.Minus:
                    canvas.DrawLine(5, 12, 19, 12);
                    break;
                case AppGlyph.Barcode:
                    canvas.DrawPath(BarcodeFrame);
                    canvas.FillColor = view.Tint;
                    canvas.FillRectangle(6, 8, 1.3f, 8);
                    canvas.FillRectangle(8.5f, 8, 1.8f, 8);
                    canvas.FillRectangle(11.5f, 8, 1.2f, 8);
                    canvas.FillRectangle(14, 8, 2, 8);
                    canvas.FillRectangle(17.3f, 8, 1.2f, 8);
                    break;
                case AppGlyph.Food:
                    canvas.DrawPath(Apple);
                    break;
                case AppGlyph.Health:
                    canvas.DrawPath(Heart);
                    break;
                case AppGlyph.Pressure:
                    canvas.DrawCircle(12, 12, 9);
                    canvas.DrawLine(12, 12, 16, 7);
                    canvas.DrawLine(9, 17, 15, 17);
                    canvas.DrawLine(6, 11, 7, 11);
                    canvas.DrawLine(12, 6, 12, 7);
                    canvas.DrawLine(17, 11, 18, 11);
                    break;
                case AppGlyph.Pulse:
                    canvas.DrawPath(new PathF().MoveTo(2, 12).LineTo(7, 12).LineTo(10, 4).LineTo(14, 20).LineTo(17, 12).LineTo(22, 12));
                    break;
                case AppGlyph.Steps:
                    canvas.DrawPath(new PathF().MoveTo(4, 12).CurveTo(1, 3, 10, 1, 10, 8).LineTo(10, 12).LineTo(4, 12)
                        .MoveTo(14, 16).LineTo(14, 11).CurveTo(14, 5, 23, 7, 20, 16).LineTo(14, 16)
                        .MoveTo(5, 15).LineTo(10, 15).CurveTo(10, 20, 5, 20, 5, 15)
                        .MoveTo(14, 19).LineTo(19, 19).CurveTo(19, 23, 14, 23, 14, 19));
                    break;
                case AppGlyph.Moon:
                    canvas.DrawPath(new PathF().MoveTo(11, 3).CurveTo(-1, 5, 1, 21, 12, 21)
                        .CurveTo(16, 21, 20, 18, 21, 14).CurveTo(13, 17, 7, 10, 11, 3));
                    break;
                case AppGlyph.Scale:
                    canvas.DrawRoundedRectangle(3, 3, 18, 18, 4);
                    canvas.DrawPath(new PathF().MoveTo(7, 9).CurveTo(10, 6, 14, 6, 17, 9));
                    canvas.DrawLine(12, 12, 14, 8);
                    break;
                case AppGlyph.Flame:
                    canvas.DrawPath(new PathF().MoveTo(11, 2).CurveTo(12, 8, 4, 9, 5, 16)
                        .CurveTo(6, 24, 19, 23, 19, 14).CurveTo(19, 12, 18, 10, 17, 9)
                        .LineTo(15, 12).CurveTo(16, 8, 14, 4, 11, 2));
                    break;
                case AppGlyph.Water:
                    canvas.DrawPath(Drop);
                    break;
                case AppGlyph.Breakfast:
                    canvas.DrawPath(CoffeeCup);
                    break;
                case AppGlyph.Lunch:
                    canvas.DrawRoundedRectangle(3, 7, 18, 13, 3);
                    canvas.DrawRoundedRectangle(9, 4, 6, 3, 1);
                    canvas.DrawLine(3, 12, 21, 12);
                    canvas.DrawLine(10, 12, 10, 15);
                    canvas.DrawLine(14, 12, 14, 15);
                    break;
                case AppGlyph.Dinner:
                    canvas.DrawPath(DinnerDome);
                    break;
                case AppGlyph.Pantry:
                    canvas.DrawRoundedRectangle(4, 3, 16, 18, 2);
                    canvas.DrawLine(4, 12, 20, 12);
                    canvas.DrawLine(8, 7, 8, 9);
                    canvas.DrawLine(8, 15, 8, 17);
                    break;
                case AppGlyph.Basket:
                    canvas.DrawLine(7, 9, 11, 3);
                    canvas.DrawLine(17, 9, 13, 3);
                    canvas.DrawLine(2, 9, 22, 9);
                    canvas.DrawLine(3, 9, 6, 20);
                    canvas.DrawLine(21, 9, 18, 20);
                    canvas.DrawLine(6, 20, 18, 20);
                    canvas.DrawLine(10, 13, 10, 16);
                    canvas.DrawLine(14, 13, 14, 16);
                    break;
                case AppGlyph.CheckIn:
                    canvas.DrawRoundedRectangle(5, 5, 14, 16, 2);
                    canvas.DrawRoundedRectangle(9, 3, 6, 4, 1);
                    canvas.DrawLine(8.5f, 14, 11, 16.5f);
                    canvas.DrawLine(11, 16.5f, 16, 11.5f);
                    break;
                case AppGlyph.Clock:
                    canvas.DrawCircle(12, 12, 9);
                    canvas.DrawLine(12, 7, 12, 12);
                    canvas.DrawLine(12, 12, 15.5f, 14);
                    break;
                case AppGlyph.Profile:
                    canvas.DrawCircle(12, 12, 9);
                    canvas.DrawCircle(12, 9.2f, 2.5f);
                    canvas.DrawPath(Shoulders);
                    break;
                case AppGlyph.Recipes:
                    canvas.DrawRoundedRectangle(2, 5, 10, 15, 2);
                    canvas.DrawRoundedRectangle(12, 5, 10, 15, 2);
                    canvas.DrawLine(5, 9, 9, 9);
                    canvas.DrawLine(15, 9, 19, 9);
                    canvas.DrawLine(5, 13, 8, 13);
                    canvas.DrawLine(15, 13, 18, 13);
                    break;
                case AppGlyph.Diary:
                    canvas.DrawRoundedRectangle(5, 3, 14, 18, 2);
                    canvas.DrawLine(3, 7, 7, 7);
                    canvas.DrawLine(3, 12, 7, 12);
                    canvas.DrawLine(3, 17, 7, 17);
                    canvas.DrawLine(10, 9, 15.5f, 9);
                    canvas.DrawLine(10, 13, 15.5f, 13);
                    break;
                case AppGlyph.Trends:
                    canvas.DrawLine(4, 4, 4, 20);
                    canvas.DrawLine(4, 20, 21, 20);
                    canvas.DrawLine(7, 16, 12, 11);
                    canvas.DrawLine(12, 11, 15.5f, 13);
                    canvas.DrawLine(15.5f, 13, 21, 6);
                    break;
                case AppGlyph.Streak:
                    canvas.DrawRoundedRectangle(4, 5, 16, 15, 2);
                    canvas.DrawLine(8, 3, 8, 7);
                    canvas.DrawLine(16, 3, 16, 7);
                    canvas.DrawLine(4, 9.3f, 20, 9.3f);
                    canvas.DrawLine(9, 14, 11, 16);
                    canvas.DrawLine(11, 16, 15.5f, 12);
                    break;
                case AppGlyph.Information:
                    canvas.DrawCircle(12, 12, 8.5f);
                    canvas.DrawLine(12, 11.2f, 12, 16.6f);
                    canvas.FillColor = view.Tint;
                    canvas.FillCircle(12, 8.1f, 1);
                    break;
                case AppGlyph.Alert:
                    canvas.DrawCircle(12, 12, 8.5f);
                    canvas.DrawLine(12, 7.4f, 12, 12.6f);
                    canvas.FillColor = view.Tint;
                    canvas.FillCircle(12, 16.2f, 1);
                    break;
                case AppGlyph.Notes:
                    canvas.DrawRoundedRectangle(5, 3.5f, 14, 17, 2);
                    canvas.DrawLine(8.5f, 8.5f, 15.5f, 8.5f);
                    canvas.DrawLine(8.5f, 12, 15.5f, 12);
                    canvas.DrawLine(8.5f, 15.5f, 13.5f, 15.5f);
                    break;
                case AppGlyph.Target:
                    canvas.DrawCircle(12, 12, 9);
                    canvas.DrawCircle(12, 12, 5);
                    canvas.DrawCircle(12, 12, 1);
                    break;
                case AppGlyph.Settings:
                    canvas.DrawCircle(12, 12, 7.2f);
                    canvas.DrawCircle(12, 12, 2.7f);
                    canvas.DrawLine(12, 3, 12, 5);
                    canvas.DrawLine(12, 19, 12, 21);
                    canvas.DrawLine(3, 12, 5, 12);
                    canvas.DrawLine(19, 12, 21, 12);
                    canvas.DrawLine(5.6f, 5.6f, 7, 7);
                    canvas.DrawLine(17, 17, 18.4f, 18.4f);
                    canvas.DrawLine(5.6f, 18.4f, 7, 17);
                    canvas.DrawLine(17, 7, 18.4f, 5.6f);
                    break;
                case AppGlyph.Copy:
                    canvas.DrawRoundedRectangle(8, 8, 12, 13, 2);
                    canvas.DrawLine(5, 16, 5, 5);
                    canvas.DrawLine(5, 5, 16, 5);
                    break;
                case AppGlyph.Bookmark:
                    canvas.DrawPath(Bookmark);
                    break;
                case AppGlyph.Plus:
                    canvas.DrawLine(6, 12, 18, 12);
                    canvas.DrawLine(12, 6, 12, 18);
                    break;
                case AppGlyph.ChevronDown:
                    canvas.DrawLine(7, 10, 12, 15);
                    canvas.DrawLine(12, 15, 17, 10);
                    break;
                case AppGlyph.ChevronUp:
                    canvas.DrawLine(7, 14, 12, 9);
                    canvas.DrawLine(12, 9, 17, 14);
                    break;
                case AppGlyph.Customize:
                    canvas.DrawLine(4, 7, 20, 7);
                    canvas.DrawLine(4, 12, 20, 12);
                    canvas.DrawLine(4, 17, 20, 17);
                    canvas.StrokeSize = 3.2f;
                    canvas.DrawLine(8, 5, 8, 9);
                    canvas.DrawLine(15, 10, 15, 14);
                    canvas.DrawLine(10, 15, 10, 19);
                    break;
                case AppGlyph.Pill:
                    canvas.DrawPath(Pill);
                    canvas.DrawLine(8.7f, 8.7f, 15.3f, 15.3f);
                    break;
            }
            canvas.RestoreState();
        }
    }
}
