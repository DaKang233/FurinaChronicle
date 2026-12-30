// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.Collection;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.HistoryDomains;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.App.UI.Pages;

public partial class ChallengeHistoryPage : ContentPage
{
    private const int PageSize = 20;
    private readonly IPlayerArchiveRepository archives;
    private readonly IGameAccountRepository accounts;
    private readonly IArchiveDomainHistoryStore history;
    private readonly PassportCollection passportCollection;
    private readonly IDomainMetadataService metadata;
    private readonly ValidateSpiralAbyssCollection validation;
    private readonly ValidateChallengeModeCollection modeValidation;
    private readonly CollectSpiralAbyss businessAbyss;
    private readonly CollectChallengeMode businessModes;
    private CancellationTokenSource? operation;
    private bool presentingModal;
    private CancellationTokenSource? detailRequest;
    private int offset;
    private int total;
    private IReadOnlyList<ChallengeObservation> loadedObservations =
        Array.Empty<ChallengeObservation>();

    public ChallengeHistoryPage(
        IPlayerArchiveRepository archives,
        IGameAccountRepository accounts,
        IArchiveDomainHistoryStore history,
        PassportCollection passportCollection,
        IDomainMetadataService metadata,
        ValidateSpiralAbyssCollection validation,
        ValidateChallengeModeCollection modeValidation,
        CollectSpiralAbyss businessAbyss,
        CollectChallengeMode businessModes)
    {
        InitializeComponent();
        this.archives = archives;
        this.accounts = accounts;
        this.history = history;
        this.passportCollection = passportCollection;
        this.metadata = metadata;
        this.validation = validation;
        this.modeValidation = modeValidation;
        this.businessAbyss = businessAbyss;
        this.businessModes = businessModes;

#if ANDROID
        ModePicker.Configure(_ => { if (IsLoaded) OnModeChanged(this, EventArgs.Empty); },
            AppLanguage.Text("Abyss"), AppLanguage.Text("Theater"), AppLanguage.Text("Onslaught"));
#else
        ModePicker.ItemsSource = new[]
        {
            AppLanguage.Text("Spiral Abyss"),
            AppLanguage.Text("Imaginarium Theater"),
            AppLanguage.Text("Stygian Onslaught"),
        };
        ModePicker.SelectedIndex = 0;
#endif
        ArchivePicker.ItemDisplayBinding = new Binding(nameof(PlayerArchive.Name));
        AccountPicker.ItemDisplayBinding = new Binding(nameof(GameAccount.Uid));
#if !ANDROID
        PeriodPicker.ItemsSource = new[] { AppLanguage.Text("Current season"), AppLanguage.Text("Previous season") };
        PeriodPicker.SelectedIndex = 0;
#endif
        UpdatePaging();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RunAsync(async ct =>
        {
            Guid? selectedArchiveId = (ArchivePicker.SelectedItem as PlayerArchive)?.Id;
            var items = (await archives.GetAllAsync(ct)).ToList();
            ArchivePicker.ItemsSource = items;
            ArchivePicker.SelectedItem = items.FirstOrDefault(archive => archive.Id == selectedArchiveId)
                ?? items.FirstOrDefault();
            await LoadAccountsAsync(ct);
        });
    }

    protected override void OnDisappearing()
    {
        if (!presentingModal)
        {
            operation?.Cancel();
            detailRequest?.Cancel();
        }
        base.OnDisappearing();
    }

    private async void OnArchiveChanged(object? sender, EventArgs e) =>
        await RunAsync(async ct =>
        {
            await LoadAccountsAsync(ct);
        });

    private async void OnAccountChanged(object? sender, EventArgs e) =>
        await RunAsync(async ct =>
        {
            ClearHistory();
            await LoadHistoryAsync(0, ct);
        });

    private async void OnPreviousClicked(object? sender, EventArgs e) =>
        await RunAsync(ct => LoadHistoryAsync(Math.Max(0, offset - PageSize), ct));

    private async void OnNextClicked(object? sender, EventArgs e) =>
        await RunAsync(ct => LoadHistoryAsync(offset + PageSize, ct));

