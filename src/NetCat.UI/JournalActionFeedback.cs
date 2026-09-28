namespace NetCat.UI;

/// <summary>
/// Bounded clipboard handoff used when an elevated NetCat process cannot safely
/// ask Explorer or a user shell to open a file on the user's behalf.
/// </summary>
public static class JournalActionFeedback
{
    public static bool TryCopy(string text, Action<string> setClipboard, int attempts = 3, Action<int>? wait = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(setClipboard);
        if (attempts < 1) throw new ArgumentOutOfRangeException(nameof(attempts));

        wait ??= milliseconds => Thread.Sleep(milliseconds);
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                setClipboard(text);
                return true;
            }
            catch when (attempt < attempts)
            {
                // Another desktop application can briefly own the STA clipboard.
                // Retry a bounded number of times; never leave a UI action hanging.
                wait(40);
            }
            catch
            {
                return false;
            }
        }
        return false;
    }
}
