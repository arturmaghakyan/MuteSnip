using System.Drawing;

namespace MuteSnip.Privacy;

public sealed record OcrWordBox(string Text, Rectangle Bounds);

public sealed record OcrLineBox(string Text, IReadOnlyList<OcrWordBox> Words);

public sealed record PiiMatch(string Category, string Sample, Rectangle Bounds);
