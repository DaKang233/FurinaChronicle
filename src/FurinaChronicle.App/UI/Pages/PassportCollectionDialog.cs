// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.Collection;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.App.UI.Pages;

internal sealed class PassportCollectionDialog : ContentPage
{
    private readonly PassportCollection collection;
    private readonly CollectionPassportRow[] available;
    private readonly PassportSelection? preferred;
    private readonly CancellationToken token;
    private readonly VerticalStackLayout passports = new() { Spacing = 6, AutomationId = "CollectionPassportList" };
    private readonly VerticalStackLayout roles = new() { Spacing = 6, AutomationId = "CollectionRoleList" };
    private readonly Label status = new() { FontSize = 12 };
    private readonly Button confirm = new() { Text = AppLanguage.Text("Confirm and collect"), AutomationId = "CollectionConfirm", IsEnabled = false };
    private readonly TaskCompletionSource<PassportSelection?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? roleRequest;
    private Guid? currentPassport;
    private PassportSelection? choice;
    private bool started;
    private bool closing;

    public static Task<(CollectionPassportRole? Choice, string? Error)> ChooseAsync(
        Page owner, PassportCollection collection, PassportCollectionAccess access, CancellationToken token = default,
        Action<bool>? setPresentingModal = null) =>
        collection.ChooseAsync(access,
            (logins, preferred, ct) => ShowAsync(owner, collection, logins, preferred, ct, setPresentingModal), token);

    public static async Task<(PassportAccount? Passport, PreparedCollectionTarget? Target, string? Error)> PrepareAsync(
        Page owner, PassportCollection collection, PassportCollectionAccess access, Guid? archiveId, CancellationToken token,
        Action<bool> setPresentingModal)
    {
        if (archiveId is not Guid id) return (null, null, AppLanguage.Text("Select an archive first."));
        var (choice, error) = await ChooseAsync(owner, collection, access, token, setPresentingModal);
        if (choice is null) return (null, null, error);
        try
        {
            var target = await collection.PrepareAsync(id, choice, token);
            token.ThrowIfCancellationRequested();
            return (choice.Passport, target, null);
        }
        catch (InvalidOperationException)
        {
            return (null, null, AppLanguage.Text("Check that the archive still exists and resolve any account with the same UID in Archives and accounts."));
        }
    }

    private static async Task<PassportSelection?> ShowAsync(Page owner, PassportCollection collection,
        IReadOnlyList<CollectionPassportRow> available, PassportSelection? preferred, CancellationToken token,
        Action<bool>? setPresentingModal)
    {
        token.ThrowIfCancellationRequested();
        var dialog = new PassportCollectionDialog(collection, available, preferred, token);
        setPresentingModal?.Invoke(true);
        try
        {
            await owner.Navigation.PushModalAsync(dialog);
            using var registration = token.Register(() => dialog.Dispatcher.Dispatch(() => _ = dialog.CloseAsync(null)));
            return await dialog.completion.Task;
        }
        finally
        {
            setPresentingModal?.Invoke(false);
        }
    }

    private PassportCollectionDialog(PassportCollection collection, IReadOnlyList<CollectionPassportRow> available,
        PassportSelection? preferred, CancellationToken token)
    {
        this.collection = collection;
        this.available = available.ToArray();
        this.preferred = preferred;
        this.token = token;
        Title = AppLanguage.Text("Select a game account");
        SafeAreaEdges = Microsoft.Maui.SafeAreaEdges.All;
        var cancel = new Button { Text = AppLanguage.Text("Cancel"), AutomationId = "CollectionCancel" };
#if ANDROID
        SetDynamicResource(StyleProperty, "MobileModal");
        confirm.SetDynamicResource(StyleProperty, "MobileButton");
        cancel.SetDynamicResource(StyleProperty, "MobileTonal");
#endif
        cancel.Clicked += async (_, _) => await CloseAsync(null);
        confirm.Clicked += async (_, _) => await CloseAsync(choice);
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitionCollection(new(GridLength.Star), new(GridLength.Star)), ColumnSpacing = 8 };
        buttons.Add(cancel);
        buttons.Add(confirm, 1);
        var body = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    new Label { Text = Title, FontSize = 22, FontAttributes = FontAttributes.Bold },
                    new Label { Text = AppLanguage.Text("Choose the passport and character for this collection. Your default selection stays the same."), FontSize = 12, Opacity = 0.8 },
                    passports,
                    new Label { Text = AppLanguage.Text("Select a character"), FontAttributes = FontAttributes.Bold },
                    status,
                    roles,
                },
            },
        };
        var layout = new Grid
        {
            Padding = 20, RowSpacing = 8,
            RowDefinitions = new RowDefinitionCollection(new(GridLength.Star), new(GridLength.Auto)),
        };
#if ANDROID
        layout.Padding = new Thickness(16, 12);
        layout.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb("#F5F5FB"), Color.FromArgb("#16151D"));
