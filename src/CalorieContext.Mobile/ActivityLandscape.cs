namespace CalorieContext.Mobile;

// The check-in banner keeps a quiet area on the left for the live value.
internal sealed class ActivityLandscape : IDrawable
{
    public void Draw(ICanvas canvas, RectF bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        canvas.SaveState();
        canvas.Antialias = true;
        canvas.Translate(bounds.X, bounds.Y);
        canvas.Scale(bounds.Width / 368, bounds.Height / 130);
        var region = new RectF(0, 0, 368, 130);
        void Wash(Color left, Color right)
        {
            canvas.SaveState();
            canvas.SetFillPaint(new LinearGradientPaint
            {
                StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
                GradientStops = [new PaintGradientStop(0, left), new PaintGradientStop(1, right)]
            }, region);
            canvas.FillRectangle(region);
            canvas.RestoreState();
        }
        void Fill(string color, PathF path)
        {
            canvas.FillColor = Color.FromArgb(color);
            canvas.FillPath(path);
        }
        var sea = Color.FromArgb("#0B435E");
        Wash(sea, Color.FromArgb("#198FA6"));
        canvas.FillColor = Colors.White.WithAlpha(.12f);
        canvas.FillCircle(301, 45, 48);
        canvas.FillCircle(301, 45, 36);
        canvas.FillColor = Color.FromArgb("#FFDD9F");
        canvas.FillCircle(301, 45, 24);
        Fill("#7AC1C7", new PathF().MoveTo(132, 95).LineTo(205, 54).LineTo(218, 60)
            .LineTo(257, 21).LineTo(299, 68).LineTo(334, 35).LineTo(368, 65).LineTo(368, 130).LineTo(132, 130));
        Fill("#3D90A3", new PathF().MoveTo(257, 21).LineTo(299, 68).LineTo(354, 76).LineTo(361, 105)
            .LineTo(200, 105).LineTo(245, 59).LineTo(266, 66).LineTo(258, 47).LineTo(269, 53));
        Fill("#E2F3F1", new PathF().MoveTo(222, 56).LineTo(257, 21).LineTo(279, 46).LineTo(264, 39)
            .LineTo(260, 46).LineTo(253, 36).LineTo(246, 48).LineTo(245, 43));
        Fill("#176F80", new PathF().MoveTo(157, 89).CurveTo(250, 6, 306, 121, 370, 55).LineTo(370, 130).LineTo(157, 130));
        Fill("#3EAA9D", new PathF().MoveTo(130, 114).CurveTo(207, 48, 309, 119, 370, 59).LineTo(370, 130).LineTo(130, 130));
        Fill("#0C5464", new PathF().MoveTo(139, 123).CurveTo(233, 59, 314, 125, 370, 75).LineTo(370, 130).LineTo(139, 130));
        Fill("#FFE1A7", new PathF().MoveTo(309, 90).CurveTo(267, 96, 278, 101, 308, 103)
            .CurveTo(354, 110, 321, 125, 280, 130).LineTo(242, 130).CurveTo(315, 117, 343, 112, 301, 105)
            .CurveTo(263, 101, 263, 96, 309, 90));
        foreach (var (x, y) in new[] { (338, 86), (323, 93), (217, 85) })
        {
            var tree = new PathF().MoveTo(x, y - 39).LineTo(x + 9, y - 21).LineTo(x + 5, y - 21)
                .LineTo(x + 14, y - 7).LineTo(x + 2, y - 7).LineTo(x + 2, y).LineTo(x - 2, y)
                .LineTo(x - 2, y - 7).LineTo(x - 14, y - 7).LineTo(x - 5, y - 21).LineTo(x - 9, y - 21);
            Fill("#0B465B", tree);
        }
        Wash(sea, sea.WithAlpha(0));
        canvas.RestoreState();
    }
}
