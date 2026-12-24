// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using Markdig.Extensions.Mathematics;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Syntax;

namespace FurinaChronicle.Markdown;

internal sealed class LatexInlineParser : InlineParser
{
    private const int MaximumLength = 8192;

    public LatexInlineParser() => OpeningCharacters = ['$', '\\'];

    public override bool Match(InlineProcessor processor, ref StringSlice slice)
    {
        ReadOnlySpan<char> input = slice.AsSpan();
        if (input.Length < 3)
        {
            return false;
        }

        bool dollar = input[0] == '$';
        int delimiterLength = dollar && input[1] != '$' ? 1 : 2;
        bool display = delimiterLength == 2 && (dollar || input[1] == '[');
        if ((!dollar && input[1] is not ('[' or '(')) ||
            (dollar && (input[delimiterLength] == '$' ||
                (delimiterLength == 1 && char.IsWhiteSpace(input[delimiterLength])))))
        {
            return false;
        }

        int closing = FindClose(input, delimiterLength, dollar, display);
        if (closing <= delimiterLength ||
            (dollar && delimiterLength == 1 && char.IsWhiteSpace(input[closing - 1])) ||
            input[delimiterLength..closing].Trim().IsEmpty)
        {
            return false;
        }

        int start = slice.Start;
        int end = start + closing + delimiterLength;
        int position = processor.GetSourcePosition(start, out int line, out int column);
        processor.Inline = new MathInline
        {
            Line = line,
            Column = column,
            Span = new SourceSpan(position, processor.GetSourcePosition(end - 1)),
            DelimiterCount = display ? 2 : 1,
            Content = new StringSlice(slice.Text, start + delimiterLength, start + closing - 1),
        };
        slice.Start = end;
        return true;
    }

    private static int FindClose(ReadOnlySpan<char> input, int width, bool dollar, bool display)
    {
        int end = Math.Min(input.Length, MaximumLength + width);
        for (int i = width; i < end; i++)
        {
            char current = input[i];
            char next = i + 1 < input.Length ? input[i + 1] : '\0';
            if (!display && (current is '\r' or '\n' || (dollar && current == '`')))
            {
                return -1;
            }
            if (current == '\\')
            {
                if (!dollar && next == (display ? ']' : ')'))
                {
                    return i;
                }
                i++;
            }
            else if (dollar && current == '$')
            {
                if (width == 2)
                {
                    if (next == '$')
                    {
                        return i;
                    }
                }
                else
                {
                    return next != '$' && !char.IsAsciiDigit(next) ? i : -1;
                }
            }
        }
        return -1;
    }
}

internal sealed class BracketMathBlockParser : BlockParser
{
    public BracketMathBlockParser() => OpeningCharacters = ['\\'];

    public override BlockState TryOpen(BlockProcessor processor)
    {
        if (processor.IsCodeIndent || !processor.Line.AsSpan().Trim().SequenceEqual(@"\["))
        {
            return BlockState.None;
        }

        processor.NewBlocks.Push(new MathBlock(this)
        {
            Column = processor.Column,
            FencedChar = '\\',
            OpeningFencedCharCount = 2,
            Span = new SourceSpan(processor.Start, processor.Line.End),
        });
        return BlockState.ContinueDiscard;
    }

    public override BlockState TryContinue(BlockProcessor processor, Block block)
    {
        block.UpdateSpanEnd(processor.Line.End);
        if (!processor.Line.AsSpan().Trim().SequenceEqual(@"\]"))
        {
            return BlockState.Continue;
        }

        ((MathBlock)block).ClosingFencedCharCount = 2;
        return BlockState.BreakDiscard;
    }
}
