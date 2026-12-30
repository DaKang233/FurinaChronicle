// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.Ai;

public sealed partial class AiSettingsView
{
    private View BuildMobileSettings()
    {
        var layout = new Grid
        {
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
            Padding = new Thickness(16, 8, 16, 0),
            MaximumWidthRequest = 720
        };
        var tabs = new MobileSegments();
        layout.Add(tabs);
        var models = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(0, 12, 0, 28) };
        var preferences = new VerticalStackLayout { Spacing = 12, Padding = models.Padding };
        var providersScroll = new ScrollView { Content = models };
        var defaultsScroll = new ScrollView { Content = preferences };
        layout.Add(providersScroll, 0, 1);
        layout.Add(defaultsScroll, 0, 1);
        tabs.Configure(index =>
        {
            providersScroll.IsVisible = index == 0;
            defaultsScroll.IsVisible = index == 1;
        }, AppLanguage.Text("Provider & model"), AppLanguage.Text("Chat defaults"));

        models.Add(Hint(AppLanguage.Text("Save changes before switching profiles. The saved model becomes the default for new chats. Existing chats keep their models. Changing the address or protocol requires a new key.")));
        var provider = Section(models, AppLanguage.Text("Provider"));
        provider.Add(providers);
        provider.Add(Action(AppLanguage.Text("Add provider"), () => { state.NewProvider(); Fill(); return Task.CompletedTask; }, "AiAddProvider"));
        provider.Add(Hint(AppLanguage.Text("Provider name")));
        provider.Add(name);
        provider.Add(Hint(AppLanguage.Text("API type")));
        provider.Add(protocol);
        provider.Add(Hint(AppLanguage.Text("API base URL")));
        provider.Add(address);
        provider.Add(key);
        var management = new VerticalStackLayout { Spacing = 10 };
        management.Add(Action(AppLanguage.Text("Remove provider key"), ClearProviderKeyAsync, "AiClearKey", "MobileDanger"));
        management.Add(Action(AppLanguage.Text("Delete model"), DeleteModelAsync, "AiDeleteModel", "MobileDanger"));
        management.Add(Action(AppLanguage.Text("Delete provider"), DeleteProviderAsync, "AiDeleteProvider", "MobileDanger"));

        var profile = Section(models, AppLanguage.Text("Model"));
        profile.Add(profiles);
        profile.Add(Action(AppLanguage.Text("Add model"), () => { state.NewModel(); Fill(); return Task.CompletedTask; }, "AiAddModel"));
        profile.Add(Hint(AppLanguage.Text("Model display name (optional)")));
        profile.Add(alias);
        profile.Add(Hint(AppLanguage.Text("Model ID")));
        profile.Add(model);
        profile.Add(Action(AppLanguage.Text("Get model list"), DiscoverAsync, "AiDiscoverModels"));
        profile.Add(Check(images, AppLanguage.Text("This model accepts images")));

        var parameters = new VerticalStackLayout { Spacing = 6 };
        parameters.Add(Hint(AppLanguage.Text("Context character limit")));
        parameters.Add(budget);
        parameters.Add(Hint(AppLanguage.Text("Output token limit")));
        parameters.Add(output);
        parameters.Add(thinkingRow = Check(thinking, AppLanguage.Text("Disable thinking for services with a thinking parameter")));
        parameters.Add(ollamaLabel);
        parameters.Add(context);
        parameters.Add(cpuRow = Check(cpu, AppLanguage.Text("Run Ollama on CPU only")));
        models.Add(new MobileDisclosure { Title = AppLanguage.Text("Model parameters"), Body = parameters });
        models.Add(Action(AppLanguage.Text("Save AI settings"), SaveProfileAsync, "AiSaveSettings", "MobileButton"));

        models.Add(new MobileDisclosure { Title = AppLanguage.Text("Remove keys or profiles"), Body = management });

        var defaults = Section(preferences, AppLanguage.Text("Chat defaults"));
        defaults.Add(userName);
        defaults.Add(Hint(AppLanguage.Text("System prompt")));
        defaults.Add(systemPrompt);
        var tools = Section(preferences, AppLanguage.Text("Local tools"));
        tools.Add(Check(allowTools, AppLanguage.Text("Allow read-only lookups in attached local archives")));
        tools.Add(Hint(AppLanguage.Text("Set the tool-call limit per message from 0 to 500. Zero disables tools. Lookups use the attached evidence and statistics only and send results to the selected service.")));
        tools.Add(maxTools);
        preferences.Add(Action(AppLanguage.Text("Save chat defaults"), SaveChatDefaultsAsync, "AiSaveChatPreferences", "MobileButton"));

        status.SetDynamicResource(StyleProperty, "MobileNote");
        status.Margin = new Thickness(0, 6);
        layout.Add(new ScrollView { Content = status, MaximumHeightRequest = 76 }, 0, 2);
        return layout;
    }

    private static VerticalStackLayout Section(VerticalStackLayout owner, string heading)
    {
        var title = new Label { Text = heading };
        title.SetDynamicResource(StyleProperty, "MobileHeading");
        var body = new VerticalStackLayout { Spacing = 8, Children = { title } };
        var border = new Border { Content = body };
        border.SetDynamicResource(StyleProperty, "MobileCard");
        owner.Add(border);
        return body;
    }

    private Button Action(string caption, Func<Task> execute, string id, string style = "MobileTonal")
    {
        var button = Command(caption, execute, id);
        button.SetDynamicResource(StyleProperty, style);
        return button;
    }

    private static Label Hint(string text)
    {
        var label = new Label { Text = text };
        label.SetDynamicResource(StyleProperty, "MobileCaption");
        return label;
    }
}
