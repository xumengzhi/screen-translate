using System.Text.RegularExpressions;
using System.Windows;
using ScreenTranslate.Prototype;

namespace ScreenTranslate.WindowLab;

// A false join hides a second speaker. Require evidence from both layout and wording.
internal static class CaptionWrap
{
    // Only plain dialogue. Leave labels, lists, shortcuts, numbers and paths to the
    // ordinary per-line policy, which can preserve their exact source tokens.
    private static readonly Regex EnglishStart = new(@"^[A-Za-z][A-Za-z '’-]*[A-Za-z],?$");
    private static readonly Regex EnglishEnd = new(@"^[a-z][A-Za-z '’,-]*[A-Za-z][.!?]?$");
    private static readonly Regex OpenPhrase = new(
        @",$|\b(?:a|an|the|my|our|your|their|to|at|by|for|from|in|of|on|with|that|and|or|if|because|will|can|could|would|should)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Unfinished = new(
        @"[,、]$|\s(?:a|an|the|my|our|your|their)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal const int LongPauseMs = 2900;
    private static readonly Regex Continuation = new(
        @"^(?:before|after|when|while|until|if|unless|because|that|who|which|to|at|for|from|in|of|on|with|without|and|or|but)\b");

    private const string Japanese = @"[ぁ-ゖァ-ヺー々\u3400-\u9fff]";
    private static readonly Regex JapaneseStart = new(
        $"^{Japanese}+(?:、|が|は|を|に|で|へ|と|も|たら|なら|から|まで|ので|けど)$");
    private static readonly Regex JapaneseEnd = new($"^{Japanese}+[。！？.!?]?$");

    // A word or a kana can be the entire line, or just the start of the next word.
    // A dangling preposition or particle often precedes a longer pause at a line break.
    internal static int SettleMs(string text, bool typed = false)
    {
        if (text.EndsWith("...") || text.EndsWith('…')) return typed ? 900 : 450;
        if (text[^1] is '.' or '!' or '?' or '。' or '！' or '？') return 0;
        // A missed scan can hide all evidence of typing at a line break.
        if (Unfinished.IsMatch(text)) return LongPauseMs;
        if (OpenPhrase.IsMatch(text) || JapaneseStart.IsMatch(text)) return typed ? LongPauseMs : 1250;
        return typed ? 900 : 450;
    }

    internal static string? Join(ScreenText upper, ScreenText lower)
    {
        if (!Aligned(upper.Bounds, lower.Bounds)) return null;
        string a = upper.Text.Trim(), b = lower.Text.Trim();
        if (a.Length < 2 || b.Length < 2 || a.Length + b.Length > 160 ||
            string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return null;

        string joined;
        if (a.Contains(' ') && EnglishStart.IsMatch(a) && EnglishEnd.IsMatch(b) &&
            (OpenPhrase.IsMatch(a) || Continuation.IsMatch(b)))
            joined = a + " " + b;
        else if (JapaneseStart.IsMatch(a) && JapaneseEnd.IsMatch(b))
            joined = a + b;
        else return null;

        // A protected phrase may be split across the line break.
        return joined.Length <= 160 && TextPolicy.CanTranslate(a) && TextPolicy.CanTranslate(b)
            && TextPolicy.CanTranslate(joined) ? joined : null;
    }

    private static bool Aligned(Int32Rect a, Int32Rect b)
    {
        int height = Math.Min(a.Height, b.Height);
        int gap = b.Y - (a.Y + a.Height);
        if (height <= 0 || a.Width < a.Height || b.Width < b.Height || gap < 0 || gap > height ||
            Math.Max(a.Height, b.Height) * 2 > height * 3) return false;

        // Measure in glyph heights so the same test works at different display scales.
        int centerOffset = Math.Abs(a.X + a.Width / 2 - (b.X + b.Width / 2));
        return centerOffset <= height || Math.Abs(a.X - b.X) <= height / 2;
    }
}
