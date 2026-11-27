namespace ArtAttack.Shared.Models;

public class StrokePoint
{
    public float X { get; set; }
    public float Y { get; set; }

    public StrokePoint() { }
    public StrokePoint(float x, float y)
    {
        X = x;
        Y = y;
    }
}

public class DrawingStroke
{
    public Guid StrokeId { get; set; } = Guid.NewGuid();
    public string ColorHex { get; set; } = "#111827";
    public float BrushSize { get; set; } = 0.009f;
    public bool IsEraser { get; set; }
    public List<StrokePoint> Points { get; set; } = new();
}

public class CanvasSnapshot
{
    public Guid DrawerId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string BackgroundHex { get; set; } = "#FFFFFF";
    public List<DrawingStroke> Strokes { get; set; } = new();
}
