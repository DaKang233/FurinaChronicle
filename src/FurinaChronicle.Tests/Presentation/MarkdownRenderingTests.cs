// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.Json;
using FurinaChronicle.Markdown;

namespace FurinaChronicle.Tests.Presentation;

public sealed class MarkdownRenderingTests
{
    [Fact]
    public void RendersTypicalChatMarkupWithMixedFormattedTableCells()
    {
        const string source = """
            ## 对比

            > 这段有 *强调*、**重点** 和 ~~旧值~~。

            | 项目 | 数值 |
            | --- | ---: |
            | **概率** | $\frac{1}{2}$ |
            | 说明 | `foo` |

            1. 第一项
                - 嵌套
            2. 第二项

            - [x] 已核对

            引用[^a]。

            [^a]: 附注。
            """;

        string html = MarkdownHtml.Render(source).Html;
        Assert.Contains("<h2>", html);
        Assert.Contains("<blockquote>", html);
        Assert.Contains("<em>", html);
        Assert.Contains("<strong>", html);
        Assert.Contains("<del>", html);
        Assert.Contains("<table>", html);
        Assert.Contains("<th style=\"text-align: right;\">", html);
        Assert.Contains("<code>foo</code>", html);
        Assert.Contains("data-math=\"inline\">\\frac{1}{2}", html);
        Assert.Contains("<ol>", html);
        Assert.Contains("<ul>", html);
        Assert.Contains("type=\"checkbox\"", html);
        Assert.Contains("footnote", html);
    }

    [Fact]
    public void RendersDollarAndBracketDelimitersInChineseProseAndBlocks()
    {
        const string source = """
            概率为$p=\frac{1}{2}$，另有\(\alpha+\beta\)。

            $$
            \sum_{n=1}^{3} n = 6
            $$

            \[
            \begin{aligned}
            x &= 1 \\

            y &= 2
            \end{aligned}
            \]

            等式：$$a^2+b^2=c^2$$。
            """;

        string html = MarkdownHtml.Render(source).Html;
        Assert.Contains("data-math=\"inline\">p=\\frac{1}{2}", html);
        Assert.Contains("data-math=\"inline\">\\alpha+\\beta", html);
        Assert.Contains("data-math=\"display\">\\sum_", html);
        Assert.Contains("data-math=\"display\">\\begin{aligned}", html);
        Assert.Contains("y &amp;= 2", html);
        Assert.Contains("data-math=\"display\">a^2+b^2=c^2", html);
    }

    [Fact]
    public void CodeStaysLiteralAndCurrencyIsNotTypeset()
    {
        const string source = """
            Pricing is $5 and $10, costs \$12. Inline code: `$x$`.

            ~~~tex
            \[ \frac{1}{2} \]
            $x$
            ~~~
            """;
        MarkdownRenderResult result = MarkdownHtml.Render(
            source,
            index => MarkdownWebDocument.ActionPrefix + "copy/" + index,
            "复制代码");

        Assert.Contains("$5 and $10, costs $12", result.Html);
        Assert.Contains("<code>$x$</code>", result.Html);
        Assert.DoesNotContain("data-math=", result.Html);
        Assert.Contains("复制代码", result.Html);
        Assert.Equal("\\[ \\frac{1}{2} \\]\n$x$", Assert.Single(result.CodeBlocks).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void UserContentCreatesNoBrowserResourcesOrActionLinks()
    {
        string source = $$"""
            <img src="https://example.com/picture">
            <script>example()</script>

            ![image caption](https://example.com/picture)
            [unsafe protocol](javascript:example)
            [bridge tag]({{MarkdownWebDocument.ActionPrefix}}copy/0)
            <https://example.com/>
            """;

        string html = MarkdownHtml.Render(source).Html;
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("href=", html);
        Assert.Contains("image caption", html);
        Assert.Contains("https://example.com/", html);
    }

    [Fact]
    public void WebDocumentFitsBothHostsAndTransportsLongUpdatesAsData()
    {
        string document = MarkdownWebDocument.Html;
        Assert.InRange(Encoding.UTF8.GetByteCount(document), 300_000, 1_000_000);
        Assert.Contains("default-src 'none'", document);
        Assert.Contains("data:font/woff2;base64,", document);
        Assert.DoesNotContain(MarkdownWebDocument.LocalFontUrl, document);
        Assert.Contains("font-src data: " + MarkdownWebDocument.LocalFontUrl, MarkdownWebDocument.HtmlWithLocalFont);
        Assert.Contains("maxExpand: 1000", document);
        Assert.Contains("trust: false", document);

        string payload = MarkdownWebDocument.CreateUpdate(
            string.Concat(Enumerable.Repeat("你好 🧮 &#39; </script>", 10_000)), []);
        var reconstructed = new StringBuilder();
        const string wrapper = "window.furinaMarkdown.receive(";
        string[] scripts = MarkdownWebDocument.UpdateScripts(payload).ToArray();
        Assert.True(scripts.Length > 1);
        for (int index = 0; index < scripts.Length; index++)
        {
            string script = scripts[index];
            Assert.StartsWith(wrapper, script);
            Assert.DoesNotContain("</script>", script);
            using var arguments = JsonDocument.Parse("[" + script[wrapper.Length..^2] + "]");
            reconstructed.Append(arguments.RootElement[0].GetString());
            Assert.Equal(index == 0, arguments.RootElement[1].GetBoolean());
            Assert.Equal(index == scripts.Length - 1, arguments.RootElement[2].GetBoolean());
        }
        Assert.Equal(payload, reconstructed.ToString());
    }
}