    private async void OnValidateClicked(object? sender, EventArgs e) =>
        await RunAsync(async ct =>
        {
            var (passport, prepared, error) = await ChooseCollectionTargetAsync(ct);
            if (passport is null || prepared is null)
            {
                StatusLabel.Text = error ?? AppLanguage.Text("Operation canceled.");
                return;
            }
            var target = prepared.Account;

            ChallengeMode mode = SelectedMode();
            if (mode != ChallengeMode.SpiralAbyss)
            {
                await ValidateModeAsync(target, passport, mode, ct);
                return;
            }

#if ANDROID
            var period = validatePreviousSeason ? SpiralAbyssPeriod.Previous : SpiralAbyssPeriod.Current;
#else
            var period = PeriodPicker.SelectedIndex == 1
                ? SpiralAbyssPeriod.Previous : SpiralAbyssPeriod.Current;
#endif
            StatusLabel.Text = AppLanguage.Text("Checking challenge results in a test database…");
            SpiralAbyssValidationResult result = await validation.ExecuteAsync(target, passport, period, ct, PresentVerificationAsync);
            if (result.First.Commit?.Status != ChangeExecutionStatus.Applied)
            {
                StatusLabel.Text = DescribeFailure(result.First);
                return;
            }

            string repeat = result.Repeated switch
            {
                { Commit.Status: ChangeExecutionStatus.NoOp } => AppLanguage.Text("No changes in subsequent refresh"),
                { Status: SpiralAbyssCollectionStatus.VerificationRequired } =>
                    AppLanguage.Text("Initial collection completed. Subsequent refresh requires verification."),
                { } repeated => AppLanguage.Format($"Subsequent refresh · {DescribeFailure(repeated)}"),
                null => AppLanguage.Text("Initial collection completed"),
            };
            var summaries = result.ReopenedObservations.Select(observation =>
                AppLanguage.Format($"Season {observation.SeasonId} · {observation.SpiralAbyssStatistics?.TotalStars ?? observation.SpiralAbyssFloors.Sum(floor => floor.Stars)} stars"));
            StatusLabel.Text = $"隔离采集已写入 · {repeat} · 重开读回 {result.ReopenedObservations.Count} 条\n" +
                string.Join("、", summaries);
        });

    private async void OnModeChanged(object? sender, EventArgs e)
    {
#if !ANDROID
        PeriodPicker.IsEnabled = SelectedMode() == ChallengeMode.SpiralAbyss;
#endif
        await RunAsync(ct => LoadHistoryAsync(0, ct));
    }

    private ChallengeMode SelectedMode() => ModePicker.SelectedIndex switch
    {
        1 => ChallengeMode.ImaginariumTheater,
        2 => ChallengeMode.StygianOnslaught,
        _ => ChallengeMode.SpiralAbyss,
    };

    private async Task ValidateModeAsync(
        GameAccount target,
        PassportAccount passport,
        ChallengeMode mode,
        CancellationToken ct)
    {
        StatusLabel.Text = AppLanguage.Text("Checking challenge data in a test database…");
        ChallengeModeValidationResult result =
            await modeValidation.ExecuteAsync(target, passport, mode, ct, PresentVerificationAsync);
        if (result.First.Commit?.Status != ChangeExecutionStatus.Applied)
        {
            StatusLabel.Text = DescribeModeFailure(result.First);
            return;
        }

        string repeat = result.Repeated switch
        {
            { Commit.Status: ChangeExecutionStatus.NoOp } => AppLanguage.Text("No changes in subsequent refresh"),
            { } repeated => AppLanguage.Format($"Subsequent refresh · {DescribeModeFailure(repeated)}"),
            null => AppLanguage.Text("Initial collection completed"),
        };
        string summaries = string.Join(
            "、",
            result.ReopenedObservations.Select(observation =>
                AppLanguage.Format($"{ChallengeObservationCard.ModeName(observation.Mode)} · Season {observation.SeasonId} · {observation.Stages.Count + observation.MultiplayerStages.Count} results")));
        StatusLabel.Text =
            $"隔离采集已写入 · {repeat} · 重开读回 " +
            $"{result.ReopenedObservations.Count} 条\n{summaries}";
    }

