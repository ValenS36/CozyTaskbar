using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace CozyHouse.App.Productivity;

/// <summary>
/// Converts lightweight Markdown text into a warm-cozy styled WPF <see cref="FlowDocument"/>
/// using pure <see cref="System.Windows.Documents"/> without WebView2 or external packages.
/// </summary>
public static class MarkdownFlowDocumentBuilder
{
    private static readonly SolidColorBrush BodyTextBrush = CreateFrozenBrush(0xF2, 0xDE, 0xC4);
    private static readonly SolidColorBrush HeadingAccentBrush = CreateFrozenBrush(0xF2, 0xC9, 0x6B);
    private static readonly SolidColorBrush CodeBackgroundBrush = CreateFrozenBrush(0x1E, 0x13, 0x10);
    private static readonly SolidColorBrush QuoteMutedBrush = CreateFrozenBrush(0xB8, 0x98, 0x78);
    private static readonly SolidColorBrush RuleBrush = CreateFrozenBrush(0x4E, 0x30, 0x22);

    private static readonly FontFamily BodyFontFamily = new("Segoe UI");
    private static readonly FontFamily MonospaceFontFamily = new("Consolas, Courier New");

    private const int MaxInlineDepth = 3;

    public static FlowDocument Build(string? markdown)
    {
        var document = new FlowDocument
        {
            Foreground = BodyTextBrush,
            FontFamily = BodyFontFamily,
            FontSize = 13,
            PagePadding = new Thickness(0),
            TextAlignment = TextAlignment.Left
        };

        if (string.IsNullOrWhiteSpace(markdown))
        {
            return document;
        }

        string normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string[] lines = normalized.Split('\n');

        int index = 0;
        while (index < lines.Length)
        {
            string line = lines[index];
            string trimmedStart = line.TrimStart();
            string trimmed = trimmedStart.TrimEnd();

            if (trimmed.Length == 0)
            {
                index++;
                continue;
            }

            if (IsFenceOpening(trimmed))
            {
                document.Blocks.Add(ParseCodeBlock(lines, ref index));
                continue;
            }

            if (IsHorizontalRule(trimmed))
            {
                document.Blocks.Add(CreateRuleParagraph());
                index++;
                continue;
            }

            if (TryParseHeading(trimmedStart, out int headingLevel, out string headingText))
            {
                document.Blocks.Add(CreateHeadingParagraph(headingLevel, headingText));
                index++;
                continue;
            }

            if (IsBlockquoteLine(trimmedStart))
            {
                document.Blocks.Add(ParseBlockquote(lines, ref index));
                continue;
            }

            if (TryParseUnorderedListItem(trimmedStart, out _))
            {
                document.Blocks.Add(ParseList(lines, ref index, ordered: false));
                continue;
            }

            if (TryParseOrderedListItem(trimmedStart, out _))
            {
                document.Blocks.Add(ParseList(lines, ref index, ordered: true));
                continue;
            }

            document.Blocks.Add(ParseParagraph(lines, ref index));
        }

        return document;
    }