#endif
        layout.Add(body);
        layout.Add(buttons, 0, 1);
        Content = layout;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (started) return;
        started = true;
        var row = available.FirstOrDefault(item => item.Id == preferred?.PassportAccountId) ?? available[0];
        await SelectPassportAsync(row);
    }

    protected override void OnDisappearing()
    {
        roleRequest?.Cancel();
        if (!closing) completion.TrySetResult(null);
        base.OnDisappearing();
    }

    private async Task CloseAsync(PassportSelection? selected)
    {
        if (closing) return;
        closing = true;
        roleRequest?.Cancel();
        try
        {
            if (Navigation.ModalStack.LastOrDefault() == this) await Navigation.PopModalAsync();
            completion.TrySetResult(selected);
        }
        catch (Exception error)
        {
            completion.TrySetException(error);
        }
    }

    private async Task SelectPassportAsync(CollectionPassportRow row)
    {
        if (currentPassport == row.Id || closing) return;
        roleRequest?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        roleRequest = request;
        currentPassport = row.Id;
        choice = null;
        confirm.IsEnabled = false;
        DrawPassports();
        roles.Children.Clear();
        status.Text = AppLanguage.Text("Loading game characters…");
        try
        {
            var profile = await collection.ReadPromptProfileAsync(row.Id, request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (profile is not null)
            {
                available[Array.FindIndex(available, item => item.Id == row.Id)] = row with { Name = profile.DisplayName, AvatarUrl = profile.AvatarUrl };
                DrawPassports();
            }
            var items = profile?.Roles ?? [];
            status.Text = items.Count == 0 ? AppLanguage.Text("This account has no linked Genshin Impact character.") : string.Empty;
            var selected = preferred is { GameUid: { } uid } && row.Id == preferred.PassportAccountId
                ? items.FirstOrDefault(role => role.Uid == uid) : items.FirstOrDefault();
            SelectRole(items, selected);
            if (profile is not null)
                await ShowRoleAvatarsAsync(row.Id, profile, request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
            {
                status.Text = AppLanguage.Text("Could not load game characters. Check your sign-in or select another passport.");
                currentPassport = null;
                DrawPassports();
            }
        }
        finally
        {
            if (roleRequest == request) roleRequest = null;
        }
    }

    private async Task ShowRoleAvatarsAsync(Guid passportId, PassportAccountProfile profile, CancellationToken requestToken)
    {
        try
        {
            var withAvatars = await collection.ReadPromptRoleAvatarsAsync(passportId, profile, requestToken);
            if (requestToken.IsCancellationRequested || ReferenceEquals(profile, withAvatars)) return;
            var selected = withAvatars.Roles.FirstOrDefault(role => role.Uid == choice?.GameUid);
            SelectRole(withAvatars.Roles, selected);
        }
        catch (Exception)
        {
            // Portraits are optional, and the binding list is already selectable.
        }
    }

    private void DrawPassports()
    {
        passports.Children.Clear();
        foreach (var item in available)
        {
            passports.Children.Add(CreateRow(item.Name, PassportCollection.PassportType(item.Realm), item.AvatarUrl,
                item.Id == currentPassport, () => SelectPassportAsync(item)));
        }
    }

    private void SelectRole(IReadOnlyList<PassportGameRole> items, PassportGameRole? selected)
    {
        choice = selected is not null && currentPassport is Guid id ? new(id, selected.Uid) : null;
        confirm.IsEnabled = choice is not null;
        roles.Children.Clear();
        foreach (var role in items)
        {
            string uid = AppLanguage.Format($"UID {role.Uid}");
            string region = ManagementTexts.RegionLabel(GameServerRegionResolver.Resolve(role.Uid));
            string details = string.Join(" | ", new[] { uid, AppLanguage.Text("Genshin Impact"), region,
                role.Level > 0 ? AppLanguage.Format($"Lv. {role.Level}") : string.Empty }.Where(value => value.Length > 0));
            roles.Children.Add(CreateRow(string.IsNullOrWhiteSpace(role.Nickname) ? uid : role.Nickname,
                details, role.AvatarUrl, role == selected, () => { SelectRole(items, role); return Task.CompletedTask; }));
        }
    }

    private static View CreateRow(string name, string details, Uri? portrait, bool selected, Func<Task> select)
    {
        var grid = new Grid { Padding = 8, ColumnSpacing = 10, MinimumHeightRequest = 56,
            ColumnDefinitions = new ColumnDefinitionCollection(new(40), new(GridLength.Star), new(GridLength.Auto)) };
        grid.Add(CreatePortrait(portrait));
        grid.Add(new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = name, FontAttributes = FontAttributes.Bold, LineBreakMode = LineBreakMode.WordWrap },
                new Label { Text = details, FontSize = 11, LineBreakMode = LineBreakMode.WordWrap },
            },
        }, 1);
        grid.Add(new Label { Text = selected ? "✓" : string.Empty, VerticalOptions = LayoutOptions.Center }, 2);
        var button = new Button { BackgroundColor = Colors.Transparent, BorderWidth = 0, TextColor = Colors.Transparent };
        SemanticProperties.SetDescription(button, $"{name}, {details}");
        button.Clicked += async (_, _) => await select();
        Grid.SetColumnSpan(button, 3);
        grid.Children.Add(button);
#if ANDROID
        var card = new Border { Content = grid, Padding = 3 };
        card.SetDynamicResource(StyleProperty, "MobileCard");
        if (selected)
            card.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb("#E8E2FF"), Color.FromArgb("#40365F"));
        return card;
#else
        return new Border { Content = grid, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(8) } };
#endif
    }

    private static Border CreatePortrait(Uri? portrait)
    {
        View avatar = PassportAvatar.IsTrusted(portrait) ? new Image { Source = ImageSource.FromUri(portrait), Aspect = Aspect.AspectFill }
            : new Image { Source = "mobile_profile.png", Margin = 8 };
        return new Border
        {
            WidthRequest = 40, HeightRequest = 40, VerticalOptions = LayoutOptions.Center,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(20) }, Content = avatar,
        };
    }
}
