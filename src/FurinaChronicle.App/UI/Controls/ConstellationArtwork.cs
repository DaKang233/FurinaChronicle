// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.App.UI.Controls;

public sealed class ConstellationArtwork : IDrawable
{
    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        float w = dirtyRect.Width;
        float h = dirtyRect.Height;
        canvas.SaveState();
        canvas.StrokeColor = Color.FromArgb("#30D8D5FF");
        canvas.StrokeSize = 0.8f;
        canvas.DrawCircle(w - 25, h + 44, 136);
        canvas.DrawCircle(w - 25, h + 44, 143);
        canvas.DrawCircle(w * 0.7f, -140, 178);
        var path = new PathF();
        path.MoveTo(w - 127, 25);
        path.LineTo(w - 93, 15);
        path.LineTo(w - 52, 31);
        path.LineTo(w - 19, 13);
        canvas.DrawPath(path);
        canvas.FillColor = Color.FromArgb("#CCD7D6FF");
        canvas.FillCircle(w - 127, 25, 1.5f);
        canvas.FillCircle(w - 19, 13, 1.5f);
        DrawStar(canvas, w - 93, 15, 4);
        DrawStar(canvas, w - 30, 64, 3);
        canvas.FillColor = Color.FromArgb("#FFDF9D");
        DrawStar(canvas, w - 52, 31, 8);
        canvas.RestoreState();
    }

    private static void DrawStar(ICanvas canvas, float x, float y, float radius)
    {
        var path = new PathF();
        path.MoveTo(x, y - radius);
        path.QuadTo(x, y, x + radius, y);
        path.QuadTo(x, y, x, y + radius);
        path.QuadTo(x, y, x - radius, y);
        path.QuadTo(x, y, x, y - radius);
        path.Close();
        canvas.FillPath(path);
    }
}
