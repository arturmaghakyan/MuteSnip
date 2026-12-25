using System.Drawing;
using MuteSnip.Annotations;

namespace MuteSnip.Tests;

public class AnnotationDocumentTests
{
    [Fact]
    public void AddStepBadge_AutoIncrementsAndRollsBackOnUndo()
    {
        var doc = new AnnotationDocument();

        var first = doc.AddStepBadge(new Point(10, 10), Color.Red);
        var second = doc.AddStepBadge(new Point(40, 40), Color.Red);

        Assert.Equal(1, first.Number);
        Assert.Equal(2, second.Number);
        Assert.Equal(3, doc.NextStepNumber);

        Assert.True(doc.Undo());
        Assert.Equal(2, doc.NextStepNumber);

        var replacement = doc.AddStepBadge(new Point(50, 50), Color.Blue);
        Assert.Equal(2, replacement.Number);
    }

    [Fact]
    public void BlurRegions_SupportGlobalAndPerRegionToggle()
    {
        var doc = new AnnotationDocument();
        var blur1 = doc.AddBlurRegion(new Rectangle(0, 0, 50, 20));
        var blur2 = doc.AddBlurRegion(new Rectangle(60, 0, 50, 20));

        Assert.True(doc.IsBlurEnabled);
        Assert.Equal(2, doc.BlurRegionCount);
        Assert.Equal(2, doc.EnabledBlurRegionCount);

        // Toggle single region off
        Assert.True(doc.ToggleBlurRegion(blur1.Id));
        Assert.Equal(1, doc.EnabledBlurRegionCount);

        // Global toggle off disables all
        Assert.False(doc.ToggleAllBlur());
        Assert.Equal(0, doc.EnabledBlurRegionCount);

        // Global toggle back on preserves per-region state
        Assert.True(doc.ToggleAllBlur());
        Assert.Equal(1, doc.EnabledBlurRegionCount);

        // Hit testing finds topmost blur region
        var hit = doc.FindTopmostBlurRegionAt(new Point(75, 10));
        Assert.NotNull(hit);
        Assert.Equal(blur2.Id, hit.Id);
    }

    [Fact]
    public void Undo_ReturnsFalseWhenEmpty()
    {
        var doc = new AnnotationDocument();

        Assert.False(doc.CanUndo);
        Assert.False(doc.Undo());
    }

    [Fact]
    public void OffsetAll_ShiftsAllAnnotationCoordinates()
    {
        var doc = new AnnotationDocument();
        doc.AddRectangle(new Rectangle(20, 30, 50, 40), Color.Red);
        doc.AddArrow(new Point(10, 15), new Point(60, 75), Color.Blue);
        doc.AddStepBadge(new Point(35, 45), Color.Green);
        doc.AddBlurRegion(new Rectangle(100, 110, 80, 20));

        doc.OffsetAll(-10, 20);

        var rect = Assert.IsType<RectangleAnnotation>(doc.Items[0]);
        var arrow = Assert.IsType<ArrowAnnotation>(doc.Items[1]);
        var badge = Assert.IsType<StepBadgeAnnotation>(doc.Items[2]);
        var blur = Assert.IsType<BlurRegionAnnotation>(doc.Items[3]);

        Assert.Equal(new Rectangle(10, 50, 50, 40), rect.Bounds);
        Assert.Equal(new Point(0, 35), arrow.Start);
        Assert.Equal(new Point(50, 95), arrow.End);
        Assert.Equal(new Point(25, 65), badge.Center);
        Assert.Equal(new Rectangle(90, 130, 80, 20), blur.Bounds);
    }

    [Fact]
    public void RemoveItem_RemovesTargetedMiddleItemAndReturnsFalseForUnknownId()
    {
        var doc = new AnnotationDocument();
        var rect = doc.AddRectangle(new Rectangle(0, 0, 10, 10), Color.Red);
        var arrow = doc.AddArrow(new Point(0, 0), new Point(5, 5), Color.Blue);
        var badge = doc.AddStepBadge(new Point(20, 20), Color.Green);

        Assert.False(doc.RemoveItem(Guid.NewGuid()));
        Assert.Equal(3, doc.Items.Count);

        Assert.True(doc.RemoveItem(arrow.Id));
        Assert.Equal(2, doc.Items.Count);
        Assert.Equal(new[] { rect.Id, badge.Id }, doc.Items.Select(i => i.Id).ToArray());
    }

    [Fact]
    public void Undo_AfterRemoveItem_RestoresExactItemAtOriginalIndex()
    {
        var doc = new AnnotationDocument();
        var rect = doc.AddRectangle(new Rectangle(0, 0, 10, 10), Color.Red);
        var arrow = doc.AddArrow(new Point(0, 0), new Point(5, 5), Color.Blue);
        var badge = doc.AddStepBadge(new Point(20, 20), Color.Green);

        Assert.True(doc.RemoveItem(arrow.Id));
        Assert.Equal(2, doc.Items.Count);

        Assert.True(doc.Undo());
        Assert.Equal(3, doc.Items.Count);
        Assert.Equal(rect.Id, doc.Items[0].Id);
        Assert.Same(arrow, doc.Items[1]);
        Assert.Equal(badge.Id, doc.Items[2].Id);
    }

    [Fact]
    public void RemoveItem_BlurRegion_UpdatesCountsAndUndoRestoresRegionState()
    {
        var doc = new AnnotationDocument();
        doc.AddBlurRegion(new Rectangle(0, 0, 50, 20));
        var blur2 = doc.AddBlurRegion(new Rectangle(60, 0, 50, 20));
        doc.ToggleBlurRegion(blur2.Id);

        Assert.Equal(2, doc.BlurRegionCount);
        Assert.Equal(1, doc.EnabledBlurRegionCount);

        Assert.True(doc.RemoveItem(blur2.Id));
        Assert.Equal(1, doc.BlurRegionCount);
        Assert.Equal(1, doc.EnabledBlurRegionCount);

        Assert.True(doc.Undo());
        Assert.Equal(2, doc.BlurRegionCount);
        Assert.Equal(1, doc.EnabledBlurRegionCount);
    }

    [Fact]
    public void RemoveItem_StepBadge_UpdatesNextStepNumberAndUndoRestoresIt()
    {
        var doc = new AnnotationDocument();
        doc.AddStepBadge(new Point(10, 10), Color.Red);
        var second = doc.AddStepBadge(new Point(40, 40), Color.Red);

        Assert.Equal(3, doc.NextStepNumber);

        Assert.True(doc.RemoveItem(second.Id));
        Assert.Equal(2, doc.NextStepNumber);

        Assert.True(doc.Undo());
        Assert.Equal(3, doc.NextStepNumber);
        Assert.Equal(2, doc.Items.OfType<StepBadgeAnnotation>().Count());
    }

    [Fact]
    public void RemoveItem_WithoutUndo_DoesNotPushUndoEntry()
    {
        var doc = new AnnotationDocument();
        var rect = doc.AddRectangle(new Rectangle(0, 0, 10, 10), Color.Red);

        Assert.True(doc.RemoveItem(rect.Id, recordUndo: false));
        Assert.Empty(doc.Items);

        // Only the original Add entry remains, which can no longer match anything.
        Assert.False(doc.Undo());
        Assert.Empty(doc.Items);
    }
}
