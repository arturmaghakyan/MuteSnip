namespace MuteSnip.Context;

public sealed record QaContext(
    DateTime Timestamp,
    string OsVersion,
    string? ProcessName,
    string? AppDisplayName,
    string? AppVersion,
    string? WindowTitle,
    string? BrowserUrl,
    int ScreenWidth,
    int ScreenHeight,
    int DpiPercent,
    int SelectionWidth = 0,
    int SelectionHeight = 0)
{
    public QaContext WithSelectionSize(int width, int height) =>
        this with { SelectionWidth = width, SelectionHeight = height };

    public string? AppLabel
    {
        get
        {
            string? name = !string.IsNullOrWhiteSpace(AppDisplayName) ? AppDisplayName : ProcessName;
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            return string.IsNullOrWhiteSpace(AppVersion)
                ? name
                : $"{name} {AppVersion}";
        }
    }

    public string ScreenLabel =>
        ScreenWidth > 0 && ScreenHeight > 0
            ? $"{ScreenWidth}x{ScreenHeight} @ {DpiPercent}%"
            : $"{DpiPercent}% DPI";

    public string? SelectionLabel =>
        SelectionWidth > 0 && SelectionHeight > 0
            ? $"{SelectionWidth}x{SelectionHeight} px"
            : null;
}