    private static Paragraph ParseCodeBlock(string[] lines, ref int index)
    {
        index++; // Skip opening fence line.
        var codeBuilder = new StringBuilder();
        bool hasLines = false;

        while (index < lines.Length)
        {
            string currentLine = lines[index];
            if (IsFenceClosing(currentLine.Trim()))
            {
                index++;
                break;
            }

            if (hasLines)
            {
                codeBuilder.Append('\n');
            }

            codeBuilder.Append(currentLine);
            hasLines = true;
            index++;
        }

        var paragraph = new Paragraph
        {
            FontFamily = MonospaceFontFamily,
            FontSize = 12,
            Foreground = BodyTextBrush,
            Background = CodeBackgroundBrush,
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 4, 0, 6)
        };
        paragraph.Inlines.Add(new Run(codeBuilder.ToString()));
        return paragraph;
    }

    private static Paragraph CreateRuleParagraph()
    {
        return new Paragraph
        {
            BorderBrush = RuleBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(0, 6, 0, 6),
            Padding = new Thickness(0),
            FontSize = 1,
            LineHeight = 1
        };
    }

    private static Paragraph CreateHeadingParagraph(int level, string text)
    {
        (double fontSize, FontWeight weight, Thickness margin) = level switch
        {
            1 => (18.0, FontWeights.Bold, new Thickness(0, 8, 0, 4)),
            2 => (15.5, FontWeights.Bold, new Thickness(0, 8, 0, 3)),
            _ => (14.0, FontWeights.SemiBold, new Thickness(0, 6, 0, 2))
        };

        var paragraph = new Paragraph
        {
            FontSize = fontSize,
            FontWeight = weight,
            Foreground = HeadingAccentBrush,
            Margin = margin
        };
        AddInlines(paragraph.Inlines, text.Trim(), depth: 0);
        return paragraph;
    }

    private static Paragraph ParseBlockquote(string[] lines, ref int index)
    {
        var paragraph = new Paragraph
        {
            Foreground = QuoteMutedBrush,
            BorderBrush = QuoteMutedBrush,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(10, 2, 0, 2),
            Margin = new Thickness(0, 4, 0, 6)
        };

        bool firstLine = true;
        while (index < lines.Length)
        {
            string trimmedStart = lines[index].TrimStart();
            if (!TryParseBlockquoteLine(trimmedStart, out string quoteText))
            {
                break;
            }

            if (!firstLine)
            {
                paragraph.Inlines.Add(new LineBreak());
            }

            if (quoteText.Length > 0)
            {
                AddInlines(paragraph.Inlines, quoteText, depth: 0);
            }

            firstLine = false;
            index++;
        }

        return paragraph;
    }

    private static List ParseList(string[] lines, ref int index, bool ordered)
    {
        var list = new List
        {
            MarkerStyle = ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Margin = new Thickness(0, 2, 0, 6),
            Padding = new Thickness(ordered ? 20 : 18, 0, 0, 0)
        };

        while (index < lines.Length)
        {
            string trimmedStart = lines[index].TrimStart();
            bool matched = ordered
                ? TryParseOrderedListItem(trimmedStart, out string itemText)
                : TryParseUnorderedListItem(trimmedStart, out itemText);

            if (!matched)
            {
                break;
            }

            var itemParagraph = new Paragraph
            {
                Foreground = BodyTextBrush,
                Margin = new Thickness(0, 1, 0, 1)
            };
            AddInlines(itemParagraph.Inlines, itemText, depth: 0);
            list.ListItems.Add(new ListItem(itemParagraph));
            index++;
        }

        return list;
    }

    private static Paragraph ParseParagraph(string[] lines, ref int index)
    {
        var textBuilder = new StringBuilder();
        while (index < lines.Length)
        {
            string line = lines[index];
            string trimmedStart = line.TrimStart();
            string trimmed = trimmedStart.TrimEnd();

            if (trimmed.Length == 0 ||
                IsFenceOpening(trimmed) ||
                IsHorizontalRule(trimmed) ||
                TryParseHeading(trimmedStart, out _, out _) ||
                IsBlockquoteLine(trimmedStart) ||
                TryParseUnorderedListItem(trimmedStart, out _) ||
                TryParseOrderedListItem(trimmedStart, out _))
            {
                break;
            }

            if (textBuilder.Length > 0)
            {
                textBuilder.Append(' ');
            }

            textBuilder.Append(trimmed);
            index++;
        }

        var paragraph = new Paragraph
        {
            Foreground = BodyTextBrush,
            Margin = new Thickness(0, 2, 0, 6)
        };
        AddInlines(paragraph.Inlines, textBuilder.ToString(), depth: 0);
        return paragraph;
    }

    private static void AddInlines(InlineCollection inlines, string text, int depth)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        if (depth >= MaxInlineDepth)
        {
            inlines.Add(new Run(text));
            return;
        }

        var plainBuffer = new StringBuilder();
        int i = 0;

        while (i < text.Length)
        {
            char c = text[i];

            if (c == '`')
            {
                int close = text.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    FlushPlain(inlines, plainBuffer);
                    inlines.Add(new Run(text[(i + 1)..close])
                    {
                        FontFamily = MonospaceFontFamily,
                        Background = CodeBackgroundBrush,
                        Foreground = BodyTextBrush
                    });
                    i = close + 1;
                    continue;
                }

                plainBuffer.Append(c);
                i++;
                continue;
            }

            if (c == '*' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int close = FindClosingDoubleAsterisk(text, i + 2);
                if (close > i + 2)
                {
                    FlushPlain(inlines, plainBuffer);
                    var bold = new Bold();
                    AddInlines(bold.Inlines, text[(i + 2)..close], depth + 1);
                    inlines.Add(bold);
                    i = close + 2;
                    continue;
                }

                plainBuffer.Append("**");
                i += 2;
                continue;
            }

            if (c == '*')
            {
                int close = FindClosingSingleAsterisk(text, i + 1);
                if (close > i + 1)
                {
                    FlushPlain(inlines, plainBuffer);
                    var italic = new Italic();
                    AddInlines(italic.Inlines, text[(i + 1)..close], depth + 1);
                    inlines.Add(italic);
                    i = close + 1;
                    continue;
                }

                plainBuffer.Append(c);
                i++;
                continue;
            }

            plainBuffer.Append(c);
            i++;
        }

        FlushPlain(inlines, plainBuffer);
    }

    private static void FlushPlain(InlineCollection inlines, StringBuilder buffer)
    {
        if (buffer.Length == 0)
        {
            return;
        }

        inlines.Add(new Run(buffer.ToString()));
        buffer.Clear();
    }

    private static int FindClosingDoubleAsterisk(string text, int start)
    {
        if (start >= text.Length || char.IsWhiteSpace(text[start]))
        {
            return -1;
        }

        int searchFrom = start;
        while (searchFrom < text.Length)
        {
            int candidate = text.IndexOf("**", searchFrom, StringComparison.Ordinal);
            if (candidate < 0)
            {
                return -1;
            }

            if (candidate > start && !char.IsWhiteSpace(text[candidate - 1]))
            {
                while (candidate + 2 < text.Length && text[candidate + 2] == '*')
                {
                    candidate++;
                }

                return candidate;
            }

            searchFrom = candidate + 1;
        }

        return -1;
    }

    private static int FindClosingSingleAsterisk(string text, int start)
    {
        if (start >= text.Length || char.IsWhiteSpace(text[start]))
        {
            return -1;
        }

        for (int i = start; i < text.Length; i++)
        {
            if (text[i] != '*')
            {
                continue;
            }

            bool prevIsAsterisk = i > 0 && text[i - 1] == '*';
            bool nextIsAsterisk = i + 1 < text.Length && text[i + 1] == '*';
            if (prevIsAsterisk || nextIsAsterisk)
            {
                continue;
            }

            if (!char.IsWhiteSpace(text[i - 1]))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsFenceOpening(string trimmed) =>
        trimmed.StartsWith("```", StringComparison.Ordinal);

    private static bool IsFenceClosing(string trimmed) =>
        trimmed.StartsWith("```", StringComparison.Ordinal) &&
        trimmed.Trim('`').Length == 0;

    private static bool IsHorizontalRule(string trimmed)
    {
        char marker = '\0';
        int count = 0;

        foreach (char c in trimmed)
        {
            if (c == ' ' || c == '\t')
            {
                continue;
            }

            if (c is not ('-' or '*' or '_'))
            {
                return false;
            }

            if (marker == '\0')
            {
                marker = c;
            }
            else if (c != marker)
            {
                return false;
            }

            count++;
        }

        return count >= 3;
    }

    private static bool TryParseHeading(string trimmedStart, out int level, out string text)
    {
        if (trimmedStart.StartsWith("### ", StringComparison.Ordinal))
        {
            level = 3;
            text = trimmedStart[4..];
            return true;
        }

        if (trimmedStart.StartsWith("## ", StringComparison.Ordinal))
        {
            level = 2;
            text = trimmedStart[3..];
            return true;
        }

        if (trimmedStart.StartsWith("# ", StringComparison.Ordinal))
        {
            level = 1;
            text = trimmedStart[2..];
            return true;
        }

        level = 0;
        text = string.Empty;
        return false;
    }

    private static bool IsBlockquoteLine(string trimmedStart) =>
        trimmedStart.StartsWith("> ", StringComparison.Ordinal) ||
        trimmedStart.TrimEnd() == ">";

    private static bool TryParseBlockquoteLine(string trimmedStart, out string quoteText)
    {
        if (trimmedStart.StartsWith("> ", StringComparison.Ordinal))
        {
            quoteText = trimmedStart[2..].TrimEnd();
            return true;
        }

        if (trimmedStart.TrimEnd() == ">")
        {
            quoteText = string.Empty;
            return true;
        }

        quoteText = string.Empty;
        return false;
    }

    private static bool TryParseUnorderedListItem(string trimmedStart, out string itemText)
    {
        if (trimmedStart.StartsWith("- ", StringComparison.Ordinal) ||
            trimmedStart.StartsWith("* ", StringComparison.Ordinal))
        {
            itemText = trimmedStart[2..].TrimEnd();
            return true;
        }

        itemText = string.Empty;
        return false;
    }

    private static bool TryParseOrderedListItem(string trimmedStart, out string itemText)
    {
        int digits = 0;
        while (digits < trimmedStart.Length && char.IsAsciiDigit(trimmedStart[digits]))
        {
            digits++;
        }

        if (digits > 0 &&
            digits + 1 < trimmedStart.Length &&
            trimmedStart[digits] == '.' &&
            trimmedStart[digits + 1] == ' ')
        {
            itemText = trimmedStart[(digits + 2)..].TrimEnd();
            return true;
        }

        itemText = string.Empty;
        return false;
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
