// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Extensions.Mathematics;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace FurinaChronicle.Markdown;

public sealed record MarkdownRenderResult(string Html, IReadOnlyList<string> CodeBlocks);

public static class MarkdownHtml
{
    private static readonly MarkdownPipeline Pipeline = CreatePipeline();

    public static MarkdownRenderResult Render(
        string markdown,
        Func<int, string>? codeCopyUrl = null,
        string copyCodeLabel = "Copy code")
    {
        ArgumentNullException.ThrowIfNull(markdown);

        var code = new List<string>();
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        var renderer = new HtmlRenderer(output);
        Pipeline.Setup(renderer);
        renderer.ObjectRenderers.Insert(0, new DisplayMathRenderer());
        renderer.ObjectRenderers.Insert(1, new InlineMathRenderer());
        renderer.ObjectRenderers.Insert(2, new CodeRenderer(code, codeCopyUrl, copyCodeLabel));
        renderer.ObjectRenderers.Insert(3, new InertLinkRenderer());
        renderer.ObjectRenderers.Insert(4, new InertAutolinkRenderer());
        renderer.Render(Markdig.Markdown.Parse(markdown, Pipeline));
        return new(output.ToString(), code.AsReadOnly());
    }

    private static MarkdownPipeline CreatePipeline()
    {
        var builder = new MarkdownPipelineBuilder()
            .DisableHtml()
            .UsePipeTables()
            .UseTaskLists()
            .UseFootnotes()
            .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough);
        builder.BlockParsers.Insert(0, new BracketMathBlockParser());
        builder.BlockParsers.Insert(1, new MathBlockParser());
        builder.InlineParsers.Insert(0, new LatexInlineParser());
        return builder.Build();
    }

    private sealed class DisplayMathRenderer : HtmlObjectRenderer<MathBlock>
    {
        protected override void Write(HtmlRenderer renderer, MathBlock block)
        {
            renderer.EnsureLine();
            if (block.ClosingFencedCharCount == 0)
            {
                renderer.Write("<pre>").WriteLine(block.FencedChar == '\\' ? "\\[" : "$$");
                renderer.WriteLeafRawLines(block, true, true);
                renderer.WriteLine("</pre>");
                return;
            }

            renderer.Write("<div class=\"math-display\" data-math=\"display\">");
            renderer.WriteLeafRawLines(block, true, true);
            renderer.WriteLine("</div>");
        }
    }

    private sealed class InlineMathRenderer : HtmlObjectRenderer<MathInline>
    {
        protected override void Write(HtmlRenderer renderer, MathInline math)
        {
            renderer.Write(math.DelimiterCount == 2
                ? "<span class=\"math-display\" data-math=\"display\">"
                : "<span class=\"math-inline\" data-math=\"inline\">");
            renderer.WriteEscape(ref math.Content);
            renderer.Write("</span>");
        }
    }

    private sealed class CodeRenderer(
        List<string> blocks,
        Func<int, string>? copyUrl,
        string label) : CodeBlockRenderer
    {
        protected override void Write(HtmlRenderer renderer, CodeBlock block)
        {
            int index = blocks.Count;
            blocks.Add(block.Lines.ToString());
            if (copyUrl is null)
            {
                base.Write(renderer, block);
                return;
            }

            string destination = copyUrl(index);
            if (!Uri.TryCreate(destination, UriKind.Absolute, out Uri? uri) ||
                !MarkdownWebDocument.IsActionUri(uri))
            {
                throw new ArgumentException("Code copy links must target the local Markdown document.");
            }

            renderer.EnsureLine().WriteLine("<div class=\"code-block\">");
            renderer.Write("<a class=\"markdown-action code-copy\" href=\"")
                .WriteEscape(destination).Write("\">").WriteEscape(label).WriteLine("</a>");
            base.Write(renderer, block);
            renderer.WriteLine("</div>");
        }
    }

    private sealed class InertLinkRenderer : HtmlObjectRenderer<LinkInline>
    {
        protected override void Write(HtmlRenderer renderer, LinkInline link)
        {
            renderer.Write(link.IsImage ? "<span class=\"markdown-image-text\"" : "<span class=\"markdown-link-text\"");
            WriteDestinationHint(renderer, link.IsImage ? null : link.Url);
            renderer.Write(">");
            renderer.WriteChildren(link);
            renderer.Write("</span>");
        }
    }

    private sealed class InertAutolinkRenderer : HtmlObjectRenderer<AutolinkInline>
    {
        protected override void Write(HtmlRenderer renderer, AutolinkInline link) =>
            renderer.Write("<span class=\"markdown-link-text\">").WriteEscape(link.Url).Write("</span>");
    }

    private static void WriteDestinationHint(HtmlRenderer renderer, string? destination)
    {
        if (Uri.TryCreate(destination, UriKind.Absolute, out Uri? uri) &&
            uri.Scheme is "http" or "https" && !MarkdownWebDocument.IsActionUri(uri))
        {
            renderer.Write(" title=\"").WriteEscape(destination).Write("\"");
        }
    }
}
