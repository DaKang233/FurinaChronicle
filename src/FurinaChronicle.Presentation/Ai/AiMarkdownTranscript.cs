// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Net;
using System.Text;
using FurinaChronicle.Markdown;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Ai;

namespace FurinaChronicle.Presentation.Ai;

public enum AiTranscriptActionKind
{
    LoadEarlier,
    CopyQuestion,
    CopyAnswer,
    CopyCode,
    Edit,
    OpenAttachment,
}

public sealed record AiTranscriptAction(
    AiTranscriptActionKind Kind, Guid TurnId = default, string? Text = null, AiAttachment? Attachment = null);

public sealed class AiMarkdownTranscript
{
    private readonly int pageSize;
    private Guid conversationId;
    private int requestedCount;
    private string? userDisplayName;
    private string? language;
    private bool rebuild = true;
    private bool prepend;
    private bool earlierAvailable;
    private Guid[] visibleTurns = [];
    private Dictionary<Guid, RenderedTurn> renderedTurns = [];

    public AiMarkdownTranscript(int pageSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        this.pageSize = pageSize;
        requestedCount = pageSize;
    }

    public void Invalidate() => rebuild = true;

    public void ShowEarlier()
    {
        requestedCount += pageSize;
        prepend = true;
        rebuild = true;
    }

    public string? Update(AiAnalysisSession session)
    {
        bool switched = conversationId != session.ConversationId;
        if (switched)
        {
            conversationId = session.ConversationId;
            requestedCount = pageSize;
            renderedTurns.Clear();
            prepend = false;
        }

        string name = session.Preferences.UserDisplayName;
        string culture = CultureInfo.CurrentUICulture.Name;
        AiAnalysisTurn[] turns = session.Turns.TakeLast(requestedCount).ToArray();
        Guid[] ids = turns.Select(turn => turn.Id).ToArray();
        bool hasEarlier = session.Turns.Count > turns.Length;
        bool languageChanged = language != culture;
        bool full = rebuild || switched || name != userDisplayName || languageChanged ||
            hasEarlier != earlierAvailable || !ids.AsSpan().SequenceEqual(visibleTurns);
        StringBuilder? content = full ? new StringBuilder() : null;
        if (content is not null && hasEarlier)
        {
            content.Append("<div class=\"message-actions\">");
            AppendAction(content, ActionUrl("earlier"), AppLanguage.Text("Load earlier messages"));
            content.Append("</div>");
        }

        var next = new Dictionary<Guid, RenderedTurn>(turns.Length);
        var patches = new List<MarkdownWebPatch>();
        foreach (AiAnalysisTurn turn in turns)
        {
            string elementId = "turn-" + turn.Id.ToString("N");
            renderedTurns.TryGetValue(turn.Id, out RenderedTurn? previous);
            bool answerChanged = previous?.Answer != turn.Answer || languageChanged;
            string status = previous?.SourceStatus == turn.Status && !languageChanged
                ? previous.Status : AiConversationText.Status(turn.Status);
            MarkdownRenderResult answer = answerChanged
                ? MarkdownHtml.Render(turn.Answer,
                    code => ActionUrl("copy-code", turn.Id, code.ToString(CultureInfo.InvariantCulture)),
                    AppLanguage.Text("Copy code"))
                : previous!.Render;
            next.Add(turn.Id, new RenderedTurn(turn.Answer, turn.Status, status, answer));

            if (content is not null)
            {
                AppendTurn(content, name, turn, elementId, answer.Html, status);
            }
            else
            {
                if (answerChanged)
                {
                    patches.Add(new(elementId + "-answer", answer.Html));
                }
                if (previous?.Status != status)
                {
                    patches.Add(new(elementId + "-status", Escape(status)));
                }
            }
        }

        string? payload = content is not null || patches.Count > 0
            ? MarkdownWebDocument.CreateUpdate(content?.ToString(), patches, switched, prepend)
            : null;
        visibleTurns = ids;
        renderedTurns = next;
        userDisplayName = name;
        language = culture;
        earlierAvailable = hasEarlier;
        rebuild = false;
        prepend = false;
        return payload;
    }

