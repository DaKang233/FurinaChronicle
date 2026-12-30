// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.RegularExpressions;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Ai;

namespace FurinaChronicle.Presentation.Ai;

public static partial class AiConversationText
{
    private static readonly Regex TurnNotes = new(
        @"\A(?<status>.*?)(?: (?<evidence>含未提供的证据编号。))?(?: 本轮只读工具 (?<queries>\d+) 次：(?<summaries>.*?))?(?: (?<storage>本地保存失败，请勿关闭应用并检查存储。))?\z",
        RegexOptions.Singleline | RegexOptions.NonBacktracking);

    public static string Attachment(AiAttachment file)
    {
        string size = $"{file.Name} · {file.Bytes / 1024d:F1} KiB";
        return file.IsImage && !file.PrivacyReviewed
            ? AppLanguage.Format($"{size} · Review image privacy")
            : size;
    }

    public static string ReviewMessages(AiSendDraft draft)
    {
        var text = new StringBuilder();

        void Append(AiMessage message, string heading)
        {
            if (text.Length > 0) text.AppendLine().AppendLine();
            text.AppendLine(heading).Append(message.Content);
            foreach (var image in message.Images ?? [])
            {
                int padding = image.Base64.EndsWith("==", StringComparison.Ordinal) ? 2 : image.Base64.EndsWith('=') ? 1 : 0;
                text.AppendLine().Append(image.MediaType).Append(" · ").Append(image.Base64.Length / 4 * 3 - padding)
                    .Append(" B · SHA-256 ").Append(image.Sha256);
            }
        }

        Append(draft.Messages[^1], AppLanguage.Text("Current message"));
        foreach (var message in draft.Messages.SkipLast(1))
        {
            Append(message, message.Role switch
            {
                "system" => AppLanguage.Text("System prompt"),
                "user" => AppLanguage.Text("User message"),
                "assistant" => AppLanguage.Text("Assistant response"),
                _ => message.Role
            });
        }
        return text.ToString();
    }

    public static string Status(string status)
    {
        // Stored turns use the original status text to recognize interrupted generation.
        // Translate those strings here without changing the conversation or report format.
        Match turn = TurnNotes.Match(status);
        string result = StatusLine(turn.Groups["status"].Value);
        if (turn.Groups["evidence"].Success)
            result += " " + AppLanguage.Text("The response cites evidence IDs that were not provided.");
        if (turn.Groups["queries"].Success)
            result += " " + AppLanguage.Format($"Read-only queries this turn: {turn.Groups["queries"].Value}. {turn.Groups["summaries"].Value}");
        if (turn.Groups["storage"].Success)
            result += " " + AppLanguage.Text("Local save failed. Keep the app open and check storage.");
        return result;
    }

    private static string StatusLine(string status)
    {
        string? key = status switch
        {
            "直接聊天，或附加文件和档案资料；发送前可审查。" => "Start a chat or attach files and archive data. You can review the request before sending.",
            "原供应商或模型配置已删除；会话保留，请先重新选择，尚未发送。" => "The previous provider or model was removed. The chat is saved. Select another profile to send a message.",
            "已切换模型；历史保留，下一次发送仍需审查接收方。" => "Model changed. Chat history is saved. Review the recipient before sending again.",
            "模型配置已保存。" => "Model settings saved.",
            "新对话已创建。" => "New chat created.",
            "上次生成已中断；可重新生成。" => "The previous response was interrupted. You can regenerate it.",
            "原供应商或模型配置已删除；请重新选择后发送。" => "The previous provider or model was removed. Select another profile to send a message.",
            "已打开本地会话，尚未发送。" => "Opened a saved chat. No message was sent.",
            "已删除选中本地会话。" => "Deleted the selected local chat.",
            "已创建编辑副本；原会话保留。" => "Created a copy to edit. The original chat is saved.",
            "正在生成…" => "Generating response…",
            "已达到模型输出上限；结果不完整。" => "The model reached its output limit. The response is incomplete.",
            "模型分析完成（不是领域事实）。" => "Model analysis complete. Use the source records to verify claims.",
            "响应未完成。" => "The response is incomplete.",
            "已停止或达到本轮时限；当前结果未完成。" => "Generation stopped or reached its time limit. The response is incomplete.",
            "模型调用未完成，请检查服务或本地存储。" => "The model request could not finish. Check the service or local storage.",
            _ => null,
        };
        if (key is not null)
            return AppLanguage.Text(key);

        Match context = AttachedEvidence().Match(status);
        if (context.Success)
            return AppLanguage.Format($"Archive evidence attached: {context.Groups[1].Value}.");
        Match storage = UnreadableChats().Match(status);
        if (storage.Success)
            return AppLanguage.Format($"Unreadable chat files: {storage.Groups[1].Value}. The original files were kept.");
        Match queries = RunningQueries().Match(status);
        return queries.Success
            ? AppLanguage.Format($"Running a local read-only query ({queries.Groups[1].Value}/{queries.Groups[2].Value})…")
            : status;
    }

    [GeneratedRegex(@"\A已附加资料：(\d+) 项证据。\z")]
    private static partial Regex AttachedEvidence();

    [GeneratedRegex(@"\A(\d+) 个聊天文件不可读取，未覆盖原文件。\z")]
    private static partial Regex UnreadableChats();

    [GeneratedRegex(@"\A正在执行本地只读查询（(\d+)/(\d+)）\z")]
    private static partial Regex RunningQueries();
}
