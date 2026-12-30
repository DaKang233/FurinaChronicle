// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.App.Collection;
using FurinaChronicle.App.Persistence;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FurinaChronicle.App.Exporting;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Gacha.Abstractions;
using FurinaChronicle.Services.Gacha.Exporting;
using FurinaChronicle.Services.Gacha.Importing;
using FurinaChronicle.Services.Gacha.Refreshing;
using FurinaChronicle.Services.Gacha.Portable;
using FurinaChronicle.Services.Gacha;
using System.Collections.ObjectModel;

namespace FurinaChronicle.App.ViewModels;

public partial class GachaPageViewModel(
	GetGachaRecordPage getGachaRecordPage,
	GachaAnalysisViewModel analysis,
	GachaDisplayNames displayNames,
	ImportUigfGachaRecords importUigfGachaRecords,
	ExportUigfV42GachaRecords exportUigfV42GachaRecords,
	ExportGachaTable exportGachaTable,
	GetPlayerArchives getPlayerArchives,
	GetGameAccounts getGameAccounts,
	AddGameAccount addGameAccount,
	ArchiveSelectionService archiveSelectionService,
	IArchiveSelectionStore archiveSelectionStore,
	RefreshGachaRecords refreshGachaRecords,
	PassportCollection passportCollection,
	TeyvatHelperUigfImportSource teyvatHelperUigfImportSource,
	IGachaPortableInputStager portableInputStager,
	IGachaPortableIndexedPackageFactory portableIndexedPackageFactory,
	PlanGachaPortableImport planPortableImport,
	IGachaPortableImportApplier portableImportApplier,
	IGachaPortableExportFileService portableExportFileService,
	IGachaItemMetadataProvider refreshMetadataProvider,
	IGachaItemIconCache refreshIconCache)
	: ObservableObject
{
	private readonly Dictionary<string, GachaRefreshItemDisplayItem>
		refreshItemsByKey = new(StringComparer.Ordinal);

	// Serializes page operations. The previous "drop the call when IsBusy"
	// behaviour silently discarded user-requested exports whenever the page
	// reload triggered by closing a modal was still running (D4).
	private readonly SemaphoreSlim operationGate = new(1, 1);

	public GachaAnalysisViewModel Analysis { get; } = analysis;

	internal async Task<(IReadOnlyList<GameAccount> Accounts, Guid? SelectedId)> GetScopeAccountsAsync(Guid archiveId)
	{
		var accounts = await getGameAccounts.ExecuteAsync(archiveId);
		var saved = await archiveSelectionStore.LoadForArchiveAsync(archiveId);
		return (accounts, saved?.PlayerArchiveId == archiveId ? saved.GameAccountId : null);
	}

	internal Task ApplyScopeAsync(PlayerArchive archive, Guid? accountId, IReadOnlySet<Guid>? aggregateIds) =>
		ExecuteBusyAsync(async () =>
		{
			if (Analysis.IsBusy || !Archives.Any(item => item.Id == archive.Id)) return;
			IReadOnlyList<GameAccount> accounts = await getGameAccounts.ExecuteAsync(archive.Id);
			GameAccount? account = accounts.FirstOrDefault(item => item.Id == accountId);
			if (account is null && (accountId.HasValue || accounts.Count > 0))
			{
				throw new InvalidOperationException(AppLanguage.Text("Select a game account in the archive"));
			}
			if (account is null)
			{
				await archiveSelectionService.GetForArchiveAsync(archive.Id);
			}
			else if (SelectedAccount?.Id != account.Id)
			{
				await archiveSelectionService.SelectAsync(account.Id);
			}
			SelectedArchive = archive;
			Accounts.Clear();
			foreach (GameAccount item in accounts) Accounts.Add(item);
			SelectedAccount = account;
			await Analysis.SetContextAsync(archive, accounts, account, aggregateIds is not null, aggregateIds);
			StatusMessage = Analysis.ScopeDescription;
		});

	public async Task SelectSystemAsync(GachaSystem system)
	{
		if (Analysis.ActiveSystem == system || Analysis.IsBusy || IsBusy) return;
		await ExecuteBusyAsync(async () =>
		{
			Analysis.SetSystem(system);
			RefreshSummary = string.Empty;
			StatusMessage = Analysis.IsOde ? AppLanguage.Text("Switched to Genshin Impact · Ode.") : AppLanguage.Text("Switched to Genshin Impact · Wish.");
			await ReloadRecordsCoreAsync();
		});
	}

	public ObservableCollection<PlayerArchive> Archives { get; } = [];

	public ObservableCollection<GameAccount> Accounts { get; } = [];

	public ObservableCollection<GachaRecordDisplayItem> GachaRecords { get; } = [];

	public ObservableCollection<GachaRefreshItemDisplayItem> RefreshItems { get; } = [];

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(ReloadArchivesCommand))]
	[NotifyCanExecuteChangedFor(nameof(PreviousPageCommand))]
	[NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
	[NotifyPropertyChangedFor(nameof(IsNotBusy))]
	[NotifyPropertyChangedFor(nameof(CanAutomaticallyImportFromTeyvatHelper))]
	[NotifyPropertyChangedFor(nameof(CanGoToPreviousPage))]
	[NotifyPropertyChangedFor(nameof(CanGoToNextPage))]
	public partial bool IsBusy { get; set; }
	public bool IsNotBusy => !IsBusy;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsRefreshFailed))]
	public partial bool IsRefreshRunning { get; set; }

	// Keeps the refresh failure visible in the progress modal until the user
	// dismisses it (D1).
	public bool IsRefreshFailed =>
		!IsRefreshRunning && !string.IsNullOrWhiteSpace(ErrorMessage);

	[ObservableProperty]
	public partial bool IsPortableImportRunning { get; set; }

	[ObservableProperty]
	public partial string PortableProgressTitle { get; set; } =
		AppLanguage.Text("Preparing Portable import");

	[ObservableProperty]
	public partial string PortableProgressDetail { get; set; } =
		AppLanguage.Text("Waiting for file selection…");

	[ObservableProperty]
	public partial string RefreshProgressTitle { get; set; } = AppLanguage.Text("Preparing to refresh gacha records");

	[ObservableProperty]
	public partial string RefreshCurrentPool { get; set; } = AppLanguage.Text("Preparing");

	[ObservableProperty]
	public partial string RefreshProgressDetail { get; set; } = AppLanguage.Text("Checking refresh requirements…");

	[ObservableProperty]
	public partial string? SelectedPassportRoleUid { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanAutomaticallyImportFromTeyvatHelper))]
	public partial bool HasAutomaticTeyvatHelperImportContext { get; set; }

	public bool CanAutomaticallyImportFromTeyvatHelper =>
		IsNotBusy && HasAutomaticTeyvatHelperImportContext;

	[ObservableProperty]
	public partial PlayerArchive? SelectedArchive { get; set; }

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(PreviousPageCommand))]
	[NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
	[NotifyPropertyChangedFor(nameof(CanGoToPreviousPage))]
	[NotifyPropertyChangedFor(nameof(CanGoToNextPage))]
	public partial GameAccount? SelectedAccount { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasError))]
	[NotifyPropertyChangedFor(nameof(IsRefreshFailed))]
	public partial string? ErrorMessage { get; set; }

	public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

	[ObservableProperty]
	public partial string? ImportSummary { get; set; }

	[ObservableProperty]
	public partial string? ExportSummary { get; set; }

	[ObservableProperty]
	public partial string? PortableSummary { get; set; }

	[ObservableProperty]
	public partial string? RefreshSummary { get; set; }

	public async Task<GachaPortableImportSession> PreparePortableImportAsync(
		Stream source,
		Guid? targetArchiveId,
		bool createNewArchive,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(source);
		IGachaPortableStagedInput staged =
			await portableInputStager.StageAsync(source, cancellationToken);
		IGachaPortableIndexedPackage? indexedPackage = null;
		try
		{
			indexedPackage = await portableIndexedPackageFactory.OpenAsync(
				staged,
				cancellationToken);
			GachaPortableImportPlan plan =
				await planPortableImport.ExecuteAsync(
					new GachaPortableIndexedImportPlanRequest(
						indexedPackage,
						targetArchiveId,
						createNewArchive,
						Mode: IsFullImportMode
							? GachaPortableApplyMode.ReplaceExisting
							: GachaPortableApplyMode.AddOnly),
					cancellationToken);
			PortableSummary = FormatPortablePlan(plan, staged.Length);
			return new GachaPortableImportSession(
				indexedPackage,
				plan,
				DateTimeOffset.Now,
				staged.Sha256,
				staged.Length);
		}
		catch
		{
			if (indexedPackage is not null)
			{
				await indexedPackage.DisposeAsync();
			}
			else
			{
				await staged.DisposeAsync();
			}
			throw;
		}
	}

	public async Task ReplanPortableImportAsync(
		GachaPortableImportSession session,
		Guid? targetArchiveId,
		bool createNewArchive,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(session);
		session.Plan = await planPortableImport.ExecuteAsync(
			new GachaPortableIndexedImportPlanRequest(
				session.Package,
				targetArchiveId,
				createNewArchive,
				Mode: IsFullImportMode
					? GachaPortableApplyMode.ReplaceExisting
					: GachaPortableApplyMode.AddOnly),
			cancellationToken);
		PortableSummary = FormatPortablePlan(
			session.Plan,
			session.SourceLength);
	}

	public Task<GachaPortableApplyResult> ApplyPortableImportAsync(
		GachaPortableImportSession session,
		IReadOnlyList<
			FurinaChronicle.Services.Gacha.History.TombstoneReintroductionConfirmation>?
			reintroductionConfirmations = null,
		Guid? cleanupConfirmationId = null,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(session);
		return portableImportApplier.ApplyAsync(
			new GachaPortableIndexedApplyRequest(
				session.Package,
				session.Plan,
				session.OperationId,
				session.ReceivedAt,
				session.ReceiptBatchId,
				reintroductionConfirmations,
				cleanupConfirmationId),
			cancellationToken);
	}

	public async Task<GachaPortableExportArtifact>
		CreatePortableArchiveExportAsync(
			CancellationToken cancellationToken = default)
	{
		PlayerArchive selectedArchive = SelectedArchive ??
			throw new InvalidOperationException(AppLanguage.Text("Select an archive to export."));
		if (Accounts.Count == 0)
		{
			throw new InvalidOperationException(AppLanguage.Text("The selected archive has no game accounts to export."));
		}
		string directory = Path.Combine(
			PlatformStoragePaths.CacheDirectory,
			"gacha-portable-export");
		Directory.CreateDirectory(directory);
		string path = Path.Combine(
			directory,
			$"furina-gacha-{DateTimeOffset.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.zip");
		try
		{
			GachaPortableWriteResult result =
				await portableExportFileService.ExportAsync(
					path,
					selectedArchive.Id,
					Accounts.Select(account => account.Id).ToArray(),
					cancellationToken);
			PortableSummary =
				AppLanguage.Format($"Portable export ready for {result.AccountCount} accounts, ") +
				AppLanguage.Format($"{result.RecordCount} records. Select where to save it.");
			return new GachaPortableExportArtifact(path, result);
		}
		catch
		{
			if (File.Exists(path))
			{
				File.Delete(path);
			}
			throw;
		}
	}

	private static string FormatPortablePlan(
		GachaPortableImportPlan plan,
		long sourceLength)
	{
		string target = plan.Archive.Kind switch
		{
			GachaPortableArchivePlanKind.MapExisting =>
				AppLanguage.Format($"Map to “{plan.Archive.ProposedName}”"),
			GachaPortableArchivePlanKind.CreateNew =>
				AppLanguage.Format($"Create “{plan.Archive.ProposedName}”"),
			_ => AppLanguage.Text("Select a destination archive")
		};
		string mode = plan.Mode == GachaPortableApplyMode.ReplaceExisting
			? AppLanguage.Text("Overwrite matches")
			: AppLanguage.Text("Add only");
		return AppLanguage.Format($"Portable preview ({sourceLength} bytes, {mode}) for {target}. ") +
			AppLanguage.Format($"New accounts {plan.Preview.AccountCreateCount}, ") +
			AppLanguage.Format($"accounts reused {plan.Preview.AccountReuseCount}, ") +
			AppLanguage.Format($"added {plan.Preview.AddCount}, overwritten {plan.Preview.ReplaceCount}, ") +
			AppLanguage.Format($"kept {plan.Preview.SkipCount}, ") +
			AppLanguage.Format($"conflicts {plan.Preview.ConflictCount}, aliases {plan.Preview.AliasCount}.");
	}

	[ObservableProperty]
	public partial bool IsFullImportMode { get; set; }

	[ObservableProperty]
	public partial string StatusMessage { get; set; } = AppLanguage.Text("No archive selected");
	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(PreviousPageCommand))]
	[NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
	[NotifyPropertyChangedFor(nameof(PageSummary))]
	[NotifyPropertyChangedFor(nameof(CanGoToPreviousPage))]
	[NotifyPropertyChangedFor(nameof(CanGoToNextPage))]
	public partial int CurrentPage { get; set; } = 1;

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(PreviousPageCommand))]
	[NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
	[NotifyPropertyChangedFor(nameof(PageSummary))]
	[NotifyPropertyChangedFor(nameof(CanGoToPreviousPage))]
	[NotifyPropertyChangedFor(nameof(CanGoToNextPage))]
	public partial int TotalPages { get; set; } = 1;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(PageSummary))]
	public partial int TotalRecordCount { get; set; }

	public string PageSummary =>
		AppLanguage.Format($"Page {CurrentPage} of {TotalPages} · {TotalRecordCount} records");

	public bool CanGoToPreviousPage =>
		!IsBusy && SelectedAccount is not null && CurrentPage > 1;

	public bool CanGoToNextPage =>
		!IsBusy && SelectedAccount is not null && CurrentPage < TotalPages;

	public async Task InitializeAsync()
	{
		Guid? selectedArchiveId = SelectedArchive?.Id;
		Guid? selectedAccountId = SelectedAccount?.Id;
		await ExecuteBusyAsync(async () =>
		{
			if (selectedArchiveId is null)
			{
				PlayerArchive? currentArchive =
					await archiveSelectionService.GetCurrentArchiveAsync();
				selectedArchiveId = currentArchive?.Id;
			}

			await LoadArchivesCoreAsync(selectedArchiveId);
			if (SelectedArchive is null && selectedArchiveId is not null)
			{
				PlayerArchive? repairedArchive =
					await archiveSelectionService.GetCurrentArchiveAsync();
				await LoadArchivesCoreAsync(repairedArchive?.Id);
			}

			if (SelectedArchive is not null)
			{
				await LoadSelectedArchiveCoreAsync(selectedAccountId);
			}
			await RefreshPassportSelectionCoreAsync();
		}, preserveErrorMessage: true);
	}

	public async Task SelectArchiveAsync(PlayerArchive? archive)
	{
		await ExecuteBusyAsync(async () =>
		{
			SelectedArchive = archive;
			await LoadSelectedArchiveCoreAsync();
		});
	}

	public async Task SelectAccountAsync(GameAccount? account)
	{
		await ExecuteBusyAsync(async () =>
		{
			if (account is null)
			{
				SelectedAccount = null;
				GachaRecords.Clear();
				ResetPagination();
				await Analysis.SetContextAsync(
					SelectedArchive,
					Accounts,
					SelectedAccount);
				StatusMessage = AppLanguage.Text("No account is selected in this archive.");
				return;
			}

			if (SelectedArchive is null || account.PlayerArchiveId != SelectedArchive.Id)
			{
				throw new InvalidOperationException(AppLanguage.Text("The selected account does not belong to this archive."));
			}

			SelectedAccount = account;
			await archiveSelectionService.SelectAsync(account.Id);
			await ReloadRecordsCoreAsync();
			StatusMessage = AppLanguage.Format($"Selected account {account.Uid}.");
		});
	}

	[RelayCommand(CanExecute = nameof(CanRun))]
	private async Task ReloadArchivesAsync()
	{
		await ExecuteBusyAsync(async () =>
		{
			Guid? selectedArchiveId = SelectedArchive?.Id;
			Guid? selectedAccountId = SelectedAccount?.Id;
			await LoadArchivesCoreAsync(selectedArchiveId);

			if (SelectedArchive is not null)
			{
				await LoadSelectedArchiveCoreAsync(selectedAccountId);
			}
		});
	}

	public async Task ImportUigfIntoArchiveAsync(
		Stream source,
		string fileName)
	{
		ArgumentNullException.ThrowIfNull(source);

		await ExecuteBusyAsync(() =>
			ImportUigfIntoArchiveCoreAsync(source, fileName));
	}

	public async Task ImportFromTeyvatHelperAutomaticallyAsync()
	{
		await ExecuteBusyAsync(async () =>
		{
			TeyvatHelperUigfDownload download =
				await teyvatHelperUigfImportSource
					.DownloadForSelectedRoleAsync();
			await using var source = new MemoryStream(
				download.Content,
				writable: false);
			await ImportUigfIntoArchiveCoreAsync(
				source,
				download.FileName);
		});
	}

	public async Task ImportFromTeyvatHelperManuallyAsync(
		string uid,
		string gachaUrl)
	{
		await ExecuteBusyAsync(async () =>
		{
			TeyvatHelperUigfDownload download =
				await teyvatHelperUigfImportSource.DownloadManuallyAsync(
					uid,
					gachaUrl);
			await using var source = new MemoryStream(
				download.Content,
				writable: false);
			await ImportUigfIntoArchiveCoreAsync(
				source,
				download.FileName);
		});
	}

	private async Task ImportUigfIntoArchiveCoreAsync(
		Stream source,
		string fileName)
	{
		bool createdArchiveForImport = SelectedArchive is null;
		PlayerArchive archive = SelectedArchive ?? PrepareUnnamedArchive();
		GachaImportResult result =
			createdArchiveForImport
				? await importUigfGachaRecords.ExecuteAsync(
					source,
					archive,
					CurrentImportMode)
				: await importUigfGachaRecords.ExecuteAsync(
					source,
					archive.Id,
					targetGameAccountId: null,
					mode: CurrentImportMode);

		ImportSummary = FormatImportSummary(
			fileName,
			result);

		if (createdArchiveForImport && result.ImportedCount == 0)
		{
			StatusMessage =
				AppLanguage.Text("The UIGF file has no records that can be imported.");
			return;
		}
		if (createdArchiveForImport)
		{
			await LoadArchivesCoreAsync(archive.Id);
		}

		await RefreshAccountsCoreAsync();
		SelectedAccount ??= Accounts.FirstOrDefault();

		if (SelectedAccount is not null)
		{
			await archiveSelectionService.SelectAsync(
				SelectedAccount.Id);
			await ReloadRecordsCoreAsync(pageNumber: 1);
		}

		StatusMessage =
			AppLanguage.Format($"Imported the UIGF file into “{archive.Name}”.");
	}

	public async Task ImportUigfIntoSelectedAccountAsync(
		Stream source,
		string fileName)
	{
		ArgumentNullException.ThrowIfNull(source);

		await ExecuteBusyAsync(async () =>
		{
			if (SelectedArchive is null ||
				SelectedAccount is null)
			{
				throw new InvalidOperationException(
					AppLanguage.Text("Select the archive and account to import into."));
			}

			Guid archiveId = SelectedArchive.Id;
			Guid accountId = SelectedAccount.Id;

			GachaImportResult result =
				await importUigfGachaRecords.ExecuteAsync(
					source,
					archiveId,
					accountId,
					CurrentImportMode);

			await ReloadRecordsCoreAsync(pageNumber: 1);
			ImportSummary = FormatImportSummary(
				fileName,
				result);
			StatusMessage =
				AppLanguage.Format($"Imported the UIGF file into account {SelectedAccount.Uid}.");
		});
	}

	public async Task<GachaExportFile?> CreateUigfExportAsync(
		IReadOnlyCollection<Guid> gameAccountIds,
		UigfV42ExportOptions options)
	{
		GachaExportFile? file = null;
		await ExecuteBusyAsync(async () =>
		{
			if (SelectedArchive is null)
			{
				throw new InvalidOperationException(
					AppLanguage.Text("Select an archive to export."));
			}

			var content = new MemoryStream();
			try
			{
				GachaExportResult result =
					await exportUigfV42GachaRecords.ExecuteAsync(
						content,
						SelectedArchive.Id,
						gameAccountIds,
						options);
				content.Position = 0;
				file = new GachaExportFile(
					$"FurinaChronicle_UIGF_{DateTimeOffset.Now:yyyyMMdd_HHmmss}.json",
					content,
					result);
				ExportSummary =
					AppLanguage.Format($"Generated UIGF 4.2 for {result.AccountCount} accounts, ") +
					AppLanguage.Format($"{result.RecordCount} records.");
				StatusMessage = AppLanguage.Text("The UIGF export is ready. Select where to save it.");
			}
			catch
			{
				content.Dispose();
				throw;
			}
		}, waitForBusy: true, rethrowError: true);
		return file;
	}

	public async Task<GachaExportFile?> CreateTableExportAsync(
		IReadOnlyCollection<Guid> gameAccountIds,
		GachaTableExportOptions options)
	{
		GachaExportFile? file = null;
		await ExecuteBusyAsync(async () =>
		{
			if (SelectedArchive is null)
			{
				throw new InvalidOperationException(
					AppLanguage.Text("Select an archive to export."));
			}

			var content = new MemoryStream();
			try
			{
				GachaExportResult result =
					await exportGachaTable.ExecuteAsync(
						content,
						SelectedArchive.Id,
						gameAccountIds,
						options);
				content.Position = 0;
				string extension =
					options.Format == GachaTableFormat.Csv
						? "csv"
						: "xlsx";
				file = new GachaExportFile(
					$"FurinaChronicle_Gacha_{DateTimeOffset.Now:yyyyMMdd_HHmmss}.{extension}",
					content,
					result);
				ExportSummary =
					AppLanguage.Format($"Generated a {extension.ToUpperInvariant()} spreadsheet for ") +
					AppLanguage.Format($"{result.AccountCount} accounts, ") +
					AppLanguage.Format($"{result.RecordCount} records.");
				StatusMessage = AppLanguage.Text("The spreadsheet is ready. Select where to save it.");
			}
			catch
			{
				content.Dispose();
				throw;
			}
		}, waitForBusy: true, rethrowError: true);
		return file;
	}

	public void NotifyExportSaved(string? filePath)
	{
		StatusMessage = string.IsNullOrWhiteSpace(filePath)
			? AppLanguage.Text("Export saved.")
			: AppLanguage.Format($"Export saved to {filePath}.");
	}

	public sealed record PassportRefreshSelection(CollectionPassportRole Role, Guid? ArchiveId, GachaSystem System, bool FullImport);

	public async Task RefreshGachaAsync(
		GachaRefreshSource source,
		string? manualUrl = null,
		string? gameInstallationPath = null,
		PassportRefreshSelection? passportSelection = null)
	{
		if (IsBusy)
		{
			return;
		}

		BeginRefreshProgress(source);
		try
		{
			await ExecuteBusyAsync(async () =>
			{
				GachaSystem system = Analysis.ActiveSystem;
				GachaImportMode mode = CurrentImportMode;
				RefreshTargetPlan targetPlan;
				if (source == GachaRefreshSource.SToken)
				{
					if (passportSelection is null || SelectedArchive?.Id != passportSelection.ArchiveId ||
						system != passportSelection.System || IsFullImportMode != passportSelection.FullImport)
						throw new InvalidOperationException(AppLanguage.Text("The archive or gacha settings changed. Start the refresh again."));
					targetPlan = await PreparePassportRefreshTargetAsync(passportSelection.Role, passportSelection.ArchiveId);
					if (!await passportCollection.VerifyGachaRoleAsync(passportSelection.Role))
						throw new InvalidOperationException(AppLanguage.Text("The selected passport or character no longer supports this collection. Refresh it in Accounts."));
				}
				else
				{
					targetPlan = SelectedAccount is not null
						? new RefreshTargetPlan(SelectedAccount, null, null)
						: await PrepareRefreshTargetAsync(source, manualUrl, gameInstallationPath);
				}
				GameAccount targetAccount = targetPlan.Account;

				await displayNames.PrepareAsync(system.GetMetadataGame());
				var progress = new Progress<GachaRefreshProgress>(
					ApplyRefreshProgress);
				GachaRefreshResult result = await refreshGachaRecords.ExecuteAsync(
					new GachaRefreshRequest(
						targetAccount,
						source,
						mode,
						passportSelection?.Role.Passport.Id,
						manualUrl,
						gameInstallationPath,
						targetPlan.ArchiveToCreate,
						targetPlan.AccountToCreate,
						System: system),
					progress);
				bool parentsCreated =
					targetPlan.AccountToCreate is not null &&
					result.InsertedCount > 0;
				bool showPassportTarget = source == GachaRefreshSource.SToken && targetPlan.AccountToCreate is null;
				bool needsReload = false;
				try
				{
					if (parentsCreated)
					{
						await LoadArchivesCoreAsync(targetAccount.PlayerArchiveId);
						await RefreshAccountsCoreAsync();
					}
					if (parentsCreated || showPassportTarget)
					{
						SelectedAccount = Accounts.First(candidate => candidate.Id == targetAccount.Id);
						await archiveSelectionService.SelectAsync(targetAccount.Id);
					}
					if (SelectedAccount is not null) await ReloadRecordsCoreAsync(pageNumber: 1);
				}
				catch (Exception)
				{
					needsReload = true;
				}
				RefreshSummary =
					AppLanguage.Format($"Refresh complete. Fetched {result.FetchedCount}, ") +
					AppLanguage.Format($"added {result.InsertedCount}, corrected {result.UpdatedCount}, ") +
					AppLanguage.Format($"kept {result.DuplicateCount} duplicates, ") +
					AppLanguage.Format($"skipped {result.SuppressedCount} deleted records. ") +
					AppLanguage.Format($"Requested {result.PageCount} pages.");
				StatusMessage = result.InsertedCount == 0 && result.UpdatedCount == 0
					? AppLanguage.Text("No new gacha records were found.")
					: AppLanguage.Format($"Added {result.InsertedCount} gacha records and corrected {result.UpdatedCount}.");
				if (parentsCreated)
				{
					StatusMessage += AppLanguage.Format($" Created and selected account {targetAccount.Uid}.");
				}
				else if (targetPlan.AccountToCreate is not null)
				{
					StatusMessage += AppLanguage.Text(" No new records, archives, or accounts were created.");
				}
				if (result.SuppressedCount > 0)
				{
					StatusMessage +=
						AppLanguage.Format($" Skipped {result.SuppressedCount} permanently deleted records.");
				}
				if (needsReload) StatusMessage += AppLanguage.Text(" Reload this page.");
			});
		}
		finally
		{
			RefreshProgressDetail = ErrorMessage is null
				? AppLanguage.Format($"Refresh complete. Found {RefreshItems.Sum(item => item.Count)} items.")
				: AppLanguage.Format($"Refresh failed. {ErrorMessage}");
			IsRefreshRunning = false;
		}
	}

	private void BeginRefreshProgress(GachaRefreshSource source)
	{
		refreshItemsByKey.Clear();
		RefreshItems.Clear();
		string system = GachaSystemOption.Options[Analysis.SystemIndex].Label;
		RefreshProgressTitle = source switch
		{
			GachaRefreshSource.SToken => AppLanguage.Format($"Fetching {system} records using the signed-in account"),
			GachaRefreshSource.WindowsWebCache => AppLanguage.Format($"Fetching {system} records from the web cache"),
			GachaRefreshSource.ManualUrl => AppLanguage.Format($"Fetching {system} records from the URL"),
			_ => AppLanguage.Format($"Fetching {system} records")
		};
		RefreshCurrentPool = AppLanguage.Text("Preparing");
		RefreshProgressDetail = AppLanguage.Text("Checking the account, archive, and refresh source…");
		IsRefreshRunning = true;
	}

	private void ApplyRefreshProgress(GachaRefreshProgress progress)
	{
		if (progress.Stage == GachaRefreshProgressStage.Saving)
		{
			RefreshCurrentPool = AppLanguage.Text("Saving");
			RefreshProgressDetail = AppLanguage.Format($"Fetched {progress.FetchedCount} records. Saving…");
			return;
		}
		RefreshCurrentPool = AppLanguage.Format($"Fetching {FormatGachaPool(progress.GachaType)}");
		RefreshProgressDetail = progress.Stage ==
			GachaRefreshProgressStage.RequestingPage
				? AppLanguage.Format($"Requesting page {progress.Page} · {progress.FetchedCount} records fetched")
				: AppLanguage.Format($"Finished page {progress.Page} · {progress.FetchedCount} records fetched");
		foreach (GachaRemoteRecord record in progress.Records)
		{
			AddRefreshItem(record);
		}
	}

	private void AddRefreshItem(GachaRemoteRecord record)
	{
		string itemName = string.IsNullOrWhiteSpace(record.ItemName)
			? AppLanguage.Text("Unknown item")
			: record.ItemName.Trim();
		string key = !string.IsNullOrWhiteSpace(record.ItemId)
			? $"id:{record.ItemId.Trim()}"
			: $"name:{itemName}:{record.RankType?.ToString() ?? "?"}";
		int count = Math.Max(1, record.Count);
		if (refreshItemsByKey.TryGetValue(
			key,
			out GachaRefreshItemDisplayItem? existing))
		{
			existing.Count += count;
			return;
		}

		var item = new GachaRefreshItemDisplayItem(
			key,
			displayNames.Resolve(record.System.GetMetadataGame(), record.ItemId, record.ItemName, record.ReportedLanguage) ?? itemName,
			record.RankType,
			count);
		refreshItemsByKey.Add(key, item);
		RefreshItems.Add(item);
		_ = LoadRefreshItemIconAsync(item, record.ItemId,
			record.System.GetMetadataGame());
	}

	private async Task LoadRefreshItemIconAsync(
		GachaRefreshItemDisplayItem item,
		string? itemId,
		GachaGame game)
	{
		if (string.IsNullOrWhiteSpace(itemId))
		{
			return;
		}

		try
		{
			GachaItemMetadata? metadata =
				await refreshMetadataProvider.FindByIdAsync(
					game,
					itemId);
			string? path = await refreshIconCache.GetOrRefreshAsync(
				game,
				itemId,
				metadata?.IconUrl);
			if (!string.IsNullOrWhiteSpace(path))
			{
				MainThread.BeginInvokeOnMainThread(() =>
					item.IconSource = ImageSource.FromFile(path));
			}
		}
		catch (Exception)
		{
			// Icon loading is best-effort and must not fail the refresh.
		}
	}

	private static string FormatGachaPool(string gachaType)
	{
		var group = GachaPoolGroupResolver.FromType(gachaType);
		return group == GachaPoolGroup.Unknown ? AppLanguage.Format($"Banner {gachaType}") : GachaPoolLabels.DisplayName(group);
	}

	private async Task<RefreshTargetPlan> PreparePassportRefreshTargetAsync(
		CollectionPassportRole choice, Guid? archiveId)
	{
		if (archiveId is Guid currentId)
		{
			try
			{
				var target = await passportCollection.PrepareAsync(currentId, choice);
				return new(target.Account, null, target.CreateAccount ? target.Account : null);
			}
			catch (InvalidOperationException)
			{
				throw new InvalidOperationException(AppLanguage.Text("Check that the archive still exists and resolve any account with the same UID in Archives and accounts."));
			}
		}
		var archive = PrepareUnnamedArchive();
		var account = await addGameAccount.PrepareAsync(archive, choice.Identity.Uid,
			GameServerRegionResolver.Resolve(choice.Identity.Uid), choice.Identity.Uid, archiveIsProposed: true);
		return new(account, archive, account);
	}

	private async Task<RefreshTargetPlan> PrepareRefreshTargetAsync(
		GachaRefreshSource source, string? manualUrl, string? gameInstallationPath)
	{
		var identity = await refreshGachaRecords.DiscoverIdentityAsync(new GachaRefreshDiscoveryRequest(
			source, manualUrl, gameInstallationPath, GameServerRegion.Unknown, System: Analysis.ActiveSystem));

		bool archiveIsProposed = SelectedArchive is null;
		PlayerArchive archive = SelectedArchive ?? PrepareUnnamedArchive();
		IReadOnlyList<GameAccount> existingAccounts = archiveIsProposed
			? []
			: await getGameAccounts.ExecuteAsync(archive.Id);
		GameAccount? account = existingAccounts.FirstOrDefault(candidate =>
			string.Equals(candidate.Uid, identity.Uid, StringComparison.Ordinal));
		GameAccount? accountToCreate = null;
		if (account is null)
		{
			account = await addGameAccount.PrepareAsync(
				archive,
				identity.Uid,
				identity.ServerRegion,
				identity.Uid,
				archiveIsProposed);
			accountToCreate = account;
		}

		return new RefreshTargetPlan(
			account,
			archiveIsProposed ? archive : null,
			accountToCreate);
	}

	private static string FormatImportSummary(
		string fileName,
		GachaImportResult result)
	{
		return AppLanguage.Format($"{fileName} · Read {result.TotalCount}, ") +
			AppLanguage.Format($"imported {result.ImportedCount}, ") +
			AppLanguage.Format($"corrected {result.UpdatedCount}, ") +
			AppLanguage.Format($"duplicates {result.DuplicateCount}, ") +
			AppLanguage.Format($"invalid {result.InvalidCount}, ") +
			AppLanguage.Format($"skipped {result.IgnoredCount}, ") +
			AppLanguage.Format($"created {result.CreatedAccountCount} accounts.");
	}

	private bool CanRun() => !IsBusy;

	private async Task RefreshPassportSelectionCoreAsync()
	{
		TeyvatHelperImportAvailability availability =
			await teyvatHelperUigfImportSource.GetAvailabilityAsync();
		SelectedPassportRoleUid = availability.SelectedRoleUid;
		HasAutomaticTeyvatHelperImportContext =
			availability.CanAutomaticallyImport;
	}

	private string GetNextUnnamedArchiveName()
	{
		int suffix = 1;
		while (Archives.Any(archive => archive.Name == $"未命名档案{suffix}"))
		{
			suffix++;
		}

		return $"未命名档案{suffix}";
	}

	private GachaImportMode CurrentImportMode =>
		IsFullImportMode
			? GachaImportMode.Full
			: GachaImportMode.Incremental;

	private PlayerArchive PrepareUnnamedArchive()
	{
		DateTimeOffset now = DateTimeOffset.UtcNow;
		return new PlayerArchive(
			Guid.NewGuid(),
			GetNextUnnamedArchiveName(),
			now,
			now);
	}

	private sealed record RefreshTargetPlan(
		GameAccount Account,
		PlayerArchive? ArchiveToCreate,
		GameAccount? AccountToCreate);

	private async Task LoadArchivesCoreAsync(Guid? selectedArchiveId = null)
	{
		IReadOnlyList<PlayerArchive> archives =
			await getPlayerArchives.ExecuteAsync();

		Archives.Clear();
		foreach (PlayerArchive archive in archives)
		{
			Archives.Add(archive);
		}

		Guid? targetId = selectedArchiveId ?? SelectedArchive?.Id;
		SelectedArchive = targetId is null
			? null
			: Archives.FirstOrDefault(archive => archive.Id == targetId);

		if (SelectedArchive is null)
		{
			Accounts.Clear();
			SelectedAccount = null;
			GachaRecords.Clear();
			ResetPagination();
			await Analysis.SetContextAsync(null, [], null);
			StatusMessage = AppLanguage.Text("No archive selected");
		}
	}

	private async Task LoadSelectedArchiveCoreAsync(
		Guid? preferredAccountId = null)
	{
		Accounts.Clear();
		SelectedAccount = null;
		GachaRecords.Clear();
		ResetPagination();

		if (SelectedArchive is null)
		{
			await Analysis.SetContextAsync(null, [], null);
			StatusMessage = AppLanguage.Text("No archive selected");
			return;
		}

		await RefreshAccountsCoreAsync();
		SelectedAccount = preferredAccountId is null
			? null
			: Accounts.FirstOrDefault(
				account => account.Id == preferredAccountId);

		if (SelectedAccount is not null)
		{
			await ReloadRecordsCoreAsync();
			StatusMessage =
				AppLanguage.Format($"Reloaded “{SelectedArchive.Name}”. ") +
				AppLanguage.Format($"Kept account selection {SelectedAccount.Uid}.");
			return;
		}

		ArchiveSelection? selection =
			await archiveSelectionService.GetForArchiveAsync(
				SelectedArchive.Id);

		if (selection is null)
		{
			await Analysis.SetContextAsync(
				SelectedArchive,
				Accounts,
				SelectedAccount);
			StatusMessage =
				AppLanguage.Format($"“{SelectedArchive.Name}” has no accounts yet.");
			return;
		}

		SelectedAccount = Accounts.FirstOrDefault(
			account => account.Id == selection.GameAccountId);

		if (SelectedAccount is not null)
		{
			await ReloadRecordsCoreAsync();
			StatusMessage =
				AppLanguage.Format($"Loaded “{SelectedArchive.Name}”. ") +
				AppLanguage.Format($"Restored account selection {SelectedAccount.Uid}.");
		}
	}

	private async Task RefreshAccountsCoreAsync()
	{
		if (SelectedArchive is null)
		{
			Accounts.Clear();
			SelectedAccount = null;
			GachaRecords.Clear();
			ResetPagination();
			return;
		}

		Guid? selectedAccountId = SelectedAccount?.Id;
		IReadOnlyList<GameAccount> accounts =
			await getGameAccounts.ExecuteAsync(SelectedArchive.Id);

		Accounts.Clear();
		foreach (GameAccount account in accounts)
		{
			Accounts.Add(account);
		}

		SelectedAccount = selectedAccountId is null
			? null
			: Accounts.FirstOrDefault(
				account => account.Id == selectedAccountId);
	}

	[RelayCommand(CanExecute = nameof(CanMoveToPreviousPage))]
	private async Task PreviousPageAsync()
	{
		await ExecuteBusyAsync(() =>
			ReloadRecordsCoreAsync(CurrentPage - 1));
	}

	[RelayCommand(CanExecute = nameof(CanMoveToNextPage))]
	private async Task NextPageAsync()
	{
		await ExecuteBusyAsync(() =>
			ReloadRecordsCoreAsync(CurrentPage + 1));
	}

	private bool CanMoveToPreviousPage() =>
		CanGoToPreviousPage;

	private bool CanMoveToNextPage() =>
		CanGoToNextPage;

	private async Task ReloadRecordsCoreAsync(
		int pageNumber = 1)
	{
		GachaRecords.Clear();
		await Analysis.SetContextAsync(
			SelectedArchive,
			Accounts,
			SelectedAccount);

		if (SelectedAccount is null || OperatingSystem.IsAndroid())
		{
			ResetPagination();
			return;
		}

		GachaRecordPage page =
			await getGachaRecordPage.ExecuteAsync(
				new GachaRecordQuery([SelectedAccount.Id], System: Analysis.ActiveSystem),
				pageNumber,
				pageSize: 50);

		CurrentPage = page.PageNumber;
		TotalPages = page.TotalPages;
		TotalRecordCount = page.TotalCount;

		await displayNames.PrepareAsync(Analysis.ActiveSystem.GetMetadataGame());
		foreach (var record in page.Records)
		{
			GachaRecords.Add(
				GachaRecordDisplayItem.FromDomain(record, displayNames));
		}
	}

	private void ResetPagination()
	{
		CurrentPage = 1;
		TotalPages = 1;
		TotalRecordCount = 0;
	}

	private async Task ExecuteBusyAsync(
		Func<Task> operation,
		bool waitForBusy = false,
		bool preserveErrorMessage = false,
		bool rethrowError = false)
	{
		// Every UI operation runs under one gate so that a page reload
		// (OnAppearing) and a user-requested action can never be silently
		// dropped: callers that must not lose work use waitForBusy and are
		// queued behind the running operation instead of returning early.
		if (waitForBusy)
		{
			await operationGate.WaitAsync();
		}
		else if (!operationGate.Wait(0))
		{
			return;
		}

		try
		{
			IsBusy = true;
			if (!preserveErrorMessage)
			{
				ErrorMessage = null;
			}
			await operation();
		}
		catch (OperationCanceledException)
		{
			ErrorMessage = AppLanguage.Text("Operation canceled.");
			if (rethrowError)
			{
				throw;
			}
		}
		catch (Exception exception)
		{
			ErrorMessage = exception.Message;
			if (rethrowError)
			{
				throw;
			}
		}
		finally
		{
			IsBusy = false;
			operationGate.Release();
		}
	}
}
