// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Ai;
using FurinaChronicle.Services.Ai;
namespace FurinaChronicle.App.Ai;
public sealed partial class AiSettingsView : ContentView
{
    private readonly AiSettingsState state;
    private bool filling;
    private readonly Picker providers=new UI.Controls.MobilePicker(){Title=AppLanguage.Text("Provider"),ItemDisplayBinding=new Binding("Label"),AutomationId="AiProviderProfiles"},profiles=new UI.Controls.MobilePicker(){Title=AppLanguage.Text("Saved models"),ItemDisplayBinding=new Binding("Label"),AutomationId="AiModelProfiles"};
    private readonly Entry name=new(){Placeholder=AppLanguage.Text("Provider name"),AutomationId="AiProviderName"},alias=new(){Placeholder=AppLanguage.Text("Model display name (optional)"),AutomationId="AiModelName"};
    private readonly Picker protocol=new UI.Controls.MobilePicker(){Title=AppLanguage.Text("API type"),AutomationId="AiProtocol",ItemDisplayBinding=new Binding("Label")};
    private readonly Entry userName=new(){Placeholder=AppLanguage.Text("User display name (local messages only)"),AutomationId="AiUserDisplayName"};
    private readonly Editor systemPrompt=new(){Placeholder=AppLanguage.Text("System prompt"),HeightRequest=140,AutomationId="AiSystemPrompt"};
    private readonly CheckBox allowTools=new();
    private readonly Entry maxTools=new(){Keyboard=Keyboard.Numeric,AutomationId="AiMaxToolCalls"};
    private readonly Entry address=new(){Placeholder=AppLanguage.Text("API base URL"),AutomationId="AiBaseAddress"},model=new(){Placeholder=AppLanguage.Text("Model ID"),AutomationId="AiModel"},key=new(){Placeholder=AppLanguage.Text("Provider API key (leave blank to keep)"),IsPassword=true,IsTextPredictionEnabled=false,AutomationId="AiApiKey"};
    private readonly Entry budget=new(){Keyboard=Keyboard.Numeric},output=new(){Keyboard=Keyboard.Numeric},context=new(){Keyboard=Keyboard.Numeric};
    private readonly CheckBox images=new(),thinking=new(),cpu=new();
    private View? thinkingRow,cpuRow;private readonly Label ollamaLabel=new(){Text=AppLanguage.Text("Ollama context tokens")};
    private readonly Label status=new();
    public AiSettingsView(AiSettingsState state)
    {
        this.state = state;
        allowTools.AutomationId = "AiAllowLocalTools";
#if ANDROID
        Content = BuildMobileSettings();
#else
        var body=new VerticalStackLayout{Spacing=8};Content=body;
        body.Add(new Label{Text=AppLanguage.Text("Chat defaults"),FontSize=20,FontAttributes=FontAttributes.Bold});
        body.Add(userName);body.Add(systemPrompt);body.Add(Check(allowTools,AppLanguage.Text("Allow read-only lookups in attached local archives")));
        body.Add(new Label{Text=AppLanguage.Text("Set the tool-call limit per message from 0 to 500. Zero disables tools. Lookups use the attached evidence and statistics only and send results to the selected service.")});body.Add(maxTools);
        body.Add(Command(AppLanguage.Text("Save chat defaults"),SaveChatDefaultsAsync,"AiSaveChatPreferences"));
        body.Add(new Label{Text=AppLanguage.Text("AI providers and models"),FontSize=20,FontAttributes=FontAttributes.Bold});
        body.Add(new Label{Text=AppLanguage.Text("Save changes before switching profiles. The saved model becomes the default for new chats. Existing chats keep their models. Changing the address or protocol requires a new key.")});
        body.Add(providers);body.Add(Row(Command(AppLanguage.Text("Add provider"),()=>{state.NewProvider();Fill();return Task.CompletedTask;},"AiAddProvider"),Command(AppLanguage.Text("Delete provider"),DeleteProviderAsync,"AiDeleteProvider")));
        foreach(var v in new View[]{name,protocol,address,key,profiles})body.Add(v);
        body.Add(Row(Command(AppLanguage.Text("Add model"),()=>{state.NewModel();Fill();return Task.CompletedTask;},"AiAddModel"),Command(AppLanguage.Text("Delete model"),DeleteModelAsync,"AiDeleteModel")));
        foreach(var v in new View[]{alias,model,new Label{Text=AppLanguage.Text("Context character limit / output token limit")},budget,output,Check(images,AppLanguage.Text("This model accepts images")),thinkingRow=Check(thinking,AppLanguage.Text("Disable thinking for services with a thinking parameter")),ollamaLabel,context,cpuRow=Check(cpu,AppLanguage.Text("Run Ollama on CPU only"))})body.Add(v);
        body.Add(Command(AppLanguage.Text("Save AI settings"),SaveProfileAsync,"AiSaveSettings"));
        body.Add(Command(AppLanguage.Text("Get model list"),DiscoverAsync,"AiDiscoverModels"));body.Add(Command(AppLanguage.Text("Remove provider key"),ClearProviderKeyAsync,"AiClearKey"));body.Add(status);
#endif
        protocol.SelectedIndexChanged+=(_,_)=>UpdateProtocolFields();
        providers.SelectedIndexChanged+=(_,_)=>{if(!filling&&providers.SelectedItem is AiProviderProfile p){state.EditProvider(p.Id);Fill();}};
        profiles.SelectedIndexChanged+=(_,_)=>{if(!filling&&profiles.SelectedItem is AiModelProfile m){state.EditModel(m.Id);Fill();}};
    }
    private async Task SaveChatDefaultsAsync()
    {
        await state.SavePreferencesAsync(new(userName.Text?.Trim()??"",systemPrompt.Text??"",allowTools.IsChecked,Number(maxTools.Text)));
        FillPreferences();
        status.Text=AppLanguage.Text("Chat defaults saved.");
    }

