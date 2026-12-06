namespace MySync.Domain.Text;

/// <summary>Checks shared by notes and key/value pairs: text that can be stored as UTF-8.</summary>
internal static class TextChecks
{
    /// <summary>A high surrogate not followed by a low one, or a low one on its own: not text, and not storable as UTF-8.</summary>
    public static bool HasUnpairedSurrogate(string text)
    {
        int i = 0;
        while (i < text.Length)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i += 2;
            }
            else if (char.IsSurrogate(text[i]))
            {
                return true;
            }
            else
            {
                i++;
            }
        }

        return false;
    }
}