    private static string DescribeModeFailure(ChallengeModeCollectionResult result)
    {
        string message = result.Status switch
        {
            SpiralAbyssCollectionStatus.AccessDenied => AppLanguage.Text("Access to challenge data is restricted"),
            SpiralAbyssCollectionStatus.VerificationRequired => AppLanguage.Text("The results service requires verification"),
            SpiralAbyssCollectionStatus.VerificationCanceled => AppLanguage.Text("Miyoushe verification canceled"),
            SpiralAbyssCollectionStatus.VerificationFailed => AppLanguage.Text("Miyoushe verification failed. Try again."),
            SpiralAbyssCollectionStatus.AuthenticationRequired => AppLanguage.Text("The account session is invalid"),
            SpiralAbyssCollectionStatus.RoleNotBound => AppLanguage.Text("This character is not linked to the selected account"),
            SpiralAbyssCollectionStatus.UnsupportedRealm => AppLanguage.Text("The selected account and character are on different servers"),
            SpiralAbyssCollectionStatus.NotUnlocked => AppLanguage.Text("This challenge is locked"),
            SpiralAbyssCollectionStatus.Empty => AppLanguage.Text("No results for this mode"),
            SpiralAbyssCollectionStatus.IncompleteSeason => AppLanguage.Text("Current or previous season details are incomplete. Try collecting them again later."),
            SpiralAbyssCollectionStatus.InvalidResponse => AppLanguage.Text("The official results could not be verified. Check for an app update."),
            SpiralAbyssCollectionStatus.RateLimited => AppLanguage.Text("Too many requests"),
            SpiralAbyssCollectionStatus.Unavailable => AppLanguage.Text("The challenge service is temporarily unavailable"),
            SpiralAbyssCollectionStatus.Received =>
                AppLanguage.Format($"Save result {result.Commit?.Status}"),
            _ => AppLanguage.Format($"Collection failed · {result.Status}"),
        };
        string detail = result.ProviderCode is int code
            ? AppLanguage.Format($" (code {code})")
            : result.HttpStatus is int http ? $"（HTTP {http}）" : string.Empty;
        return message + detail;
    }

