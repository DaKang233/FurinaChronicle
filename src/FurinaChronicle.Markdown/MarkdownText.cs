// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.RegularExpressions;

namespace FurinaChronicle.Markdown;

public sealed record MarkdownTextBlock(string Text, bool Code = false, int Heading = 0);

public static class MarkdownText
{
    private static readonly Regex InlinePattern = new(
        @"(\*\*[^*]+\*\*|`[^`]+`)",
        RegexOptions.NonBacktracking,
        TimeSpan.FromMilliseconds(200));

    public static IReadOnlyList<MarkdownTextBlock> Parse(string text)
    {
        var blocks = new List<MarkdownTextBlock>();
        var code = new StringBuilder();
        bool fenced = false;
        foreach (string line in text.Replace("\r", "").Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                if (fenced)
                {
                    blocks.Add(new(code.ToString(), Code: true));
                    code.Clear();
                }

                fenced = !fenced;
                continue;
            }

            if (fenced)
            {
                code.AppendLine(line);
                continue;
            }

            if (line.Length == 0)
            {
                continue;
            }

            int heading = line.TakeWhile(character => character == '#').Count();
            string content = heading is > 0 and <= 6 ? line[heading..].TrimStart()
                : line.StartsWith("- ", StringComparison.Ordinal) ? "• " + line[2..]
                : line;
            blocks.Add(new(content, Heading: heading));
        }

        if (fenced)
        {
            blocks.Add(new(code.ToString(), Code: true));
        }

        return blocks;
    }

    public static IEnumerable<(string Text, bool Bold, bool Code)> Inline(string text)
    {
        foreach (string part in InlinePattern.Split(text))
        {
            if (part.Length > 4 && part.StartsWith("**", StringComparison.Ordinal) &&
                part.EndsWith("**", StringComparison.Ordinal))
            {
                yield return (part[2..^2], true, false);
            }
            else if (part.Length > 2 && part.StartsWith('`') && part.EndsWith('`'))
            {
                yield return (part[1..^1], false, true);
            }
            else
            {
                yield return (part, false, false);
            }
        }
    }
}
