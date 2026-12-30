// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using System.Text;
using System.Text.Json;
using FurinaChronicle.App.Exporting;
using FurinaChronicle.Infrastructure.Ai;
using FurinaChronicle.Markdown;
using FurinaChronicle.Presentation.Ai;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Ai;

namespace FurinaChronicle.App.Ai;
public sealed partial class AiAnalysisPage : ContentPage
{
    private readonly AiWorkspaceState state;
    private readonly INotificationCenter notifications;
    private readonly AiAttachmentReader reader;
    private readonly Label title=new(){FontSize=22,FontAttributes=FontAttributes.Bold},status=new(){FontSize=12,AutomationId="AiStatus"},contextLabel=new(){FontSize=12};
    private readonly Editor composer=new(){Placeholder=AppLanguage.Text("Enter a message or attach files or archive data"),HeightRequest=90,AutomationId="AiQuestion"};
    private readonly ScrollView scroll=new(){AutomationId="AiMessages"};
    private readonly Grid transcriptHost=new();
    private readonly VerticalStackLayout messages=new(){Spacing=14},attachments=new(){Spacing=4};
    private readonly Button send = new() { Text = AppLanguage.Text("Send"), AutomationId = "AiSend" };
    private readonly Button stop = new() { Text = AppLanguage.Text("Stop"), AutomationId = "AiCancel" };
#if !ANDROID
    private readonly Button file = new() { Text = AppLanguage.Text("Files or images"), AutomationId = "AiAttachFile" };
    private readonly Button data = new() { Text = AppLanguage.Text("Archive data"), AutomationId = "AiPrepare" };
#endif
    private readonly CheckBox imageConsent=new();
    private readonly View imageConsentRow;
    private bool rendering,presentingReview,entered,follow=true;
    private Guid renderedId;
    private int visible=30;
    private string renderKey="",pendingKey="";
    private readonly Dictionary<Guid,(VerticalStackLayout Body,Label Status,string Text)> bubbles=[];
    public AiAnalysisPage(AiWorkspaceState state,INotificationCenter notifications,AiAttachmentReader reader)
    {
        this.state=state;this.notifications=notifications;this.reader=reader;state.Initialize();Title=AppLanguage.Text("AI Chat");
        imageConsentRow = Check(imageConsent, AppLanguage.Text("I checked the image and removed UIDs, credentials, and personal identifiers"));
        scroll.Content = messages;
        transcriptHost.Add(scroll);
        scroll.Scrolled += (_, e) => follow = messages.Height - scroll.Height - e.ScrollY < 80;
#if ANDROID
        BuildMobileChat();
#else
        var root=new Grid{Padding=12,RowSpacing=8,RowDefinitions={new(GridLength.Auto),new(GridLength.Auto),new(GridLength.Star),new(GridLength.Auto),new(GridLength.Auto),new(GridLength.Auto)}};
        var header=new Grid{ColumnDefinitions={new(GridLength.Star),new(GridLength.Auto)}};header.Add(title);
        var menu=Button("⋯",MenuAsync);Grid.SetColumn(menu,1);header.Add(menu);root.Add(header);
        var top=new HorizontalStackLayout{Spacing=6};top.Add(Button(AppLanguage.Text("Chats"),ChatsAsync));top.Add(Button(AppLanguage.Text("New"),()=>state.Session.NewConversationAsync()));top.Add(Button(AppLanguage.Text("Model"),ModelsAsync));top.Add(Button(AppLanguage.Text("Settings"),async()=>{if(Shell.Current is AppShell app)await app.ShowSettingsPageAsync();}));top.Add(Button("↓",ScrollTranscriptToBottomAsync));Grid.SetRow(top,1);root.Add(top);
        Grid.SetRow(transcriptHost, 2);
        root.Add(transcriptHost);
        var extra=new VerticalStackLayout{Spacing=4};extra.Add(contextLabel);extra.Add(new ScrollView{Content=attachments,MaximumHeightRequest=120});
        extra.Add(imageConsentRow);extra.Add(status);Grid.SetRow(extra,3);root.Add(extra);
        Grid.SetRow(composer,4);root.Add(composer);
        var actions=new Grid{ColumnSpacing=4,ColumnDefinitions={new(GridLength.Star),new(GridLength.Star),new(GridLength.Star),new(GridLength.Auto)}};
        foreach(var pair in new[]{(file,0),(data,1),(send,2),(stop,3)}){Grid.SetColumn(pair.Item1,pair.Item2);actions.Add(pair.Item1);}Grid.SetRow(actions,5);root.Add(actions);Content=root;
        file.Clicked+=async(_,_)=>await UiAsync(FileAsync);data.Clicked+=async(_,_)=>await UiAsync(DataAsync);
#endif
        composer.TextChanged+=(_,_)=>{if(!rendering)state.Session.UpdateDraft(composer.Text??"");};
        send.Clicked+=async(_,_)=>await UiAsync(SendAsync);stop.Clicked+=(_,_)=>state.Cancel();
        imageConsent.CheckedChanged+=(_,_)=>{if(!rendering)state.Session.ReviewImages(imageConsent.IsChecked);};
        state.Changed+=(_,_)=>MainThread.BeginInvokeOnMainThread(Render);
    }
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (presentingReview) return;