    private Task<PassportGeetestResult?> PresentVerificationAsync(
        PassportGeetestChallenge challenge, CancellationToken cancellationToken) =>
        MainThread.InvokeOnMainThreadAsync(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            presentingModal = true;
            StatusLabel.Text = AppLanguage.Text("Complete the Miyoushe verification.");
            try
            {
                var answer = await GeetestVerificationPage.PresentAsync(Navigation, challenge, cancellationToken);
                if (answer is not null)
                {
                    StatusLabel.Text = AppLanguage.Text("Submitting verification and refreshing results…");
                }
                return answer;
            }
            finally
            {
                presentingModal = false;
            }
        });

    private async Task ShowCollectedAccountAsync(Guid accountId)
    {
        string message = StatusLabel.Text;
        try
        {
            await LoadAccountsAsync(CancellationToken.None, accountId);
        }
        catch (Exception)
        {
            StatusLabel.Text = message + AppLanguage.Text(" Reload this page.");
        }
    }

    private async Task LoadAccountsAsync(CancellationToken ct, Guid? preferredId = null)
    {
        ClearHistory();
        Guid? selectedId = preferredId ?? (AccountPicker.SelectedItem as GameAccount)?.Id;
        AccountPicker.ItemsSource = null;
        var items = ArchivePicker.SelectedItem is PlayerArchive archive
            ? (await accounts.GetByArchiveIdAsync(archive.Id, ct)).ToList()
            : new List<GameAccount>();
        AccountPicker.ItemsSource = items;
        AccountPicker.SelectedItem = items.FirstOrDefault(account => account.Id == selectedId)
            ?? await passportCollection.FindDefaultAccountAsync(items, ct)
            ?? items.FirstOrDefault();
        await LoadHistoryAsync(0, ct);
    }

    private async Task LoadHistoryAsync(int requestedOffset, CancellationToken ct)
    {
        if (AccountPicker.SelectedItem is not GameAccount account)
        {
            ClearHistory();
            return;
        }

        ClearHistory();
        var page = await history.GetChallengeObservationPageAsync(
            new(account.Id, SelectedMode(), Offset: requestedOffset, Limit: PageSize, CompleteSeasonsOnly: true), ct);
        if (requestedOffset > 0 && page.Items.Count == 0)
        {
            page = await history.GetChallengeObservationPageAsync(
                new(account.Id, SelectedMode(), Limit: PageSize, CompleteSeasonsOnly: true), ct);
        }
        offset = page.Offset;
        total = page.TotalCount;
        loadedObservations = page.Items;
        ObservationPicker.ItemsSource = page.Items
            .Select(DescribeObservationChoice)
            .ToList();
        ObservationPicker.SelectedIndex = page.Items.Count > 0 ? 0 : -1;
        await RenderObservationDetailAsync(ct);
    }

    private void ClearHistory()
    {
        detailRequest?.Cancel();
#if ANDROID
        Summary.IsVisible = false;
#endif
        HistoryList.ItemsSource = Array.Empty<ChallengeDetailSection>();
        loadedObservations = Array.Empty<ChallengeObservation>();
        ObservationPicker.ItemsSource = null;
        offset = total = 0;
    }

    private Task<(PassportAccount? Passport, PreparedCollectionTarget? Target, string? Error)>
        ChooseCollectionTargetAsync(CancellationToken token) =>
        PassportCollectionDialog.PrepareAsync(this, passportCollection,
            PassportCollectionAccess.GameRecord, (ArchivePicker.SelectedItem as PlayerArchive)?.Id,
            token, isVisible => presentingModal = isVisible);

    private async void OnRefreshClicked(object? sender, EventArgs e) =>
        await RunAsync(async ct =>
        {
            var (passport, prepared, error) = await ChooseCollectionTargetAsync(ct);
            if (passport is null || prepared is null)
            {
                StatusLabel.Text = error ?? AppLanguage.Text("Operation canceled.");
                return;
            }
            var target = prepared.Account;

            ChallengeMode mode = SelectedMode();
            StatusLabel.Text = AppLanguage.Text("Checking current and previous seasons…");
            ChangeExecutionStatus commitStatus;
            if (mode == ChallengeMode.SpiralAbyss)
            {
                SpiralAbyssCollectionResult result =
                    await businessAbyss.ExecuteRecentAsync(
                        target.PlayerArchiveId, target.Id, passport, ct,
                        PresentVerificationAsync, prepared);
                if (result.Commit?.Status is not (
                    ChangeExecutionStatus.Applied or
                    ChangeExecutionStatus.NoOp))
                {
                    StatusLabel.Text = DescribeFailure(result);
                    return;
                }
                commitStatus = result.Commit.Status;
            }
            else
            {
                ChallengeModeCollectionResult result =
                    await businessModes.ExecuteAsync(
                        target.PlayerArchiveId, target.Id, passport, mode, ct, prepared, PresentVerificationAsync);
                if (result.Commit?.Status is not (
                    ChangeExecutionStatus.Applied or
                    ChangeExecutionStatus.NoOp))
                {
                    StatusLabel.Text = DescribeModeFailure(result);
                    return;
                }
                commitStatus = result.Commit.Status;
            }
            StatusLabel.Text = AppLanguage.Format($"Refresh complete · Save result {commitStatus}");
            if (prepared.CreateAccount && commitStatus == ChangeExecutionStatus.Applied)
                StatusLabel.Text = AppLanguage.Text("A game account was added to this archive. ") + StatusLabel.Text;
            if (!prepared.CreateAccount || commitStatus == ChangeExecutionStatus.Applied)
                await ShowCollectedAccountAsync(target.Id);
        });
    private async void OnObservationChanged(object? sender, EventArgs e)
    {
        if (operation is null) await RenderObservationDetailAsync(CancellationToken.None);
    }

    private async Task RenderObservationDetailAsync(CancellationToken cancellationToken)
    {
        detailRequest?.Cancel();
#if ANDROID
        Summary.IsVisible = false;
#endif
        HistoryList.ItemsSource = Array.Empty<ChallengeDetailSection>();
        int index = ObservationPicker.SelectedIndex;
        if (index < 0 || index >= loadedObservations.Count) return;

        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        detailRequest = request;
        try
        {
            ChallengeObservation observation = loadedObservations[index];
            var view = await HistoryObservationViewBuilder.ChallengeAsync(
                observation, metadata, string.Empty, request.Token);
            request.Token.ThrowIfCancellationRequested();
            // The summary must scroll and refresh with the same snapshot as its details.
#if ANDROID
            SetSummary(view.Title, view.PeriodText, view.Evidence);
            HistoryList.ItemsSource = view.DetailSections;
#else
            ChallengeDetailSection[] sections =
            [
                new(view.Title, [view.Evidence, view.PeriodText], []),
                .. view.DetailSections,
            ];
            HistoryList.ItemsSource = sections;
            HistoryList.ScrollTo(0, animate: false);
#endif
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (!request.IsCancellationRequested) StatusLabel.Text = AppLanguage.Text("Could not display these results. Your saved data is still available.");
        }
        finally
        {
            if (ReferenceEquals(detailRequest, request)) detailRequest = null;
        }
    }

    private static string DescribeObservationChoice(
        ChallengeObservation observation)
    {
        string time = observation.Provenance.Timestamps.ObservedAt is { } observed
            ? observed.ToLocalTime().ToString("g")
            : AppLanguage.Text("Unknown time");
        return AppLanguage.Format($"{ChallengeObservationCard.ModeName(observation.Mode)} · Season {observation.SeasonId} · {time}");
    }
    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (operation is not null)
        {
            return;
        }
        using var cancellation = new CancellationTokenSource();
        operation = cancellation;
        Filters.IsEnabled = Paging.IsEnabled = false;
