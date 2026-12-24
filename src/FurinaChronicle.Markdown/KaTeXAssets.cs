// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.RegularExpressions;

namespace FurinaChronicle.Markdown;

internal static partial class KaTeXAssets
{
    private const string ResourcePrefix = "FurinaChronicle.Markdown.Assets.KaTeX.";
    private static readonly Lazy<string> EmbeddedStyle = new(CreateStyle);
    private static readonly Lazy<string> EmbeddedScript = new(() => ReadText("katex.min.js"));

    internal static string Style => EmbeddedStyle.Value;

    internal static string Script => EmbeddedScript.Value;

    private static string CreateStyle()
    {
        string css = FontSources().Replace(ReadText("katex.min.css"), match =>
        {
            using Stream font = OpenResource($"fonts.{match.Groups["font"].Value}");
            using var bytes = new MemoryStream();
            font.CopyTo(bytes);
            return $"url(data:font/woff2;base64,{Convert.ToBase64String(bytes.ToArray())}) format(\"woff2\")";
        });
        if (css.Contains("url(fonts/", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The bundled KaTeX stylesheet has an unresolved font source.");
        }

        return css;
    }

    private static string ReadText(string name)
    {
        using var reader = new StreamReader(OpenResource(name));
        return reader.ReadToEnd();
    }

    private static Stream OpenResource(string name) =>
        typeof(KaTeXAssets).Assembly.GetManifestResourceStream(ResourcePrefix + name) ??
        throw new InvalidOperationException($"Missing bundled KaTeX resource '{name}'.");

    [GeneratedRegex(
        """url\(fonts/(?<font>[\w-]+\.woff2)\) format\("woff2"\),url\(fonts/[^)]+\) format\("woff"\),url\(fonts/[^)]+\) format\("truetype"\)""",
        RegexOptions.CultureInvariant)]
    private static partial Regex FontSources();
}
