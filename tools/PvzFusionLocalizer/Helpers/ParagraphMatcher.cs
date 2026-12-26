using System.Diagnostics;

namespace PvzFusionLocalizer.Helpers;

/// <summary>
/// Represents a single paragraph slice split on blank lines.
/// </summary>
public sealed record TextParagraph(int Index, int StartLine, int EndLine, string Text);

/// <summary>
/// Matches a caret position in a target translation to the corresponding paragraph in a reference text
/// (English or Chinese) for Zen mode's Follow Caret feature.
/// </summary>
public static class ParagraphMatcher
{
    /// <summary>
    /// Splits text into paragraphs separated by one or more blank lines, handling both CRLF and LF.
    /// Empty trailing newlines do not produce phantom empty paragraphs.
    /// </summary>
    public static IReadOnlyList<TextParagraph> SplitParagraphs(string? text)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<TextParagraph>();

        var normalized = text.Replace("\r\n", "\n").Replace("\r", "\n");
        var lines = normalized.Split('\n');
        var result = new List<TextParagraph>();

        int i = 0;
        while (i < lines.Length)
        {
            while (i < lines.Length && string.IsNullOrWhiteSpace(lines[i]))
            {
                i++;
            }
            if (i >= lines.Length) break;

            int start = i;
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]))
            {
                i++;
            }
            int end = i - 1;
            var paraText = string.Join("\n", lines, start, end - start + 1);
            result.Add(new TextParagraph(result.Count, start, end, paraText));
        }

        return result;
    }

    /// <summary>
    /// Returns the 0-based line index of <paramref name="caretIndex"/> after newline normalization.
    /// </summary>
    public static int GetLineIndexFromCaret(string? text, int caretIndex)
    {
        if (string.IsNullOrEmpty(text) || caretIndex <= 0) return 0;
        int clamped = Math.Clamp(caretIndex, 0, text.Length);
        int line = 0;
        for (int i = 0; i < clamped; i++)
        {
            if (text[i] == '\r')
            {
                line++;
                if (i + 1 < clamped && text[i + 1] == '\n') i++;
            }
            else if (text[i] == '\n')
            {
                line++;
            }
        }
        return line;
    }

    /// <summary>
    /// Returns total line count of <paramref name="text"/> after newline normalization.
    /// </summary>
    public static int CountLines(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int lines = 1;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                lines++;
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
            }
            else if (text[i] == '\n')
            {
                lines++;
            }
        }
        return lines;
    }

    /// <summary>
    /// Matches a target caret position to a 0-based paragraph index in <paramref name="referenceText"/>.
    /// Uses direct paragraph index when paragraph counts match; otherwise falls back to proportional line index.
    /// Returns -1 if <paramref name="referenceText"/> has no paragraphs.
    /// </summary>
    public static int MatchParagraphIndex(string? targetText, int targetCaretIndex, string? referenceText)
    {
        var refParas = SplitParagraphs(referenceText);
        if (refParas.Count == 0) return -1;
        if (refParas.Count == 1) return 0;

        var tgtParas = SplitParagraphs(targetText);
        if (tgtParas.Count == 0) return 0;

        int tgtLine = GetLineIndexFromCaret(targetText, targetCaretIndex);

        if (tgtParas.Count == refParas.Count)
        {
            int matched = FindParagraphContainingLine(tgtParas, tgtLine);
            return Math.Clamp(matched, 0, refParas.Count - 1);
        }

        // Proportional fallback by line index
        int tgtLineCount = Math.Max(1, CountLines(targetText));
        int refLineCount = Math.Max(1, CountLines(referenceText));
        double ratio = tgtLineCount <= 1
            ? 0.0
            : Math.Clamp((double)tgtLine / (tgtLineCount - 1), 0.0, 1.0);
        int mappedRefLine = (int)Math.Round(ratio * (refLineCount - 1));
        return FindParagraphContainingLine(refParas, mappedRefLine);
    }

    private static int FindParagraphContainingLine(IReadOnlyList<TextParagraph> paras, int line)
    {
        for (int i = 0; i < paras.Count; i++)
        {
            if (line <= paras[i].EndLine) return i;
        }
        return paras.Count - 1;
    }

#if DEBUG
    private static bool _selfChecked;

    /// <summary>
    /// Runs debug assertions covering equal/unequal paragraph counts, empty paragraphs, trailing newlines,
    /// and Windows vs Unix newlines.
    /// </summary>
    public static void ValidateSelf()
    {
        if (_selfChecked) return;
        _selfChecked = true;

        // Equal counts (LF)
        const string p3Lf = "Line 1\n\nLine 2\n\nLine 3";
        Debug.Assert(SplitParagraphs(p3Lf).Count == 3, "SplitParagraphs LF count");
        Debug.Assert(MatchParagraphIndex(p3Lf, 0, p3Lf) == 0, "Equal count para 0");
        Debug.Assert(MatchParagraphIndex(p3Lf, p3Lf.IndexOf("Line 2", StringComparison.Ordinal), p3Lf) == 1, "Equal count para 1");
        Debug.Assert(MatchParagraphIndex(p3Lf, p3Lf.IndexOf("Line 3", StringComparison.Ordinal), p3Lf) == 2, "Equal count para 2");

        // Windows CRLF vs Unix LF
        const string p3Crlf = "Line 1\r\n\r\nLine 2\r\n\r\nLine 3\r\n\r\n";
        Debug.Assert(SplitParagraphs(p3Crlf).Count == 3, "SplitParagraphs CRLF + trailing newlines");
        Debug.Assert(MatchParagraphIndex(p3Crlf, p3Crlf.IndexOf("Line 3", StringComparison.Ordinal), p3Lf) == 2, "CRLF vs LF match");

        // Multiple empty paragraphs in between
        const string pSparse = "\n\nFirst\n\n\n\nSecond\n\n";
        Debug.Assert(SplitParagraphs(pSparse).Count == 2, "Sparse empty paragraphs ignored");

        // Unequal paragraph counts (proportional fallback)
        const string enShort = "Para A\n\nPara B";
        const string tgtLong = "One\nTwo\nThree\n\nFour\nFive\nSix\n\nSeven\nEight\nNine";
        Debug.Assert(MatchParagraphIndex(tgtLong, 0, enShort) == 0, "Proportional start");
        Debug.Assert(MatchParagraphIndex(tgtLong, tgtLong.Length, enShort) == 1, "Proportional end");

        // Empty reference
        Debug.Assert(MatchParagraphIndex("Hello", 2, "") == -1, "Empty reference returns -1");
        Debug.Assert(MatchParagraphIndex("", 0, enShort) == 0, "Empty target returns 0");
    }
#endif
}