        entered = true;
#if ANDROID
        openingChat = true;
        try { await state.EnterAsync(); }
        finally { openingChat = false; }
#else
        await state.EnterAsync();
#endif
        Render();
    }

    protected override async void OnDisappearing()
    {
        if (!presentingReview && entered)
        {
            entered = false;
#if ANDROID
            richTranscriptRequested = false;
            CloseRichTranscript();
            Shell.SetTabBarIsVisible(this, true);
#endif
            state.Leave();
            if (state.Session.IsInitialized) await UiAsync(() => state.Session.SaveAsync());
        }
        base.OnDisappearing();
    }

    private Task ScrollTranscriptToBottomAsync()
    {
#if ANDROID
        if (richTranscript is { Opacity: 1 })
        {
            PublishRichTranscript(state.Session, bottom: true);
            return Task.CompletedTask;
        }
#endif
        follow = true;
        return scroll.ScrollToAsync(0, messages.Height, false);
    }
    private Button Button(string text,Func<Task> action){var button=new Button{Text=text,Padding=new Thickness(10,5)};button.Clicked+=async(_,_)=>await UiAsync(action);return button;}
    private async Task ModelsAsync()
    {
        if(state.IsBusy)throw new AiAnalysisException(AppLanguage.Text("Stop generation or wait for it to finish."));
        var session=state.Session;await session.LoadSettingsAsync();
        if(session.Providers.Providers.Count==0)throw new AiAnalysisException(AppLanguage.Text("Add a provider and model in Settings first."));
        var provider = ChoicePicker(AppLanguage.Text("Provider"));
        provider.ItemsSource = session.Providers.Providers.ToArray();
        provider.AutomationId = "AiChatProvider";
        var model = ChoicePicker(AppLanguage.Text("Model"));
        model.AutomationId = "AiChatModel";
        void Update(){var p=provider.SelectedItem as AiProviderProfile;model.ItemsSource=p?.Models.ToArray();model.SelectedItem=p?.Models.FirstOrDefault(m=>m.Id==(p.Id==session.Settings.ProviderId?session.Settings.ModelProfileId:p.SelectedModelId))??p?.Models.FirstOrDefault();}
        provider.SelectedIndexChanged+=(_,_)=>Update();provider.SelectedItem=session.Providers.Find(session.Settings.ProviderId)??session.Providers.Providers.FirstOrDefault();Update();
        var body=new VerticalStackLayout{Spacing=12};body.Add(provider);body.Add(model);body.Add(new Label{Text=AppLanguage.Text("This changes the model configuration. Review the recipient and chat history before sending your next message.")});
        if(await Review(AppLanguage.Text("Select provider and model"),body,AppLanguage.Text("Switch"))==AiReviewChoice.Send)
        {
            if(provider.SelectedItem is not AiProviderProfile p||model.SelectedItem is not AiModelProfile m)throw new AiAnalysisException(AppLanguage.Text("Select an available provider and model."));
            await session.SelectModelAsync(p.Id,m.Id);
        }
    }
    private void Render()
    {
        if(rendering)return;rendering=true;
        try
        {
            var s=state.Session;title.Text=s.Title;status.Text=state.Status+" "+AiConversationText.Status(s.StorageNotice);
            contextLabel.Text=(s.SelectionMissing?AppLanguage.Text("The previous profile was deleted. Select another."):string.IsNullOrWhiteSpace(s.Settings.Model)?AppLanguage.Text("Configure a model in Settings"):s.ProviderName+" · "+s.Settings.Model)+" · "+(s.Context is {} c?AppLanguage.Format($"{c.Evidence.Count} game evidence items") :AppLanguage.Text("Chat"));
#if ANDROID
            RenderMobileChat(s);
#else
            file.IsEnabled = data.IsEnabled = !state.IsBusy;
#endif
            send.IsEnabled = !state.IsBusy;
            stop.IsEnabled = state.IsBusy;
            if (renderedId != s.ConversationId)
            {
                renderedId = s.ConversationId;
                visible = 30;
                composer.Text = s.DraftText;
                follow = true;
            }
#if ANDROID
            PublishRichTranscript(s);
            if (richTranscript is not { Opacity: 1 })
#endif
            {
                RenderBasicTranscript(s);
            }
            string pending=string.Join(',',s.PendingAttachments.Select(x=>$"{x.Id}:{x.PrivacyReviewed}"));
            if(pending!=pendingKey)
            {
                pendingKey=pending;attachments.Clear();foreach(var saved in s.PendingAttachments)
                {var row=new Grid{ColumnSpacing=4,ColumnDefinitions={new(GridLength.Star),new(GridLength.Auto)}};row.Add(Button(AiConversationText.Attachment(saved),()=>ViewAttachment(saved)));var remove=Button(AppLanguage.Text("Remove"),()=>{s.RemoveAttachment(saved.Id);return Task.CompletedTask;});Grid.SetColumn(remove,1);row.Add(remove);attachments.Add(row);}
            }
            imageConsentRow.IsVisible=s.PendingAttachments.Any(x=>x.IsImage);imageConsent.IsChecked=s.PendingAttachments.Where(x=>x.IsImage).All(x=>x.PrivacyReviewed);
        }
        finally{rendering=false;}
    }

    private void RenderBasicTranscript(AiAnalysisSession s)
    {
            string key=s.Preferences.UserDisplayName+":"+s.ConversationId+":"+string.Join(',',s.Turns.Select(x=>x.Id));
            if(key!=renderKey)
            {
                renderKey=key;messages.Clear();bubbles.Clear();
                if(s.Turns.Count>visible)messages.Add(Button(AppLanguage.Text("Load earlier messages"),()=>{visible+=30;renderKey="";Render();return Task.CompletedTask;}));
                foreach(var turn in s.Turns.TakeLast(visible))
                {
                    var card=new VerticalStackLayout{Spacing=6,Padding=10};card.Add(new Label{Text=s.Preferences.UserDisplayName+" · "+turn.CreatedAt.ToLocalTime().ToString("MM-dd HH:mm"),FontAttributes=FontAttributes.Bold});card.Add(new Label{Text=turn.Question});
                    foreach(var saved in turn.Attachments)card.Add(Button(AppLanguage.Text("Attachment · ")+AiConversationText.Attachment(saved),()=>ViewAttachment(saved)));
                    var buttons=new HorizontalStackLayout{Spacing=6};buttons.Add(Button(AppLanguage.Text("Copy prompt"),()=>Clipboard.Default.SetTextAsync(turn.Question)));buttons.Add(Button(AppLanguage.Text("Edit or retry"),async()=>{composer.Text=await s.ForkFromAsync(turn.Id);renderKey="";Render();}));card.Add(buttons);
                    card.Add(new Label{Text=AppLanguage.Text("Assistant · ")+turn.ModelLabel,FontAttributes=FontAttributes.Bold});var answer=new VerticalStackLayout{Spacing=6};card.Add(answer);var info=new Label{FontSize=11};card.Add(info);card.Add(Button(AppLanguage.Text("Copy response"),()=>Clipboard.Default.SetTextAsync(turn.Answer)));
                    bubbles[turn.Id]=(answer,info,"");messages.Add(new Border{Padding=0,Content=card,StrokeShape=new Microsoft.Maui.Controls.Shapes.RoundRectangle{CornerRadius=8}});
                }
            }
            foreach(var turn in s.Turns.TakeLast(visible))if(bubbles.TryGetValue(turn.Id,out var bubble))
            {
                bubble.Status.Text=AiConversationText.Status(turn.Status);
                if(bubble.Text!=turn.Answer){FillMarkdown(bubble.Body,turn.Answer);bubbles[turn.Id]=(bubble.Body,bubble.Status,turn.Answer);if(follow)Dispatcher.Dispatch(async()=>await scroll.ScrollToAsync(0,messages.Height,false));}
            }
    }
    private void FillMarkdown(VerticalStackLayout body,string text)
    {
        body.Clear();foreach(var block in MarkdownText.Parse(text))
        {
            if(block.Code){body.Add(new Label{Text=block.Text,FontFamily="monospace",FontSize=12});body.Add(Button(AppLanguage.Text("Copy code"),()=>Clipboard.Default.SetTextAsync(block.Text)));continue;}
            var label=new Label{FontSize=block.Heading is >0 and <=6?20:14};var formatted=new FormattedString();
            foreach(var part in MarkdownText.Inline(block.Text))formatted.Spans.Add(new Span{Text=part.Text,FontAttributes=part.Bold||block.Heading>0?FontAttributes.Bold:FontAttributes.None,FontFamily=part.Code?"monospace":null});label.FormattedText=formatted;body.Add(label);
        }
    }
    private async Task FileAsync()
    {
        presentingReview=true;
        try{var result=await FilePicker.Default.PickAsync(new PickOptions{PickerTitle=AppLanguage.Text("Attach text or an image")});if(result is null)return;await using var stream=await result.OpenReadAsync();state.Session.AddAttachment(await reader.ReadAsync(result.FileName,stream,context:state.Session.Context));}
        finally{presentingReview=false;}
    }
    private async Task ViewAttachment(AiAttachment attachment)
    {
        View view=attachment.ImageBase64 is {} image?new Image{Source=ImageSource.FromStream(()=>new MemoryStream(Convert.FromBase64String(image))),HeightRequest=400,Aspect=Aspect.AspectFit}:TextView(attachment.Text??"");
        await Review(attachment.Name,view,AppLanguage.Text("Close"));
    }
    private async Task ChatsAsync()
    {
        await state.Session.RefreshConversationsAsync();var search=new SearchBar{Placeholder=AppLanguage.Text("Search titles or local UIDs")};var list=new CollectionView{SelectionMode=SelectionMode.Single,HeightRequest=420};
        list.ItemTemplate=new DataTemplate(()=>{var label=new Label{Padding=10};label.SetBinding(Label.TextProperty,"Label");return label;});
        void Filter()=>list.ItemsSource=state.Session.Conversations.Where(x=>x.Label.Contains(search.Text??"",StringComparison.OrdinalIgnoreCase)).ToArray();
        search.TextChanged+=(_,_)=>Filter();Filter();var body=new VerticalStackLayout();body.Add(search);body.Add(list);
        if(await Review(AppLanguage.Text("Local chats"),body,AppLanguage.Text("Open selected chat"))==AiReviewChoice.Send&&list.SelectedItem is AiConversationSummary selected)await state.Session.OpenConversationAsync(selected.Id);
    }
    private async Task MenuAsync()
    {
#if ANDROID
        string? choice = await MobileMenuAsync();
#else
        string? choice=await DisplayActionSheetAsync(AppLanguage.Text("Chat actions"),AppLanguage.Text("Cancel"),null,AppLanguage.Text("Rename"),AppLanguage.Text("Pin or unpin"),AppLanguage.Text("Delete chat"),AppLanguage.Text("View data and evidence"),AppLanguage.Text("Export Markdown"),AppLanguage.Text("Copy all"));
#endif
        if(choice==AppLanguage.Text("Rename")){string? value=await DisplayPromptAsync(AppLanguage.Text("Rename chat"),AppLanguage.Text("Title"),initialValue:state.Session.Title,maxLength:120);if(value is not null)await state.Session.RenameAsync(value);}
        else if(choice==AppLanguage.Text("Pin or unpin"))await state.Session.TogglePinAsync();
        else if(choice==AppLanguage.Text("Delete chat")){if(await DisplayAlertAsync(AppLanguage.Text("Delete local chat"),AppLanguage.Text("Delete this chat and its attachment copies? Original files and archive data are kept."),AppLanguage.Text("Delete"),AppLanguage.Text("Cancel")))await state.Session.DeleteCurrentAsync();}
        else if(choice==AppLanguage.Text("View data and evidence"))await EvidenceAsync();
        else if(choice==AppLanguage.Text("Copy all"))await Clipboard.Default.SetTextAsync(state.Session.CreateMarkdownReport());
        else if(choice==AppLanguage.Text("Export Markdown"))
        {await using var stream=new MemoryStream(Encoding.UTF8.GetBytes(state.Session.CreateMarkdownReport()));var result=await PlatformExportFileSaver.Default.SaveAsync($"furina-chat-{DateTime.Now:yyyyMMdd-HHmmss}.md",stream);if(!result.IsSuccessful&&!result.IsCanceled)throw new AiAnalysisException(AppLanguage.Text("Export did not complete."));}
    }
    private static Picker ChoicePicker(string title)
    {
#if ANDROID
        Picker picker = new UI.Controls.MobilePicker { Style = MobileStyle("MobileSelector") };
#else
        Picker picker = new();
#endif
        picker.Title = title;
        picker.ItemDisplayBinding = new Binding("Label");
        SemanticProperties.SetHint(picker, title);
        return picker;
    }

    private async Task DataAsync()
    {
        var archive = ChoicePicker(AppLanguage.Text("Archives"));
        archive.ItemsSource = state.Archives.ToArray();
        archive.SelectedItem = state.Archives.FirstOrDefault(x => x.Id == state.SelectedArchiveId);
        var account = ChoicePicker(AppLanguage.Text("Account or entire archive"));
        var uids = new CheckBox { IsChecked = true };
        var allow = Check(uids, AppLanguage.Text("Allow archive UIDs after confirming each send"));
        var anonymous = new Label { Text = AppLanguage.Text("Single accounts always use an anonymous ID."), FontSize = 13 };

        void RefreshScope()
        {
            allow.IsVisible = account.SelectedItem is AiAccountChoice { Id: null };
            anonymous.IsVisible = account.SelectedItem is AiAccountChoice { Id: not null };
        }

        void LoadAccounts()
        {
            account.ItemsSource = state.Accounts.ToArray();
            account.SelectedItem = state.Accounts.FirstOrDefault(x => x.Id == state.SelectedAccountId);
            RefreshScope();
        }

        LoadAccounts();
        account.SelectedIndexChanged += (_, _) => RefreshScope();
        archive.SelectedIndexChanged += async (_, _) =>
        {
            if (archive.SelectedItem is not HistoryChoice selected) return;
            account.ItemsSource = null;
            await state.SelectArchiveAsync(selected.Id);
            if (ReferenceEquals(archive.SelectedItem, selected)) LoadAccounts();
        };

        var from = new Entry { Placeholder = AppLanguage.Text("UTC start (YYYY-MM-DD, optional)") };
        var to = new Entry { Placeholder = AppLanguage.Text("UTC end (YYYY-MM-DD, inclusive, optional)") };
        var body = new VerticalStackLayout { Spacing = 6 };
        body.Add(new Label { Text = AppLanguage.Text("Attaching or replacing archive data starts a new chat. The current chat is kept.") });
        body.Add(archive);
        body.Add(account);
        body.Add(anonymous);
        body.Add(allow);
        body.Add(from);
        body.Add(to);
        var categories = new (AiDatasets Dataset, string Label, CheckBox Box)[]
        {
            (AiDatasets.Gacha, AppLanguage.Text("Gacha"), new() { IsChecked = true }),
            (AiDatasets.Items, AppLanguage.Text("Characters and weapons"), new() { IsChecked = true }),
            (AiDatasets.Challenges, AppLanguage.Text("Challenges"), new() { IsChecked = true }),
            (AiDatasets.Chronicle, AppLanguage.Text("Chronicle"), new() { IsChecked = true })
        };
        foreach (var option in categories) body.Add(Check(option.Box, option.Label));

        if (await Review(AppLanguage.Text("Attach archive data"), body, AppLanguage.Text("Prepare and attach")) != AiReviewChoice.Send) return;
        if (state.IsBusy || archive.SelectedItem is not HistoryChoice current || state.SelectedArchiveId != current.Id ||
            account.SelectedItem is not AiAccountChoice selectedAccount || !state.Accounts.Contains(selectedAccount))
            throw new AiAnalysisException(AppLanguage.Text("Review the archive and account selection."));

        state.SelectAccount(selectedAccount.Id);
        var data = AiDatasets.None;
        foreach (var option in categories)
            if (option.Box.IsChecked) data |= option.Dataset;
        await state.PrepareAsync(Date(from.Text), Date(to.Text), data, uids.IsChecked);
        renderKey = "";
    }
    private async Task EvidenceAsync()
    {
        if(state.Session.Context is not {} context){await DisplayAlertAsync(AppLanguage.Text("Data"),AppLanguage.Text("No archive data is attached."),AppLanguage.Text("OK"));return;}
        var list=new CollectionView{ItemsSource=context.Evidence,SelectionMode=SelectionMode.Single,HeightRequest=220,ItemTemplate=new DataTemplate(()=>{var l=new Label{Padding=6};l.SetBinding(Label.TextProperty,"DisplayLabel");return l;})};
        var body=new VerticalStackLayout();body.Add(TextView(context.Json));body.Add(list);
        if(await Review(AppLanguage.Text("Data and local evidence"),body,AppLanguage.Text("View selected evidence"))==AiReviewChoice.Send&&list.SelectedItem is AiLocalEvidence item)
        {var detail=await state.ReadEvidenceAsync(item);await Review(AppLanguage.Text("Evidence ")+item.Fact.Reference,TextView(detail.Availability+"\n"+JsonSerializer.Serialize(detail.Fact,AiJson.Options)),AppLanguage.Text("Close"));}
    }
    private async Task SendAsync()
    {
        await state.Session.LoadSettingsAsync();
        for(int attempt=0;attempt<2;attempt++)
        {
            var draft=state.CreateDraft(composer.Text??"");var body=new VerticalStackLayout{Spacing=6};
            body.Add(new Label{Text=AppLanguage.Format($"Recipient: {new Uri(draft.Settings.Endpoint,AiProtocols.ChatPath(draft.Settings.Protocol))}\nAPI: {AiProtocols.Label(draft.Settings.Protocol)}\nModel: {draft.Settings.Model}\n{draft.OmittedTurns} older turns are omitted and kept locally.")+(draft.IncludesUids?AppLanguage.Text("\nThis message includes archive UIDs and requires your consent."):AppLanguage.Text("\nGame data is sent without UIDs."))});
            foreach(var image in draft.Attachments.Where(x=>x.IsImage))body.Add(new Image{Source=ImageSource.FromStream(()=>new MemoryStream(Convert.FromBase64String(image.ImageBase64!))),HeightRequest=140});body.Add(new Label{Text=draft.Tools.Count>0?AppLanguage.Format($"This message allows up to {draft.Preferences.MaxToolCalls} lookups using the attached archive evidence and statistics. The results are sent to the service above."):AppLanguage.Text("Tool calls are off for this message.")});
#if ANDROID
            body.Add(MobileMessageReview(draft));
#else
            body.Add(TextView(draft.Preview));
#endif
            var choice=await Review(AppLanguage.Text("Review message before sending"),body,draft.IncludesUids?AppLanguage.Text("Send with UIDs"):AppLanguage.Text("Send message"),draft.IncludesUids?AppLanguage.Text("Use anonymous IDs"):null);
            if(choice==AiReviewChoice.Anonymous){await state.Session.UseAnonymousContextAsync();continue;}
            if (choice == AiReviewChoice.Send)
            {
                await ScrollTranscriptToBottomAsync();
                await state.GenerateAsync(draft, true, draft.IncludesUids);
                composer.Text = state.Session.DraftText;
            }
            return;
        }
    }
    private async Task<AiReviewChoice> Review(string title,View content,string primary,string? secondary=null)
    {
        presentingReview=true;try{var page=new AiReviewPage(title,content,primary,secondary);await Navigation.PushModalAsync(page);return await page.Completion;}finally{presentingReview=false;}
    }
    private static Editor TextView(string text)=>new(){Text=text,IsReadOnly=true,HeightRequest=300,AutomationId="AiSendReview"};
    private static View Check(CheckBox box, string text)
    {
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        SemanticProperties.SetDescription(box, text);
        row.Add(box);
        var label = new Label { Text = text, VerticalTextAlignment = TextAlignment.Center };
        var toggle = new TapGestureRecognizer();
        toggle.Tapped += (_, _) =>
        {
            if (box.IsEnabled) box.IsChecked = !box.IsChecked;
        };
        label.GestureRecognizers.Add(toggle);
        row.Add(label, 1);
        return row;
    }
    private static DateOnly? Date(string? value)=>string.IsNullOrWhiteSpace(value)?null:DateOnly.TryParseExact(value,"yyyy-MM-dd",out var date)?date:throw new AiAnalysisException(AppLanguage.Text("Enter dates as YYYY-MM-DD."));
    private async Task UiAsync(Func<Task> action){try{await action();}catch(OperationCanceledException){}catch(Exception e){notifications.Publish(new(NotificationSeverity.Warning,NotificationCategory.System,AppLanguage.Text("AI Chat"),e is AiAnalysisException?e.Message:AppLanguage.Text("Chat action did not complete. Try again.")));}finally{Render();}}
}
internal enum AiReviewChoice {Cancel,Send,Anonymous}
internal sealed class AiReviewPage : ContentPage
{
    private readonly TaskCompletionSource<AiReviewChoice> result=new(TaskCreationOptions.RunContinuationsAsynchronously);private bool closing;
    public Task<AiReviewChoice> Completion=>result.Task;
    public AiReviewPage(string title,View content,string primary,string? secondary)
    {
        Title = title;
        SafeAreaEdges = Microsoft.Maui.SafeAreaEdges.All;
        var body = new VerticalStackLayout { Spacing = 14, Padding = new Thickness(16, 18, 16, 24), MaximumWidthRequest = 700 };
        body.Add(new Label { Text = title, FontSize = 22, FontAttributes = FontAttributes.Bold });
        var card = new Border { Content = content };
        card.SetDynamicResource(StyleProperty, "MobileCard");
        body.Add(card);

        void Add(string text, AiReviewChoice choice, string style)
        {
            var button = new Button { Text = text };
            button.SetDynamicResource(StyleProperty, style);
            button.Clicked += async (_, _) =>
            {
                if (closing) return;
                closing = true;
                await Navigation.PopModalAsync();
                result.TrySetResult(choice);
            };
            body.Add(button);
        }

        Add(primary, AiReviewChoice.Send, "MobileButton");
        if (secondary is not null) Add(secondary, AiReviewChoice.Anonymous, "MobileTonal");
        Add(AppLanguage.Text("Cancel"), AiReviewChoice.Cancel, "MobileQuiet");
        SetDynamicResource(StyleProperty, "MobileModal");
        var scroll = new ScrollView { Content = body };
        scroll.SetDynamicResource(StyleProperty, "MobileModalBody");
        Content = scroll;
    }
    protected override void OnDisappearing(){if(!closing)result.TrySetResult(AiReviewChoice.Cancel);base.OnDisappearing();}
}
