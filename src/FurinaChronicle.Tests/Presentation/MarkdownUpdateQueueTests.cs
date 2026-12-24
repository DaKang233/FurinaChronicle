// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using FurinaChronicle.Markdown;

namespace FurinaChronicle.Tests.Presentation;

public sealed class MarkdownUpdateQueueTests
{
    [Fact]
    public void DeliversAndAcknowledgesFramesInOrder()
    {
        var queue = new MarkdownUpdateQueue();
        Assert.True(queue.NeedsSnapshot);
        Assert.Equal(0L, queue.Publish());
        Assert.Equal(0L, queue.Publish(dark: true));

        string update = MarkdownWebDocument.CreateUpdate("<p>合成内容</p>", []);
        long first = queue.Publish(update, snapshot: true, dark: true);
        long second = queue.Publish(bottom: true);
        Assert.False(queue.NeedsSnapshot);
        Assert.Equal(first + 1, second);
        Assert.Equal(second, queue.PublishedRevision);
        Assert.Null(queue.Read(second));
        Assert.Equal(0L, queue.AcknowledgedRevision);

        MarkdownUpdateResponse response = Assert.IsType<MarkdownUpdateResponse>(queue.Read(0));
        Assert.Equal(first, response.Revision);
        Assert.Same(response, queue.Read(0));
        using JsonDocument snapshot = JsonDocument.Parse(response.Utf8);
        Assert.Equal(first, snapshot.RootElement.GetProperty("revision").GetInt64());
        Assert.Equal(update, snapshot.RootElement.GetProperty("update").GetString());
        Assert.True(snapshot.RootElement.GetProperty("dark").GetBoolean());
        Assert.False(snapshot.RootElement.GetProperty("bottom").GetBoolean());

        MarkdownUpdateResponse control = Assert.IsType<MarkdownUpdateResponse>(queue.Read(first));
        Assert.Equal(second, control.Revision);
        Assert.Equal(first, queue.AcknowledgedRevision);
        Assert.Null(queue.Read(0));
        using JsonDocument action = JsonDocument.Parse(control.Utf8);
        Assert.Equal(JsonValueKind.Null, action.RootElement.GetProperty("update").ValueKind);
        Assert.True(action.RootElement.GetProperty("bottom").GetBoolean());
        Assert.Null(queue.Read(second));
        Assert.Equal(second, queue.AcknowledgedRevision);
    }

    [Fact]
    public void CompleteSnapshotSupersedesBacklogWithoutAcceptingSkippedAcknowledgements()
    {
        var queue = new MarkdownUpdateQueue();
        string update = MarkdownWebDocument.CreateUpdate("<p>合成内容</p>", []);
        queue.Publish(update, snapshot: true);
        for (int index = 1; index < MarkdownUpdateQueue.MaxPending; index++)
        {
            queue.Publish(bottom: true);
        }

        Assert.True(queue.NeedsSnapshot);
        long lastPending = queue.PublishedRevision;
        Assert.Equal((long)MarkdownUpdateQueue.MaxPending, lastPending);
        Assert.Equal(lastPending, queue.Publish(bottom: true));
        Assert.Throws<ArgumentNullException>(() => queue.Publish(snapshot: true));

        long replacement = queue.Publish(update, snapshot: true);
        Assert.False(queue.NeedsSnapshot);
        Assert.Equal(replacement, queue.Read(0)?.Revision);
        Assert.Null(queue.Read(lastPending));
        Assert.Equal(0L, queue.AcknowledgedRevision);
        Assert.Null(queue.Read(replacement));

        queue.Discard();
        Assert.True(queue.NeedsSnapshot);
        Assert.Equal(replacement, queue.Publish(dark: false));
        long reload = queue.Publish(update, snapshot: true);
        Assert.Equal(reload, queue.Read(replacement)?.Revision);
    }

    [Fact]
    public void OnlyPollingDocumentCanReadTheFixedUpdateEndpoint()
    {
        string html = MarkdownWebDocument.PollingHtml;
        Assert.Contains($"connect-src {MarkdownWebDocument.UpdatesUrl};", html);
        Assert.Contains($"data-updates=\"{MarkdownWebDocument.UpdatesUrl}\"", html);
        Assert.Contains("credentials: 'omit'", html);
        Assert.Contains("redirect: 'error'", html);
        Assert.Contains("document.hidden", html);
        Assert.DoesNotContain("connect-src", MarkdownWebDocument.Html);
        Assert.DoesNotContain(MarkdownWebDocument.UpdatesUrl, MarkdownWebDocument.HtmlWithLocalFont);
    }
}
