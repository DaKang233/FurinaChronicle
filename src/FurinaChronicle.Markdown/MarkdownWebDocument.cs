// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Serialization;

namespace FurinaChronicle.Markdown;

public sealed record MarkdownWebPatch(string Id, string Html);

public static class MarkdownWebDocument
{
    public const string BaseUrl = "https://markdown.furinachronicle.invalid/";
    public const string ActionPrefix = BaseUrl + "action/";
    public const string LocalFontUrl = BaseUrl + "fonts/interface.ttf";
    public const string UpdatesUrl = BaseUrl + "updates";
    public const string ScrollToBottomScript = "window.furinaMarkdown.bottom();";
    private const int ScriptChunkSize = 32 * 1024;
    private static readonly Lazy<string> Document = new(() => CreateHtml(localFont: false));
    private static readonly Lazy<string> DocumentWithLocalFont = new(() => CreateHtml(localFont: true));
    private static readonly Lazy<string> DocumentWithPolling = new(() => CreateHtml(localFont: false, polling: true));

    public static string Html => Document.Value;

    public static string HtmlWithLocalFont => DocumentWithLocalFont.Value;

    public static string PollingHtml => DocumentWithPolling.Value;

    public static string ThemeScript(bool dark) =>
        dark ? "window.furinaMarkdown.theme('dark');" : "window.furinaMarkdown.theme('light');";

    public static bool IsActionUri(Uri uri) =>
        uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
        uri.IdnHost == "markdown.furinachronicle.invalid" && uri.UserInfo.Length == 0 &&
        uri.AbsolutePath.StartsWith("/action/", StringComparison.Ordinal);

    public static string CreateUpdate(
        string? content,
        IReadOnlyList<MarkdownWebPatch> patches,
        bool resetScroll = false,
        bool prepend = false) =>
        JsonSerializer.Serialize(new MarkdownWebUpdate(content, patches, resetScroll, prepend),
            MarkdownJsonContext.Default.MarkdownWebUpdate);

    public static IEnumerable<string> UpdateScripts(string payload)
    {
        ArgumentException.ThrowIfNullOrEmpty(payload);

        for (int offset = 0; offset < payload.Length;)
        {
            int length = Math.Min(ScriptChunkSize, payload.Length - offset);
            if (offset + length < payload.Length && char.IsHighSurrogate(payload[offset + length - 1]))
            {
                length--;
            }

            string data = JsonSerializer.Serialize(payload.Substring(offset, length), MarkdownJsonContext.Default.String);
            string start = offset == 0 ? "true" : "false";
            offset += length;
            string end = offset == payload.Length ? "true" : "false";
            yield return $"window.furinaMarkdown.receive({data},{start},{end});";
        }
    }

    private static string CreateHtml(bool localFont, bool polling = false)
    {
        string nonce = Guid.NewGuid().ToString("N");
        string fontSources = localFont ? "data: " + LocalFontUrl : "data:";
        string fontStyle = localFont
            ? $$"""
                @font-face {
                    font-family: "Furina Interface";
                    src: url("{{LocalFontUrl}}") format("truetype");
                    font-weight: 100 900;
                    font-display: swap;
                }
                :root { font-family: "Furina Interface", system-ui, sans-serif; }
                """
            : "";
        string connectPolicy = polling ? $" connect-src {UpdatesUrl};" : "";
        string pollingScript = polling
            ? $"""<script nonce="{nonce}" data-updates="{UpdatesUrl}">{ReadAsset("MarkdownPolling.js")}</script>"""
            : "";
        return $$"""
            <!doctype html>
            <html>
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'nonce-{{nonce}}'; style-src 'unsafe-inline'; font-src {{fontSources}}; base-uri 'none'; form-action 'none';{{connectPolicy}}">
            <title>Markdown</title>
            <style>{{KaTeXAssets.Style}}
            {{ReadAsset("Markdown.css")}}
            {{fontStyle}}</style>
            </head>
            <body>
            <main id="document"></main>
            <script nonce="{{nonce}}">{{KaTeXAssets.Script}}</script>
            <script nonce="{{nonce}}">{{ReadAsset("Markdown.js")}}</script>
            {{pollingScript}}
            </body>
            </html>
            """;
    }

    private static string ReadAsset(string name)
    {
        using Stream stream = typeof(MarkdownWebDocument).Assembly.GetManifestResourceStream(
            $"FurinaChronicle.Markdown.Assets.{name}") ??
            throw new InvalidOperationException($"Missing Markdown asset {name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

internal sealed record MarkdownWebUpdate(
    string? Content, IReadOnlyList<MarkdownWebPatch> Patches, bool ResetScroll, bool Prepend);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MarkdownWebUpdate))]
[JsonSerializable(typeof(MarkdownQueuedUpdate))]
[JsonSerializable(typeof(string))]
internal sealed partial class MarkdownJsonContext : JsonSerializerContext;
