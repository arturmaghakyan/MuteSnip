using System.Drawing;

namespace MuteSnip.Annotations;

public enum RedactionStyle
{
    Mosaic,
    Solid
}

public enum StrokeSize
{
    Small,
    Medium,
    Large
}

public abstract record AnnotationItem(Guid Id);

public sealed record RectangleAnnotation(
    Guid Id,
    Rectangle Bounds,
    Color Color,
    float Thickness = 3f) : AnnotationItem(Id);

public sealed record ArrowAnnotation(
    Guid Id,
    Point Start,
    Point End,
    Color Color,
    float Thickness = 3.5f) : AnnotationItem(Id);

public sealed record StepBadgeAnnotation(
    Guid Id,
    Point Center,
    int Number,
    Color Color,
    float Radius = 15f) : AnnotationItem(Id);

public sealed record BlurRegionAnnotation(
    Guid Id,
    Rectangle Bounds,
    bool IsEnabled = true,
    int Strength = 12,
    string? Label = null) : AnnotationItem(Id);

public sealed record HighlightAnnotation(
    Guid Id,
    Rectangle Bounds,
    Color Color,
    byte Alpha = 105) : AnnotationItem(Id);

public sealed record TextAnnotation(
    Guid Id,
    Point Position,
    string Text,
    Color Color,
    float FontSize = 18f) : AnnotationItem(Id);

public sealed class AnnotationDocument
{
    private readonly List<AnnotationItem> _items = [];

    public IReadOnlyList<AnnotationItem> Items => _items;

    public bool IsBlurEnabled { get; set; } = true;

    public RedactionStyle RedactionStyle { get; set; } = RedactionStyle.Mosaic;

    public bool CanUndo => _items.Count > 0;

    public int BlurRegionCount => _items.Count(i => i is BlurRegionAnnotation);

    public int EnabledBlurRegionCount =>
        IsBlurEnabled
            ? _items.Count(i => i is BlurRegionAnnotation { IsEnabled: true })
            : 0;

    public int AutoBlurRegionCount => _items.Count(i => i is BlurRegionAnnotation { Label: not null });

    public int EnabledAutoBlurRegionCount =>
        IsBlurEnabled
            ? _items.Count(i => i is BlurRegionAnnotation { Label: not null, IsEnabled: true })
            : 0;

    public int NextStepNumber => _items.OfType<StepBadgeAnnotation>().Count() + 1;

    public IEnumerable<BlurRegionAnnotation> BlurRegions => _items.OfType<BlurRegionAnnotation>();

    public RectangleAnnotation AddRectangle(Rectangle bounds, Color color, float thickness = 3f)
    {
        var item = new RectangleAnnotation(Guid.NewGuid(), NormalizeRect(bounds), color, thickness);
        _items.Add(item);
        return item;
    }

    public ArrowAnnotation AddArrow(Point start, Point end, Color color, float thickness = 3.5f)
    {
        var item = new ArrowAnnotation(Guid.NewGuid(), start, end, color, thickness);
        _items.Add(item);
        return item;
    }

    public StepBadgeAnnotation AddStepBadge(Point center, Color color, float radius = 15f)
    {
        var item = new StepBadgeAnnotation(Guid.NewGuid(), center, NextStepNumber, color, radius);
        _items.Add(item);
        return item;
    }

    public BlurRegionAnnotation AddBlurRegion(
        Rectangle bounds,
        int strength = 12,
        bool isEnabled = true,
        string? label = null)
    {
        var item = new BlurRegionAnnotation(Guid.NewGuid(), NormalizeRect(bounds), isEnabled, Math.Max(2, strength), label);
        _items.Add(item);
        return item;
    }

    public HighlightAnnotation AddHighlight(Rectangle bounds, Color color, byte alpha = 105)
    {
        var item = new HighlightAnnotation(Guid.NewGuid(), NormalizeRect(bounds), color, alpha);
        _items.Add(item);
        return item;
    }

    public TextAnnotation AddText(Point position, string text, Color color, float fontSize = 18f)
    {
        var item = new TextAnnotation(Guid.NewGuid(), position, text.Trim(), color, Math.Max(10f, fontSize));
        _items.Add(item);
        return item;
    }

    public bool Undo()
    {
        if (_items.Count == 0)
        {
            return false;
        }

        _items.RemoveAt(_items.Count - 1);
        return true;
    }

    public bool ToggleAllBlur()
    {
        IsBlurEnabled = !IsBlurEnabled;
        return IsBlurEnabled;
    }

    public bool ToggleBlurRegion(Guid id)
    {
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i] is BlurRegionAnnotation blur && blur.Id == id)
            {
                _items[i] = blur with { IsEnabled = !blur.IsEnabled };
                return true;
            }
        }

        return false;
    }

    public bool SetAutoBlurRegionsEnabled(bool enabled)
    {
        bool changed = false;
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i] is BlurRegionAnnotation { Label: not null } blur && blur.IsEnabled != enabled)
            {
                _items[i] = blur with { IsEnabled = enabled };
                changed = true;
            }
        }

        return changed;
    }

    public BlurRegionAnnotation? FindTopmostBlurRegionAt(Point point)
    {
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            if (_items[i] is BlurRegionAnnotation blur && blur.Bounds.Contains(point))
            {
                return blur;
            }
        }

        return null;
    }

    public void OffsetAll(int dx, int dy)
    {
        if (dx == 0 && dy == 0)
        {
            return;
        }

        for (int i = 0; i < _items.Count; i++)
        {
            _items[i] = _items[i] switch
            {
                RectangleAnnotation r => r with { Bounds = OffsetRect(r.Bounds, dx, dy) },
                ArrowAnnotation a => a with
                {
                    Start = new Point(a.Start.X + dx, a.Start.Y + dy),
                    End = new Point(a.End.X + dx, a.End.Y + dy)
                },
                StepBadgeAnnotation b => b with { Center = new Point(b.Center.X + dx, b.Center.Y + dy) },
                BlurRegionAnnotation blur => blur with { Bounds = OffsetRect(blur.Bounds, dx, dy) },
                HighlightAnnotation hl => hl with { Bounds = OffsetRect(hl.Bounds, dx, dy) },
                TextAnnotation txt => txt with { Position = new Point(txt.Position.X + dx, txt.Position.Y + dy) },
                var other => other
            };
        }
    }

    public void Clear()
    {
        _items.Clear();
    }

    private static Rectangle OffsetRect(Rectangle rect, int dx, int dy) =>
        new(rect.X + dx, rect.Y + dy, rect.Width, rect.Height);

    private static Rectangle NormalizeRect(Rectangle rect)
    {
        int x = rect.Width < 0 ? rect.X + rect.Width : rect.X;
        int y = rect.Height < 0 ? rect.Y + rect.Height : rect.Y;
        return new Rectangle(x, y, Math.Abs(rect.Width), Math.Abs(rect.Height));
    }
}
