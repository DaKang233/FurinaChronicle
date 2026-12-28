// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using System.Runtime.InteropServices;
using System.Text.Json;
using FurinaChronicle.Infrastructure.Ai;
using FurinaChronicle.Presentation.Ai;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Ai;
using FurinaChronicle.Windows.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;
using Microsoft.UI.Text;

namespace FurinaChronicle.Windows.Pages;
public sealed partial class AiPage : UserControl
{
    private readonly AiWorkspaceState state;
    private readonly INotificationCenter notifications;
    private readonly IFilePickerService files;
    private readonly AiAttachmentReader reader;
    private readonly Action settings;
    private readonly AiMarkdownTranscript transcript = new(40);
    private bool rendering,entered,follow=true;
    private Guid renderedId;
    private int visible=40;
    private string renderedTurns="",renderedChats="",renderedPending="";
    private readonly Dictionary<Guid,(TextBlock Body,TextBlock Status)> bubbles=[];
    [DllImport("user32.dll")]private static extern short GetKeyState(int key);
    public AiPage(AiWorkspaceState state,INotificationCenter notifications,IFilePickerService files,AiAttachmentReader reader,Action settings)
    {
        this.state=state;this.notifications=notifications;this.files=files;this.reader=reader;this.settings=settings;
        InitializeComponent();state.Initialize();state.Changed+=(_,_)=>{if(DispatcherQueue.HasThreadAccess)Render();else DispatcherQueue.TryEnqueue(Render);};
        TranscriptView.Ready += OnTranscriptReady;
        TranscriptView.Failed += OnTranscriptFailed;
        TranscriptView.ActionRequested += OnTranscriptAction;
        ActualThemeChanged += (_, _) => TranscriptView.SetTheme(ActualTheme == ElementTheme.Dark);
    }
    public async Task EnterAsync(){entered=true;_=TranscriptView.OpenAsync();await state.EnterAsync();Render();}
    public void Leave()=>_=LeaveAsync();
    public async Task LeaveAsync(){if(!entered)return;entered=false;state.Leave();if(state.Session.IsInitialized)await UiAsync(()=>state.Session.SaveAsync());}
    private Button Button(string text,Func<Task> action)
    {var b=new Button{Content=text};b.Click+=async(_,_)=>await UiAsync(action);return b;}
    private static void Copy(string text){var data=new DataPackage();data.SetText(text);Clipboard.SetContent(data);}
    private async Task OpenAttachment(AiAttachment file)
    {
        object content;
        if(file.ImageBase64 is {} image)
        {using var stream=new MemoryStream(Convert.FromBase64String(image));var bitmap=new BitmapImage{DecodePixelHeight=600};await bitmap.SetSourceAsync(stream.AsRandomAccessStream());content=new Image{Source=bitmap,MaxHeight=500,Stretch=Stretch.Uniform};}
        else content=Preview(file.Text??"");
        await new ContentDialog{XamlRoot=XamlRoot,Title=file.Name,Content=content,CloseButtonText=AppLanguage.Text("Close")}.ShowAsync();
    }
    private async void OnModel(object sender, RoutedEventArgs e)=>await UiAsync(async()=>
    {
        var session=state.Session;await session.LoadSettingsAsync();
        if(session.Providers.Providers.Count==0)throw new AiAnalysisException(AppLanguage.Text("Add a provider and model in Settings first."));
        var provider=new ComboBox{Header=AppLanguage.Text("Provider"),ItemsSource=session.Providers.Providers,DisplayMemberPath="Label",HorizontalAlignment=HorizontalAlignment.Stretch};
        var model=new ComboBox{Header=AppLanguage.Text("Model"),DisplayMemberPath="Label",HorizontalAlignment=HorizontalAlignment.Stretch};
        AutomationProperties.SetAutomationId(provider,"AiChatProvider");AutomationProperties.SetAutomationId(model,"AiChatModel");
        void Update(){var p=provider.SelectedItem as AiProviderProfile;model.ItemsSource=p?.Models;model.SelectedItem=p?.Models.FirstOrDefault(m=>m.Id==(p.Id==session.Settings.ProviderId?session.Settings.ModelProfileId:p.SelectedModelId))??p?.Models.FirstOrDefault();}
        provider.SelectionChanged+=(_,_)=>Update();provider.SelectedItem=session.Providers.Find(session.Settings.ProviderId)??session.Providers.Providers.FirstOrDefault();Update();
        var body=new StackPanel{Spacing=8};body.Children.Add(provider);body.Children.Add(model);body.Children.Add(new TextBlock{Text=AppLanguage.Text("This changes the model configuration. Review the recipient and conversation history before sending your next message."),TextWrapping=TextWrapping.Wrap});
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=AppLanguage.Text("Select provider and model"),Content=body,PrimaryButtonText=AppLanguage.Text("Switch"),CloseButtonText=AppLanguage.Text("Cancel"),DefaultButton=ContentDialogButton.Close};
        if(await dialog.ShowAsync()==ContentDialogResult.Primary&&provider.SelectedItem is AiProviderProfile p&&model.SelectedItem is AiModelProfile m)await session.SelectModelAsync(p.Id,m.Id);
    });
    private void Render()
    {
        if(rendering)return;rendering=true;
        try
        {
            var s=state.Session;TitleText.Text=s.Title;ModelText.Text=s.SelectionMissing?AppLanguage.Text("The selected configuration was deleted. Choose another."):string.IsNullOrWhiteSpace(s.Settings.Model)?AppLanguage.Text("Configure a model in Settings first"):s.ProviderName+" · "+s.Settings.Model;ModelButton.IsEnabled=!state.IsBusy;
            StatusText.Text=state.Status+" "+AiConversationText.Status(s.StorageNotice);
            SendButton.IsEnabled=FileButton.IsEnabled=DataButton.IsEnabled=!state.IsBusy;CancelButton.IsEnabled=state.IsBusy;
            ContextText.Text=s.Context is {} c?AppLanguage.Format($"{c.Evidence.Count} game evidence items attached · ")+(c.IncludesUids?AppLanguage.Text("Confirm each send that includes archive UIDs"):AppLanguage.Text("UIDs excluded")):AppLanguage.Text("General chat · No archive data attached");
            string chatKey=SearchInput.Text+string.Join("|",s.Conversations.Select(x=>$"{x.Id}:{x.Title}:{x.Pinned}:{x.Turns}"));
            if(chatKey!=renderedChats){renderedChats=chatKey;ChatList.ItemsSource=s.Conversations.Where(x=>x.Label.Contains(SearchInput.Text,StringComparison.OrdinalIgnoreCase)).ToArray();ChatList.SelectedItem=s.Conversations.FirstOrDefault(x=>x.Id==s.ConversationId);}
            if (renderedId != s.ConversationId)
            {
                visible = 40;
                renderedId = s.ConversationId;
                QuestionInput.Text = s.DraftText;
                follow = true;
            }
            if (TranscriptView.IsReady)
            {
                TranscriptView.Update(() => transcript.Update(state.Session));
            }
            else
            {
                RenderNativeTranscript(s);
            }
            string pending=string.Join(',',s.PendingAttachments.Select(x=>$"{x.Id}:{x.PrivacyReviewed}"));
            if(pending!=renderedPending)
            {
                renderedPending=pending;AttachmentsPanel.Children.Clear();
                foreach(var file in s.PendingAttachments)
                {
                    var row=new Grid{ColumnSpacing=6};row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                    var open=Button(AiConversationText.Attachment(file),()=>OpenAttachment(file));open.HorizontalAlignment=HorizontalAlignment.Stretch;row.Children.Add(open);
                    var remove=Button(AppLanguage.Text("Remove"),()=>{s.RemoveAttachment(file.Id);return Task.CompletedTask;});Grid.SetColumn(remove,1);row.Children.Add(remove);AttachmentsPanel.Children.Add(row);
                }
                ImageConsent.Visibility=s.PendingAttachments.Any(x=>x.IsImage)?Visibility.Visible:Visibility.Collapsed;
                ImageConsent.IsChecked=s.PendingAttachments.Where(x=>x.IsImage).All(x=>x.PrivacyReviewed);
            }
        }
        finally{rendering=false;}
    }
    private void RenderNativeTranscript(AiAnalysisSession session)
    {
        string key = session.Preferences.UserDisplayName + ":" + session.ConversationId + ":" +
            string.Join(',', session.Turns.Select(turn => turn.Id));
        if (key != renderedTurns)
        {
            renderedTurns = key;
            MessagesPanel.Children.Clear();
            bubbles.Clear();
            if (session.Turns.Count > visible)
            {
                MessagesPanel.Children.Add(Button(AppLanguage.Text("Load earlier messages"), () =>
                {
                    visible += 40;
                    renderedTurns = string.Empty;
                    Render();
                    return Task.CompletedTask;
                }));
            }

            foreach (var turn in session.Turns.TakeLast(visible))
            {
                var card = new StackPanel { Spacing = 8 };
                card.Children.Add(new TextBlock
                {
                    Text = session.Preferences.UserDisplayName + " · " + turn.CreatedAt.ToLocalTime().ToString("MM-dd HH:mm"),
                    FontWeight = FontWeights.SemiBold,
                });
                card.Children.Add(new TextBlock { Text = turn.Question, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
                foreach (var attachment in turn.Attachments)
                {
                    card.Children.Add(Button(AppLanguage.Text("Attachment · ") + AiConversationText.Attachment(attachment), () => OpenAttachment(attachment)));
                }

                var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                actions.Children.Add(Button(AppLanguage.Text("Copy question"), () => { Copy(turn.Question); return Task.CompletedTask; }));
                actions.Children.Add(Button(AppLanguage.Text("Edit or regenerate"), () => EditTurnAsync(turn.Id)));
                card.Children.Add(actions);

                card.Children.Add(new TextBlock { Text = AppLanguage.Text("Assistant · ") + turn.ModelLabel, FontWeight = FontWeights.SemiBold });
                var body = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
                var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.65 };
                card.Children.Add(body);
                card.Children.Add(status);
                card.Children.Add(Button(AppLanguage.Text("Copy answer"), () =>
                {
                    Copy(session.Turns.FirstOrDefault(item => item.Id == turn.Id)?.Answer ?? turn.Answer);
                    return Task.CompletedTask;
                }));
                bubbles[turn.Id] = (body, status);
                MessagesPanel.Children.Add(new Border
                {
                    Padding = new Thickness(14),
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(1),
                    BorderBrush = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"],
                    Child = card,
                });
            }
        }

        bool scrollAfterUpdate = false;
        foreach (var turn in session.Turns.TakeLast(visible))
        {
            if (!bubbles.TryGetValue(turn.Id, out var bubble))
            {
                continue;
            }

            bubble.Status.Text = AiConversationText.Status(turn.Status);
            if (bubble.Body.Text != turn.Answer)
            {
                bubble.Body.Text = turn.Answer;
                scrollAfterUpdate = follow;
            }
        }

        if (scrollAfterUpdate)
        {
            DispatcherQueue.TryEnqueue(() => MessagesScroll.ChangeView(null, MessagesScroll.ScrollableHeight, null));
        }
    }

    private void OnTranscriptReady(object? sender, EventArgs e)
    {
        transcript.Invalidate();
        TranscriptView.SetTheme(ActualTheme == ElementTheme.Dark);
        MessagesScroll.Visibility = Visibility.Collapsed;
        MessagesPanel.Children.Clear();
        bubbles.Clear();
        Render();
    }

    private void OnTranscriptFailed(object? sender, EventArgs e)
    {
        MessagesScroll.Visibility = Visibility.Visible;
        renderedTurns = string.Empty;
        Render();
    }

    private async void OnTranscriptAction(object? sender, Uri uri)
    {
        if (!entered || transcript.Resolve(uri, state.Session) is not { } action)
        {
            return;
        }

        await UiAsync(async () =>
        {
            switch (action.Kind)
            {
                case AiTranscriptActionKind.LoadEarlier:
                    visible += 40;
                    transcript.ShowEarlier();
                    break;
                case AiTranscriptActionKind.CopyQuestion:
                case AiTranscriptActionKind.CopyAnswer:
                case AiTranscriptActionKind.CopyCode:
                    if (action.Text is { } text) Copy(text);
                    break;
                case AiTranscriptActionKind.Edit:
                    await EditTurnAsync(action.TurnId);
                    break;
                case AiTranscriptActionKind.OpenAttachment:
                    if (action.Attachment is { } attachment) await OpenAttachment(attachment);
                    break;
            }
        });
    }

    private async Task EditTurnAsync(Guid turnId)
    {
        QuestionInput.Text = await state.Session.ForkFromAsync(turnId);
        renderedTurns = string.Empty;
        Render();
    }

    private void ScrollToBottom()
    {
        follow = true;
        if (TranscriptView.IsReady)
        {
            TranscriptView.ScrollToBottom();
        }
        else
        {
            MessagesScroll.ChangeView(null, MessagesScroll.ScrollableHeight, null);
        }
    }
    private void OnScrollChanged(object sender,ScrollViewerViewChangedEventArgs e){if(!e.IsIntermediate)follow=MessagesScroll.ScrollableHeight-MessagesScroll.VerticalOffset<80;}
    private void OnBottom(object sender,RoutedEventArgs e)=>ScrollToBottom();
    private void OnDraftChanged(object sender,TextChangedEventArgs e){if(!rendering)state.Session.UpdateDraft(QuestionInput.Text);}
    private void OnSearch(object sender,TextChangedEventArgs e){if(!rendering)Render();}
    private async void OnChatSelected(object sender,SelectionChangedEventArgs e){if(!rendering&&ChatList.SelectedItem is AiConversationSummary c&&c.Id!=state.Session.ConversationId)await UiAsync(async()=>{await state.Session.OpenConversationAsync(c.Id);Render();});}
    private async void OnNew(object sender,RoutedEventArgs e)=>await UiAsync(()=>state.Session.NewConversationAsync());
    private void OnSettings(object sender,RoutedEventArgs e)=>settings();
    private void OnStop(object sender,RoutedEventArgs e)=>state.Cancel();
    private void OnImageConsent(object sender,RoutedEventArgs e){if(!rendering)state.Session.ReviewImages(ImageConsent.IsChecked==true);}
    private async void OnRename(object sender,RoutedEventArgs e)=>await UiAsync(async()=>
    {var input=new TextBox{Text=state.Session.Title,MaxLength=120};if(await Dialog(AppLanguage.Text("Rename chat"),input,AppLanguage.Text("Save"))==ContentDialogResult.Primary)await state.Session.RenameAsync(input.Text);});
    private async void OnPin(object sender,RoutedEventArgs e)=>await UiAsync(()=>state.Session.TogglePinAsync());
    private async void OnDelete(object sender,RoutedEventArgs e)=>await UiAsync(async()=>
    {if(await Dialog(AppLanguage.Text("Delete this local chat?"),new TextBlock{Text=AppLanguage.Text("This deletes the chat and its attachment copies. Original files, archive data and other chats are preserved."),TextWrapping=TextWrapping.Wrap},AppLanguage.Text("Delete"))==ContentDialogResult.Primary)await state.Session.DeleteCurrentAsync();});
    private async void OnFile(object sender,RoutedEventArgs e)=>await UiAsync(async()=>
    {var file=await files.PickOpenFileAsync("*");if(file is null)return;await using var stream=await file.OpenStreamForReadAsync();state.Session.AddAttachment(await reader.ReadAsync(file.Name,stream,context:state.Session.Context));});
    private async void OnData(object sender,RoutedEventArgs e)=>await UiAsync(async()=>
    {
        var archive=new ComboBox{Header=AppLanguage.Text("Archive"),ItemsSource=state.Archives,DisplayMemberPath="Label",HorizontalAlignment=HorizontalAlignment.Stretch};archive.SelectedItem=state.Archives.FirstOrDefault(x=>x.Id==state.SelectedArchiveId);
        var account=new ComboBox{Header=AppLanguage.Text("Account or entire archive"),ItemsSource=state.Accounts,DisplayMemberPath="Label",HorizontalAlignment=HorizontalAlignment.Stretch};account.SelectedItem=state.Accounts.FirstOrDefault(x=>x.Id==state.SelectedAccountId);
        archive.SelectionChanged+=async(_,_)=>{if(archive.SelectedItem is HistoryChoice c){await state.SelectArchiveAsync(c.Id);account.ItemsSource=state.Accounts;account.SelectedItem=state.Accounts.FirstOrDefault(x=>x.Id==state.SelectedAccountId);}};
        var from=new TextBox{Header=AppLanguage.Text("UTC start date (optional)"),PlaceholderText="YYYY-MM-DD"};var to=new TextBox{Header=AppLanguage.Text("UTC end date (inclusive, optional)"),PlaceholderText="YYYY-MM-DD"};
        var uids=new CheckBox{Content=AppLanguage.Text("Allow UIDs for the entire archive (each send requires confirmation)"),IsChecked=true};var categories=new[]{AppLanguage.Text("Gacha"),AppLanguage.Text("Characters and weapons"),AppLanguage.Text("Challenges"),AppLanguage.Text("Chronicle")}.Select(x=>new CheckBox{Content=x,IsChecked=true}).ToArray();
        var body=new StackPanel{Spacing=6};body.Children.Add(new TextBlock{Text=AppLanguage.Text("Attaching or replacing game data opens a new chat. The previous chat is kept with its original evidence."),TextWrapping=TextWrapping.Wrap});
        foreach(var view in new UIElement[]{archive,account,from,to,uids})body.Children.Add(view);foreach(var box in categories)body.Children.Add(box);
        if(await Dialog(AppLanguage.Text("Attach archive data"),body,AppLanguage.Text("Prepare and attach"))!=ContentDialogResult.Primary)return;
        if(account.SelectedItem is AiAccountChoice a)state.SelectAccount(a.Id);AiDatasets data=AiDatasets.None;for(int i=0;i<4;i++)if(categories[i].IsChecked==true)data|=(AiDatasets)(1<<i);
        await state.PrepareAsync(Date(from.Text),Date(to.Text),data,uids.IsChecked==true);renderedTurns="";
    });
    private async void OnEvidence(object sender,RoutedEventArgs e)=>await UiAsync(async()=>
    {
        if(state.Session.Context is not {} c){await Dialog(AppLanguage.Text("Data"),AppLanguage.Text("No game data is attached."),AppLanguage.Text("OK"));return;}
        var list=new ListView{ItemsSource=c.Evidence,DisplayMemberPath="DisplayLabel",MaxHeight=220};var body=new StackPanel{Spacing=8};body.Children.Add(Preview(c.Json));body.Children.Add(list);
        if(await Dialog(AppLanguage.Text("Local data and evidence"),body,AppLanguage.Text("View selected evidence"))==ContentDialogResult.Primary&&list.SelectedItem is AiLocalEvidence reference)
        {var detail=await state.ReadEvidenceAsync(reference);await Dialog(AppLanguage.Text("Evidence ")+reference.Fact.Reference,Preview(detail.Availability+"\n"+JsonSerializer.Serialize(detail.Fact,AiJson.Options)),AppLanguage.Text("OK"));}
    });
    private async void OnSend(object sender,RoutedEventArgs e)=>await UiAsync(SendAsync);
    private async Task SendAsync()
    {
        await state.Session.LoadSettingsAsync();
        for(int attempt=0;attempt<2;attempt++)
        {
            var draft=state.CreateDraft(QuestionInput.Text);var body=new StackPanel{Spacing=8};
            body.Children.Add(new TextBlock{Text=AppLanguage.Format($"Recipient: {new Uri(draft.Settings.Endpoint,AiProtocols.ChatPath(draft.Settings.Protocol))}\nAPI: {AiProtocols.Label(draft.Settings.Protocol)}\nModel: {draft.Settings.Model}\nEarlier turns omitted from this request: {draft.OmittedTurns} (still saved locally).")+(draft.IncludesUids?AppLanguage.Text("\nThis request includes UIDs for the entire archive. Explicit consent is required."):AppLanguage.Text("\nThis request excludes UIDs from game data.")),TextWrapping=TextWrapping.Wrap});
            foreach(var file in draft.Attachments.Where(x=>x.IsImage))
            {using var stream=new MemoryStream(Convert.FromBase64String(file.ImageBase64!));var bitmap=new BitmapImage{DecodePixelHeight=180};await bitmap.SetSourceAsync(stream.AsRandomAccessStream());body.Children.Add(new Image{Source=bitmap,MaxHeight=140,Stretch=Stretch.Uniform});}
            body.Children.Add(new TextBlock{Text=draft.Tools.Count>0?AppLanguage.Format($"This request permits up to {draft.Preferences.MaxToolCalls} queries of attached local evidence or statistics. Results are sent to the service above."):AppLanguage.Text("Tool calls are disabled for this request."),TextWrapping=TextWrapping.Wrap});
            body.Children.Add(Preview(draft.Preview));
            var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=AppLanguage.Text("Confirm this request"),Content=new ScrollViewer{Content=body,MaxHeight=540},PrimaryButtonText=draft.IncludesUids?AppLanguage.Text("Agree to include UIDs and send"):AppLanguage.Text("Send"),SecondaryButtonText=draft.IncludesUids?AppLanguage.Text("Use reference IDs instead"):"",CloseButtonText=AppLanguage.Text("Cancel"),DefaultButton=ContentDialogButton.Close};AutomationProperties.SetAutomationId(dialog,"AiSendReview");
            var result=await dialog.ShowAsync();
            if(result==ContentDialogResult.Secondary)
            {
                await state.Session.UseAnonymousContextAsync();continue;
            }
            if(result==ContentDialogResult.Primary){ScrollToBottom();await state.GenerateAsync(draft,true,draft.IncludesUids);QuestionInput.Text=state.Session.DraftText;}return;
        }
    }
    private void OnComposerKey(object sender,Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {if(e.Key==VirtualKey.Enter&&(GetKeyState(0x10)&0x8000)==0){e.Handled=true;_=UiAsync(SendAsync);}}
    private async void OnExport(object sender,RoutedEventArgs e)=>await UiAsync(async()=>
    {var file=await files.PickSaveFileAsync($"furina-chat-{DateTime.Now:yyyyMMdd-HHmmss}","Markdown",".md");if(file is not null)await FileIO.WriteTextAsync(file,state.Session.CreateMarkdownReport());});
    private Task<ContentDialogResult> Dialog(string title,object body,string primary)=>new ContentDialog{XamlRoot=XamlRoot,Title=title,Content=body,PrimaryButtonText=primary,CloseButtonText=AppLanguage.Text("Cancel"),DefaultButton=ContentDialogButton.Close}.ShowAsync().AsTask();
    private static TextBox Preview(string value)=>new(){IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=300,MinWidth=400,Text=value};
    private static DateOnly? Date(string value)=>string.IsNullOrWhiteSpace(value)?null:DateOnly.TryParseExact(value,"yyyy-MM-dd",out var date)?date:throw new AiAnalysisException(AppLanguage.Text("Use YYYY-MM-DD for dates."));
    private async Task UiAsync(Func<Task> work)
    {try{await work();}catch(OperationCanceledException){}catch(Exception e){notifications.Publish(new(NotificationSeverity.Warning,NotificationCategory.System,AppLanguage.Text("AI Chat"),e is AiAnalysisException?e.Message:AppLanguage.Text("The chat action did not complete. Try again.")));}finally{Render();}}
}