    public AiTranscriptAction? Resolve(Uri uri, AiAnalysisSession session)
    {
        if (!MarkdownWebDocument.IsActionUri(uri) || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            return null;
        }

        string[] path = uri.AbsolutePath.Split('/');
        if (path.Length < 4 || !Guid.TryParseExact(path[3], "N", out Guid chatId) ||
            chatId != conversationId || chatId != session.ConversationId)
        {
            return null;
        }
        if (path.Length == 4 && path[2] == "earlier" && earlierAvailable)
        {
            return new(AiTranscriptActionKind.LoadEarlier);
        }
        if (path.Length is not (5 or 6) || !Guid.TryParseExact(path[4], "N", out Guid turnId) ||
            !renderedTurns.TryGetValue(turnId, out RenderedTurn? rendered) ||
            session.Turns.FirstOrDefault(turn => turn.Id == turnId) is not { } turn)
        {
            return null;
        }

        if (path.Length == 5)
        {
            return path[2] switch
            {
                "copy-question" => new(AiTranscriptActionKind.CopyQuestion, turnId, turn.Question),
                "copy-answer" => new(AiTranscriptActionKind.CopyAnswer, turnId, rendered.Answer),
                "edit" => new(AiTranscriptActionKind.Edit, turnId),
                _ => null,
            };
        }

        if (path[2] == "copy-code" &&
            int.TryParse(path[5], NumberStyles.None, CultureInfo.InvariantCulture, out int index) &&
            index >= 0 && index < rendered.Render.CodeBlocks.Count)
        {
            return new(AiTranscriptActionKind.CopyCode, turnId, rendered.Render.CodeBlocks[index]);
        }
        if (path[2] == "attachment" && Guid.TryParseExact(path[5], "N", out Guid attachmentId) &&
            turn.Attachments.FirstOrDefault(file => file.Id == attachmentId) is { } attachment)
        {
            return new(AiTranscriptActionKind.OpenAttachment, turnId, Attachment: attachment);
        }
        return null;
    }

    private void AppendTurn(StringBuilder html, string name, AiAnalysisTurn turn, string id, string answer, string status)
    {
        html.Append("<article class=\"transcript-card\"><div class=\"message-label\">")
            .Append(Escape(name)).Append(" · ").Append(turn.CreatedAt.ToLocalTime().ToString("MM-dd HH:mm"))
            .Append("</div><div class=\"question\">").Append(Escape(turn.Question))
            .Append("</div><div class=\"message-actions\">");
        foreach (AiAttachment file in turn.Attachments)
        {
            AppendAction(html, ActionUrl("attachment", turn.Id, file.Id.ToString("N")),
                AppLanguage.Text("Attachment · ") + AiConversationText.Attachment(file));
        }
        AppendAction(html, ActionUrl("copy-question", turn.Id), AppLanguage.Text("Copy question"));
        AppendAction(html, ActionUrl("edit", turn.Id), AppLanguage.Text("Edit or regenerate"));
        html.Append("</div><div class=\"message-label\">").Append(Escape(AppLanguage.Text("Assistant · ") + turn.ModelLabel))
            .Append("</div><div class=\"markdown\" id=\"").Append(id).Append("-answer\">").Append(answer)
            .Append("</div><div class=\"message-status\" id=\"").Append(id).Append("-status\">")
            .Append(Escape(status)).Append("</div><div class=\"message-actions\">");
        AppendAction(html, ActionUrl("copy-answer", turn.Id), AppLanguage.Text("Copy answer"));
        html.Append("</div></article>");
    }

    private string ActionUrl(string action, Guid? turnId = null, string? parameter = null) =>
        MarkdownWebDocument.ActionPrefix + action + "/" + conversationId.ToString("N") +
        (turnId is Guid id ? "/" + id.ToString("N") : "") +
        (parameter is null ? "" : "/" + parameter);

    private static void AppendAction(StringBuilder html, string url, string label) =>
        html.Append("<a class=\"markdown-action\" href=\"").Append(url).Append("\">")
            .Append(Escape(label)).Append("</a>");

    private static string Escape(string text) => WebUtility.HtmlEncode(text);

    private sealed record RenderedTurn(string Answer, string SourceStatus, string Status, MarkdownRenderResult Render);
}