#if ANDROID
        Loading.IsVisible = Loading.IsRunning = true;
        EmptyHint.IsVisible = false;
#endif
        StatusLabel.Text = string.Empty;
        try
        {
            await action(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            StatusLabel.Text = AppLanguage.Text("Could not read or verify results. Check your sign-in and connection, then try again.");
        }
        finally
        {
            operation = null;
            Filters.IsEnabled = Paging.IsEnabled = true;
            UpdatePaging();
        }
    }

    private void UpdatePaging()
    {
#if ANDROID
        Paging.IsVisible = total > PageSize;
        Loading.IsVisible = Loading.IsRunning = operation is not null;
        EmptyHint.IsVisible = operation is null && total == 0;

        SnapshotPanel.IsVisible = total > 0;
#endif
        PreviousButton.IsEnabled = offset > 0;
        NextButton.IsEnabled = offset + PageSize < total;
        PageLabel.Text = total == 0 ? AppLanguage.Text("No observations") :
            AppLanguage.Format($"{offset + 1}–{Math.Min(offset + PageSize, total)} of {total}");
    }

    private static string DescribeFailure(SpiralAbyssCollectionResult result)
    {
        string message = result.Status switch
        {
            SpiralAbyssCollectionStatus.AccessDenied => AppLanguage.Text("Access to results is restricted"),
            SpiralAbyssCollectionStatus.VerificationRequired => AppLanguage.Text("The results service requires verification"),
            SpiralAbyssCollectionStatus.VerificationCanceled => AppLanguage.Text("Miyoushe verification canceled"),
            SpiralAbyssCollectionStatus.VerificationFailed => AppLanguage.Text("Miyoushe verification failed. Try again."),
            SpiralAbyssCollectionStatus.AuthenticationRequired => AppLanguage.Text("The account session is invalid"),
            SpiralAbyssCollectionStatus.RoleNotBound => AppLanguage.Text("This character is not linked to the selected account"),
            SpiralAbyssCollectionStatus.UnsupportedRealm => AppLanguage.Text("The selected account and character are on different servers"),
            SpiralAbyssCollectionStatus.NotUnlocked => AppLanguage.Text("This Spiral Abyss season is locked"),
            SpiralAbyssCollectionStatus.Empty => AppLanguage.Text("No challenge results for this season"),
            SpiralAbyssCollectionStatus.IncompleteSeason => AppLanguage.Text("Current or previous season details are incomplete. Try collecting them again later."),
            SpiralAbyssCollectionStatus.InvalidResponse => AppLanguage.Text("The official results could not be verified. Check for an app update."),
            SpiralAbyssCollectionStatus.RateLimited => AppLanguage.Text("Too many requests"),
            SpiralAbyssCollectionStatus.Unavailable => AppLanguage.Text("The results service is temporarily unavailable"),
            SpiralAbyssCollectionStatus.Received => AppLanguage.Format($"Save result {result.Commit?.Status}"),
            _ => AppLanguage.Format($"Collection failed · {result.Status}"),
        };
        string? stage = result.VerificationStage switch
        {
            GameRecordVerificationStage.Registration => AppLanguage.Text("Request verification challenge"),
            GameRecordVerificationStage.Submission => AppLanguage.Text("Submit verification"),
            GameRecordVerificationStage.Retry => AppLanguage.Text("Refresh after verification"),
            _ => null,
        };
        string detail = result.ProviderCode is int code ? AppLanguage.Format($" (code {code})") :
            result.HttpStatus is int http ? $"（HTTP {http}）" : string.Empty;
        if (result.ProviderCode == 10306 && result.VerificationSessionCookieSent is bool sent)
        {
            detail += sent ? AppLanguage.Text(" · Verification session sent") : AppLanguage.Text(" · The server did not provide a usable verification session cookie");
        }
        return stage is null ? message + detail : $"{stage} · {message}{detail}";
    }
}