    private async Task SaveProfileAsync()
    {
        await state.SaveProfileAsync(name.Text??"",alias.Text??"",Inputs(),string.IsNullOrWhiteSpace(key.Text)?null:key.Text);
        Fill();
        status.Text=AppLanguage.Text("Saved as the default model for new chats.");
    }

    private async Task ClearProviderKeyAsync()
    {
        await state.ClearKeyAsync(Inputs());
        key.Text="";
        status.Text=AppLanguage.Text("Removed the key for the provider’s current address.");
    }

    private Page Host
    {
        get
        {
            for(Element? element=this; element is not null; element=element.Parent)
                if(element is Page page) return page;
            throw new AiAnalysisException(AppLanguage.Text("This page is still loading."));
        }
    }
    private static View Row(params View[] views){var g=new Grid{ColumnSpacing=6,ColumnDefinitions={new(GridLength.Star),new(GridLength.Star)}};for(int i=0;i<views.Length;i++){Grid.SetColumn(views[i],i);g.Add(views[i]);}return g;}
    private Button Command(string label,Func<Task> action,string id){var b=new Button{Text=label,AutomationId=id};b.Clicked+=async(_,_)=>await Run(action);return b;}
    public async Task LoadAsync()=>await Run(async()=>{await state.LoadAsync();Fill();FillPreferences();});
    private void Fill()
    {
        filling=true;
        try
        {
            var p=state.EditingProvider;var s=state.Settings;
            providers.ItemsSource=state.Catalog.Providers.ToArray();providers.SelectedItem=state.Catalog.Find(p?.Id);
            profiles.ItemsSource=p?.Models.ToArray();profiles.SelectedItem=p?.Models.FirstOrDefault(m=>m.Id==state.EditingModelId);
            name.Text=p?.Name??"";alias.Text=p?.Models.FirstOrDefault(m=>m.Id==state.EditingModelId)?.Name??"";
            var choices=AiProtocols.Choices(s.Protocol).ToArray();protocol.ItemsSource=choices;protocol.SelectedItem=choices.First(x=>x.Value==s.Protocol);address.Text=s.BaseAddress;model.Text=s.Model;budget.Text=s.ContextCharacters.ToString();output.Text=s.MaxOutputTokens.ToString();context.Text=s.OllamaContextTokens.ToString();cpu.IsChecked=s.CpuOnly;thinking.IsChecked=s.DisableCompatibleThinking;images.IsChecked=s.SupportsImages;key.Text="";
        }
        finally{filling=false;}
    }
    private void FillPreferences(){var p=state.Catalog.Preferences;userName.Text=p.UserDisplayName;systemPrompt.Text=p.SystemPrompt;allowTools.IsChecked=p.AllowLocalTools;maxTools.Text=p.MaxToolCalls.ToString();}
    private void UpdateProtocolFields(){var p=(protocol.SelectedItem as AiProtocolChoice)?.Value;if(thinkingRow is not null)thinkingRow.IsVisible=p==AiProtocol.OpenAiCompatible;ollamaLabel.IsVisible=context.IsVisible=p==AiProtocol.Ollama;if(cpuRow is not null)cpuRow.IsVisible=p==AiProtocol.Ollama;}
    private AiServiceSettings Inputs()=>state.Settings with {Protocol=(protocol.SelectedItem as AiProtocolChoice)?.Value??AiProtocol.OpenAiCompatible,BaseAddress=address.Text?.Trim()??"",Model=model.Text?.Trim()??"",ContextCharacters=Number(budget.Text),MaxOutputTokens=Number(output.Text),OllamaContextTokens=Number(context.Text),CpuOnly=cpu.IsChecked,DisableCompatibleThinking=thinking.IsChecked,SupportsImages=images.IsChecked};
    private async Task DiscoverAsync()
    {
        var choices=await state.ModelsAsync(Inputs(),string.IsNullOrWhiteSpace(key.Text)?null:key.Text);
        string? selected=await Host.DisplayActionSheetAsync(AppLanguage.Text("Models (without sending chat)"),AppLanguage.Text("Cancel"),null,choices.ToArray());
        if(choices.Contains(selected)){model.Text=selected;if(string.IsNullOrWhiteSpace(alias.Text))alias.Text=selected;status.Text=AppLanguage.Text("Model selected. Save to apply it and check whether it supports images.");}
    }
    private async Task DeleteProviderAsync(){if(!await Host.DisplayAlertAsync(AppLanguage.Text("Delete this provider?"),AppLanguage.Text("Delete this profile and the key for its current address? Chats are kept. Select another provider before sending from an affected chat."),AppLanguage.Text("Delete"),AppLanguage.Text("Cancel")))return;await state.DeleteProviderAsync();Fill();status.Text=AppLanguage.Text("Provider deleted. Chats are kept.");}
    private async Task DeleteModelAsync(){if(!await Host.DisplayAlertAsync(AppLanguage.Text("Delete this model profile?"),AppLanguage.Text("Previous responses are kept. Select another model before sending from an affected chat."),AppLanguage.Text("Delete"),AppLanguage.Text("Cancel")))return;await state.DeleteModelAsync();Fill();}
    private static int Number(string? text)=>int.TryParse(text,out int n)?n:throw new AiAnalysisException(AppLanguage.Text("Enter a valid whole number."));
    private static View Check(CheckBox box,string text){var g=new Grid{ColumnDefinitions={new(GridLength.Auto),new(GridLength.Star)}};g.Add(box);var l=new Label{Text=text,VerticalOptions=LayoutOptions.Center};Grid.SetColumn(l,1);g.Add(l);return g;}
    private async Task Run(Func<Task> action){IsEnabled=false;try{await action();}catch(Exception e){status.Text=e is AiAnalysisException?e.Message:AppLanguage.Text("Could not apply AI settings.");}finally{IsEnabled=true;}}
}
