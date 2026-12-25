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

public sealed record EllipseAnnotation(
    Guid Id,
    Rectangle Bounds,
    Color Color,
    float Thickness = 3f) : AnnotationItem(Id);

public sealed record LineAnnotation(
    Guid Id,
    Point Start,
    Point End,
    Color Color,
    float Thickness = 3.5f) : AnnotationItem(Id);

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
    private abstract record UndoEntry;
    private sealed record AddedEntry(Guid Id) : UndoEntry;
    private sealed record ReplacedEntry(AnnotationItem Previous) : UndoEntry;
    private sealed record RemovedEntry(AnnotationItem Item, int Index) : UndoEntry;

    private readonly List<AnnotationItem> _items = [];
    private readonly Stack<UndoEntry> _undoStack = new();

    public IReadOnlyList<AnnotationItem> Items => _items;

    public bool IsBlurEnabled { get; set; } = true;

    public RedactionStyle RedactionStyle { get; set; } = RedactionStyle.Mosaic;

    public bool CanUndo => _undoStack.Count > 0 || _items.Count > 0;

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
        _undoStack.Push(new AddedEntry(item.Id));
        return item;
    }

    public EllipseAnnotation AddEllipse(Rectangle bounds, Color color, float thickness = 3f)
    {
        var item = new EllipseAnnotation(Guid.NewGuid(), NormalizeRect(bounds), color, thickness);
        _items.Add(item);
        _undoStack.Push(new AddedEntry(item.Id));
        return item;
    }

    public LineAnnotation AddLine(Point start, Point end, Color color, float thickness = 3.5f)
    {
        var item = new LineAnnotation(Guid.NewGuid(), start, end, color, thickness);
        _items.Add(item);
        _undoStack.Push(new AddedEntry(item.Id));
        return item;
    }

    public ArrowAnnotation AddArrow(Point start, Point end, Color color, float thickness = 3.5f)
    {
        var item = new ArrowAnnotation(Guid.NewGuid(), start, end, color, thickness);
        _items.Add(item);
        _undoStack.Push(new AddedEntry(item.Id));
        return item;
    }

    public StepBadgeAnnotation AddStepBadge(Point center, Color color, float radius = 15f)
    {
        var item = new StepBadgeAnnotation(Guid.NewGuid(), center, NextStepNumber, color, radius);
        _items.Add(item);
        _undoStack.Push(new AddedEntry(item.Id));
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
        _undoStack.Push(new AddedEntry(item.Id));
        return item;
    }

    public HighlightAnnotation AddHighlight(Rectangle bounds, Color color, byte alpha = 105)
    {
        var item = new HighlightAnnotation(Guid.NewGuid(), NormalizeRect(bounds), color, alpha);
        _items.Add(item);
        _undoStack.Push(new AddedEntry(item.Id));
        return item;
    }

    public TextAnnotation AddText(Point position, string text, Color color, float fontSize = 18f)
    {
        string normalized = NormalizeMultilineText(text);
        var item = new TextAnnotation(Guid.NewGuid(), position, normalized, color, Math.Max(10f, fontSize));
        _items.Add(item);
        _undoStack.Push(new AddedEntry(item.Id));
        return item;
    }

    public bool MoveItem(Guid id, int dx, int dy, bool recordUndo = true)
    {
        if (dx == 0 && dy == 0)
        {
            return false;
        }

        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i].Id == id)
            {
                var previous = _items[i];
                _items[i] = OffsetItem(previous, dx, dy);
                if (recordUndo)
                {
                    _undoStack.Push(new ReplacedEntry(previous));
                }

                return true;
            }
        }

        return false;
    }

    public bool ReplaceItem(AnnotationItem updated, bool recordUndo = true)
    {
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i].Id == updated.Id)
            {
                var previous = _items[i];
                _items[i] = updated;
                if (recordUndo)
                {
                    _undoStack.Push(new ReplacedEntry(previous));
                }

                return true;
            }
        }

        return false;
    }

    public bool RemoveItem(Guid id, bool recordUndo = true)
    {
        int index = _items.FindIndex(i => i.Id == id);
        if (index < 0)
        {
            return false;
        }

        var removed = _items[index];
        _items.RemoveAt(index);
        if (recordUndo)
        {
            _undoStack.Push(new RemovedEntry(removed, index));
        }

        return true;
    }

    public void RecordUndoSnapshot(AnnotationItem previousState)
    {
        _undoStack.Push(new ReplacedEntry(previousState));
    }

    public AnnotationItem? FindById(Guid id) => _items.FirstOrDefault(i => i.Id == id);

    public AnnotationItem? FindTopmostItemAt(Point point, int hitTolerance = 10)
    {
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            if (HitTestItem(_items[i], point, hitTolerance))
            {
                return _items[i];
            }
        }

        return null;
    }

    public bool Undo()
    {
        while (_undoStack.Count > 0)
        {
            var entry = _undoStack.Pop();
            switch (entry)
            {
                case AddedEntry added:
                    int removeIdx = _items.FindLastIndex(i => i.Id == added.Id);
                    if (removeIdx >= 0)
                    {
                        _items.RemoveAt(removeIdx);
                        return true;
                    }
                    break;

                case ReplacedEntry replaced:
                    int replaceIdx = _items.FindIndex(i => i.Id == replaced.Previous.Id);
                    if (replaceIdx >= 0)
                    {
                        _items[replaceIdx] = replaced.Previous;
                        return true;
                    }
                    break;

                case RemovedEntry removed:
                    _items.Insert(Math.Clamp(removed.Index, 0, _items.Count), removed.Item);
                    return true;
            }
        }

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
            _items[i] = OffsetItem(_items[i], dx, dy);
        }
    }

    public void Clear()
    {
        _items.Clear();
        _undoStack.Clear();
    }

    public static AnnotationItem OffsetItem(AnnotationItem item, int dx, int dy) =>
        item switch
        {
            RectangleAnnotation r => r with { Bounds = OffsetRect(r.Bounds, dx, dy) },
            EllipseAnnotation e => e with { Bounds = OffsetRect(e.Bounds, dx, dy) },
            LineAnnotation l => l with
            {
                Start = new Point(l.Start.X + dx, l.Start.Y + dy),
                End = new Point(l.End.X + dx, l.End.Y + dy)
            },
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

    internal static string NormalizeMultilineText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        return normalized.Trim();
    }

    internal static bool HitTestItem(AnnotationItem item, Point p, int tolerance)
    {
        int tol = Math.Max(4, tolerance);
        switch (item)
        {
            case RectangleAnnotation r:
                if (!Rectangle.Inflate(r.Bounds, tol, tol).Contains(p))
                {
                    return false;
                }

                if (r.Bounds.Width > tol * 2 && r.Bounds.Height > tol * 2)
                {
                    var inner = Rectangle.Inflate(r.Bounds, -tol, -tol);
                    if (inner.Contains(p))
                    {
                        return false;
                    }
                }

                return true;

            case EllipseAnnotation e:
                if (e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return false;
                double halfW = e.Bounds.Width * 0.5;
                double halfH = e.Bounds.Height * 0.5;
                double rxOuter = halfW + tol;
                double ryOuter = halfH + tol;
                double cx = e.Bounds.Left + halfW;
                double cy = e.Bounds.Top + halfH;
                double nxOuter = (p.X - cx) / rxOuter;
                double nyOuter = (p.Y - cy) / ryOuter;
                if (nxOuter * nxOuter + nyOuter * nyOuter > 1.0)
                {
                    return false;
                }

                if (halfW > tol && halfH > tol)
                {
                    double rxInner = halfW - tol;
                    double ryInner = halfH - tol;
                    double nxInner = (p.X - cx) / rxInner;
                    double nyInner = (p.Y - cy) / ryInner;
                    if (nxInner * nxInner + nyInner * nyInner < 1.0)
                    {
                        return false;
                    }
                }

                return true;

            case LineAnnotation l:
                return DistanceToSegment(p, l.Start, l.End) <= Math.Max(tol, l.Thickness * 1.5);

            case ArrowAnnotation a:
                return DistanceToSegment(p, a.Start, a.End) <= Math.Max(tol, a.Thickness * 2.0);

            case StepBadgeAnnotation b:
                double dx = p.X - b.Center.X;
                double dy = p.Y - b.Center.Y;
                double radius = Math.Max(8f, b.Radius) + tol * 0.5;
                return dx * dx + dy * dy <= radius * radius;

            case BlurRegionAnnotation blur:
                return blur.Bounds.Contains(p);

            case HighlightAnnotation hl:
                return hl.Bounds.Contains(p);

            case TextAnnotation txt:
                var lines = txt.Text.Split('\n');
                int maxLineLen = lines.Max(l => l.Length);
                int estWidth = Math.Max(28, (int)Math.Ceiling(maxLineLen * txt.FontSize * 0.62));
                int estHeight = Math.Max((int)Math.Ceiling(txt.FontSize * 1.3), (int)Math.Ceiling(lines.Length * txt.FontSize * 1.32));
                var textBounds = new Rectangle(txt.Position.X - 4, txt.Position.Y - 4, estWidth + 8, estHeight + 8);
                return textBounds.Contains(p);

            default:
                return false;
        }
    }

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        double vx = b.X - a.X;
        double vy = b.Y - a.Y;
        double lenSq = vx * vx + vy * vy;
        if (lenSq <= 0.0001)
        {
            return double.Hypot(p.X - a.X, p.Y - a.Y);
        }

        double t = Math.Clamp(((p.X - a.X) * vx + (p.Y - a.Y) * vy) / lenSq, 0.0, 1.0);
        double projX = a.X + t * vx;
        double projY = a.Y + t * vy;
        return double.Hypot(p.X - projX, p.Y - projY);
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
