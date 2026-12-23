// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.Presentation.Passport;

public enum GeetestVerificationMessageKind { Invalid, Ready, Failed, Completed }

public readonly record struct GeetestVerificationMessage(
    GeetestVerificationMessageKind Kind, PassportGeetestResult? Result = null);

public sealed class GeetestVerificationDocument
{
    private const string CallbackScheme = "furinachronicle-geetest";
    private const int MaxMessageLength = 32 * 1024;
    private readonly string nonce = Guid.NewGuid().ToString("N");
    private readonly bool version4;

    public GeetestVerificationDocument(PassportGeetestChallenge challenge, bool useWebMessage = false)
    {
        version4 = challenge.IsVersion4;
        Html = CreateHtml(challenge, useWebMessage);
    }

    public string Html { get; }

    public static bool IsProviderPage(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        (uri.Host.Equals("geetest.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".geetest.com", StringComparison.OrdinalIgnoreCase));

    public bool TryReadNavigation(string? url, out GeetestVerificationMessage message)
    {
        message = default;
        if (url?.StartsWith(CallbackScheme + ":", StringComparison.OrdinalIgnoreCase) != true)
            return false;

        if (url.Length <= MaxMessageLength * 3 &&
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host == "message" &&
            uri.UserInfo.Length == 0 && uri.IsDefaultPort && uri.Query.Length == 0 && uri.Fragment.Length == 0)
            message = ReadMessage(Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')));
        return true;
    }

    public GeetestVerificationMessage ReadMessage(string json)
    {
        if (json.Length > MaxMessageLength) return default;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || ReadText(root, "nonce") != nonce)
                return default;
            return ReadText(root, "kind") switch
            {
                "ready" => new(GeetestVerificationMessageKind.Ready),
                "failed" => new(GeetestVerificationMessageKind.Failed),
                "completed" when root.TryGetProperty("proof", out var proof) &&
                    proof.ValueKind == JsonValueKind.Object && ReadProof(proof) is { } result =>
                    new(GeetestVerificationMessageKind.Completed, result),
                "completed" => new(GeetestVerificationMessageKind.Failed),
                _ => default,
            };
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private PassportGeetestResult? ReadProof(JsonElement proof)
    {
        if (version4)
            return ReadText(proof, "lot_number") is not null && ReadText(proof, "captcha_output") is not null &&
                ReadText(proof, "pass_token") is not null && ReadText(proof, "gen_time") is not null
                ? new(string.Empty, string.Empty, Payload: proof.GetRawText())
                : null;

        return ReadText(proof, "geetest_challenge") is { } challenge &&
            ReadText(proof, "geetest_validate") is { } validate &&
            ReadText(proof, "geetest_seccode") is { } seccode
            ? new(challenge, validate, seccode)
            : null;
    }

    private static string? ReadText(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
            value.GetString() is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    private string CreateHtml(PassportGeetestChallenge challenge, bool useWebMessage)
    {
        string options = version4
            ? $$"""
                {
                    captchaId: {{ScriptString(challenge.CaptchaId)}},
                    riskType: {{ScriptString(challenge.RiskType)}},
                    userInfo: JSON.stringify({ session_id: {{ScriptString(challenge.SessionId)}} }),
                    protocol: 'https://', https: true, product: 'popup'
                }
                """
            : $$"""
                {
                    gt: {{ScriptString(challenge.Gt)}},
                    challenge: {{ScriptString(challenge.Challenge)}},
                    api_server: {{ScriptString(challenge.IsOversea ? "api-na.geetest.com" : "api.geetest.com")}},
                    new_captcha: true, offline: false,
                    protocol: 'https://', https: true, product: 'popup'
                }
                """;
        string loader = version4 ? "https://static.geetest.com/v4/gt4.js" :
            "https://static.geetest.com/static/js/gt.0.5.0.js";
        string send = useWebMessage ? "window.chrome.webview.postMessage(message);" :
            $"location.href = '{CallbackScheme}://message/' + encodeURIComponent(JSON.stringify(message));";
        return $$"""
            <!doctype html>
            <html>
            <head>
                <meta charset="utf-8">
                <meta name="viewport" content="width=device-width,initial-scale=1">
                <style>
                    body { color-scheme: light dark; font: 1rem system-ui, sans-serif; margin: 0; }
                    main { box-sizing: border-box; min-height: 100vh; display: grid; place-content: center; padding: 1rem; }
                    #captcha { display: flex; justify-content: center; }
                </style>
            </head>
            <body>
                <main><div id="captcha"></div></main>
                <script>
                    const nonce = {{ScriptString(nonce)}};
                    function send(kind, proof) {
                        const message = { nonce, kind, proof };
                        {{send}}
                    }
                    function failed() {
                        clearTimeout(timer);
                        send('failed');
                    }
                    const timer = setTimeout(failed, 20000);
                    const loader = document.createElement('script');
                    loader.src = '{{loader}}';
                    loader.onerror = failed;
                    loader.onload = () => {
                        try {
                            const init = window.{{(version4 ? "initGeetest4" : "initGeetest")}};
                            const options = {{options}};
                            options.onError = failed;
                            if (options.riskType === null) delete options.riskType;
                            init(options, captcha => {
                                captcha.onError(failed);
                                captcha.onReady(() => {
                                    clearTimeout(timer);
                                    send('ready');
                                });
                                captcha.onSuccess(() => send('completed', captcha.getValidate()));
                                captcha.appendTo('#captcha');
                            });
                        } catch {
                            failed();
                        }
                    };
                    document.head.appendChild(loader);
                </script>
            </body>
            </html>
            """;
    }

    private static string ScriptString(string? value) =>
        value is null ? "null" : $"\"{JsonEncodedText.Encode(value)}\"";
}
