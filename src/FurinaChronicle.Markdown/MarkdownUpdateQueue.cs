// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;

namespace FurinaChronicle.Markdown;

public sealed record MarkdownUpdateResponse(long Revision, ReadOnlyMemory<byte> Utf8);

/// <summary>Holds ordered Markdown updates for one browser document.</summary>
public sealed class MarkdownUpdateQueue
{
    public const int MaxPending = 32;

    private readonly object gate = new();
    private readonly Queue<MarkdownUpdateResponse> pending = new();
    private long publishedRevision;
    private long deliveredRevision;
    private long acknowledgedRevision;
    private bool snapshotRequired = true;

    public bool NeedsSnapshot
    {
        get
        {
            lock (gate)
            {
                return snapshotRequired || pending.Count >= MaxPending;
            }
        }
    }

    public long PublishedRevision
    {
        get
        {
            lock (gate)
            {
                return publishedRevision;
            }
        }
    }

    public long AcknowledgedRevision
    {
        get
        {
            lock (gate)
            {
                return acknowledgedRevision;
            }
        }
    }

    /// <summary>
    /// Publishes an update or a browser control action. A complete snapshot supersedes the backlog.
    /// An empty call returns the current revision. Once a snapshot is required, an incremental call
    /// leaves the revision unchanged until a complete snapshot is published.
    /// </summary>
    public long Publish(string? update = null, bool snapshot = false, bool? dark = null, bool bottom = false)
    {
        if (snapshot)
        {
            ArgumentException.ThrowIfNullOrEmpty(update);
        }

        lock (gate)
        {
            if (update is null && dark is null && !bottom)
            {
                return publishedRevision;
            }

            if (!snapshot && (snapshotRequired || pending.Count >= MaxPending))
            {
                snapshotRequired = true;
                return publishedRevision;
            }

            long revision = checked(publishedRevision + 1);
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(
                new MarkdownQueuedUpdate(revision, update, dark, bottom),
                MarkdownJsonContext.Default.MarkdownQueuedUpdate);
            if (snapshot)
            {
                pending.Clear();
                snapshotRequired = false;
            }

            pending.Enqueue(new MarkdownUpdateResponse(revision, bytes));
            publishedRevision = revision;
            return revision;
        }
    }

    /// <summary>
    /// Acknowledges frames already sent to this browser and returns its next pending frame, if any.
    /// An invalid acknowledgement leaves the queue untouched.
    /// </summary>
    public MarkdownUpdateResponse? Read(long after)
    {
        lock (gate)
        {
            if (after != acknowledgedRevision && after != deliveredRevision)
            {
                return null;
            }

            acknowledgedRevision = after;
            while (pending.TryPeek(out MarkdownUpdateResponse? entry) && entry.Revision <= after)
            {
                pending.Dequeue();
            }

            if (!pending.TryPeek(out MarkdownUpdateResponse? next))
            {
                return null;
            }

            deliveredRevision = Math.Max(deliveredRevision, next.Revision);
            return next;
        }
    }

    /// <summary>Clears outstanding frames and requires a complete snapshot for this browser.</summary>
    public void Discard()
    {
        lock (gate)
        {
            pending.Clear();
            snapshotRequired = true;
        }
    }
}

internal sealed record MarkdownQueuedUpdate(long Revision, string? Update, bool? Dark, bool Bottom);
