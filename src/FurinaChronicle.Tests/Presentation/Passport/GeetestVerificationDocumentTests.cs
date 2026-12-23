// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.RegularExpressions;
using FurinaChronicle.Presentation.Passport;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.Tests.Presentation.Passport;

public sealed class GeetestVerificationDocumentTests
{
    [Fact]
    public void NavigationBridgeRejectsOtherDocumentsAndReadsCompleteVersion3Proof()
    {
        var challenge = new PassportGeetestChallenge("", "sample-gt", "sample-challenge");
        var document = new GeetestVerificationDocument(challenge);
        var anotherDocument = new GeetestVerificationDocument(challenge);
        Assert.Contains("product: 'popup'", document.Html);
        Assert.DoesNotContain("window.chrome.webview.postMessage", document.Html);
        Assert.False(document.TryReadNavigation("https://example.invalid/", out _));
        Assert.Equal(GeetestVerificationMessageKind.Ready, ReadNavigation(document, Message(document, "ready")).Kind);
        Assert.Equal(GeetestVerificationMessageKind.Failed, ReadNavigation(document, Message(document, "failed")).Kind);
        string answer = Message(document, "completed", new
        {
            geetest_challenge = "sample-challenge",
            geetest_validate = "sample-validate",
            geetest_seccode = "sample-seccode",
        });
        Assert.Equal(GeetestVerificationMessageKind.Invalid, ReadNavigation(anotherDocument, answer).Kind);
        var completed = ReadNavigation(document, answer);
        Assert.Equal(GeetestVerificationMessageKind.Completed, completed.Kind);
        Assert.Equal(new PassportGeetestResult("sample-challenge", "sample-validate", "sample-seccode"),
            completed.Result);
    }

    [Fact]
    public void WebMessageBridgeRequiresAllVersion4FieldsAndPreservesTheProofObject()
    {
        var document = new GeetestVerificationDocument(
            new PassportGeetestChallenge("", "", "", CaptchaId: "sample-id"), useWebMessage: true);
        Assert.Contains("window.chrome.webview.postMessage", document.Html);
        Assert.DoesNotContain("furinachronicle-geetest://", document.Html);
        var proof = new
        {
            lot_number = "sample-lot",
            captcha_output = "sample-output",
            pass_token = "sample-token",
            gen_time = "sample-time",
        };
        var completed = document.ReadMessage(Message(document, "completed", proof));
        Assert.Equal(GeetestVerificationMessageKind.Completed, completed.Kind);
        Assert.Equal(JsonSerializer.Serialize(proof), completed.Result!.Payload);
        Assert.Equal(GeetestVerificationMessageKind.Failed,
            document.ReadMessage(Message(document, "completed", new { proof.lot_number })).Kind);
        Assert.Equal(GeetestVerificationMessageKind.Invalid, document.ReadMessage("[]").Kind);
    }

    [Theory]
    [InlineData("https://www.geetest.com/policy", true)]
    [InlineData("http://www.geetest.com/policy", false)]
    [InlineData("https://geetest.com.example.invalid/policy", false)]
    [InlineData("https://www.geetest.com:444/policy", false)]
    public void BrowserPageUsesOnlyTheProvidersHttpsOrigin(string url, bool allowed) =>
        Assert.Equal(allowed, GeetestVerificationDocument.IsProviderPage(url));

    private static GeetestVerificationMessage ReadNavigation(GeetestVerificationDocument document, string json)
    {
        string url = "furinachronicle-geetest://message/" + Uri.EscapeDataString(json);
        Assert.True(document.TryReadNavigation(url, out var message));
        return message;
    }

    private static string Message(GeetestVerificationDocument document, string kind, object? proof = null)
    {
        var nonce = Regex.Match(document.Html, "const nonce = \"([a-f0-9]{32})\";");
        Assert.True(nonce.Success);
        return JsonSerializer.Serialize(new { nonce = nonce.Groups[1].Value, kind, proof });
    }
}
