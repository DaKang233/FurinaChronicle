<!--
  Copyright (c) 2026 DaKang233.
  SPDX-License-Identifier: MIT
-->

# Phase 8C validation tools

`FurinaChronicle.Phase8CValidation` produces synthetic fixtures and compares
`.fca` files without opening the product database. Its 8C.7 interruption
command creates and reopens a separately owned synthetic SQLite database.

Generate two independent synthetic origins without a real account or service.
The current writer generates `.fca` 1.5. Use a retained 1.3 fixture when
testing clients that only read 1.3. Both current seeds carry
Prayer and Ode records with the same raw ID (and distinct system keys), Ode
schedule/UP and revisions, complete evidence for all three challenge modes
plus a partial Abyss observation, official and Starward diary months (with
same-second repeated Mora rewards), and achievements with different statuses
and sources across independent same-UID archive copies.

The main account has two material observations an hour apart. The first
contains nine quantities. The second has seven, each higher by seven.
Verify seven individual differences, two unknown quantities and no net
change for the range. The same-UID copy must have no bag history.

```powershell
dotnet run --project .\eng\phase8c\FurinaChronicle.Phase8CValidation -- generate windows .\artifacts\phase8c6\windows-origin.fca
dotnet run --project .\eng\phase8c\FurinaChronicle.Phase8CValidation -- generate android .\artifacts\phase8c6\android-origin.fca
```

Compare an origin package with the package exported after a device round trip:

```powershell
dotnet run --project .\eng\phase8c\FurinaChronicle.Phase8CValidation -- compare .\artifacts\phase8c6\windows-origin.fca .\artifacts\phase8c6\windows-returned.fca --report .\artifacts\phase8c6\windows-roundtrip.md
```

The report records:

- container, declared uncompressed and staging sizes;
- sampled temporary-directory and process-working-set peaks;
- elapsed validation time;
- strict logical differences.

Different ZIP hashes are not a failure by themselves. The semantic comparer
ignores target-local parent identifiers, export metadata, and additional
receiving-operation revisions. It still rejects missing source revisions,
changed time precision, merged same-UID archive copies, missing empty parents,
and changed facts.

For the reverse run, start from `android-origin.fca` and compare it with
`android-returned.fca`. Use independent clean validation data for each run;
re-import within a run only when testing NoOp. Do not compare the two origin
files with each other: their data intentionally differs.

`MixedValidationSeedsPreserveSemanticsAcrossTwoHostFileRoundTrips` in the
Release tests exercises both directions on the host: each leg opens a `.fca`
file, imports into its own SQLite database, replays the import (NoOp), reopens
and exports a file, and compares it against the original. This verifies shared
services and persistence, not signed binaries, file pickers, or devices.
The Windows and Android product flows must still perform Preview, confirmed
Merge, reopen, repeated NoOp, cancel/refuse, export, and the return comparison.
Replace must use an explicitly selected, disposable validation scope. Record
simulator and physical-device results separately.

Build the MAUI file-flow UI against an isolated database (not the Windows WinUI entry point):

```powershell
dotnet build .\src\FurinaChronicle.App\FurinaChronicle.App.csproj `
  --framework net10.0-windows10.0.19041.0 `
  --configuration Release `
  -p:Phase8CValidationMode=true

dotnet build .\src\FurinaChronicle.App\FurinaChronicle.App.csproj `
  --framework net10.0-android `
  --configuration Release `
  --artifacts-path .\artifacts\phase8c-android `
  -p:AndroidSdkDirectory=E:\AndroidSDK `
  -p:AndroidPackageFormats=apk `
  -p:AndroidKeyStore=false `
  -p:EmbedAssembliesIntoApk=true `
  -p:Phase8CValidationMode=true
```

`Phase8CValidationMode` keeps the normal file-transfer pages but changes
the title, Android application ID, and database directory. Its Android package
is `com.companyname.furinachronicle.validation.phase8c6`, so it can be installed
beside the main application. The two validation-mode properties are mutually
exclusive.

Windows validation builds now require an explicit absolute `FURINA_PHASE8C6_DIRECTORY`
before launch (8B uses `FURINA_PHASE8B7_DIRECTORY`). The database stays directly under
that root; metadata, preview data and temporary files use its `app-data/` and `cache/`.
Windows validation Preferences are session-only and credential storage is disabled;
no production Preferences/SecureStorage fallback is allowed. This is a credential-free
regression host, not a login/credential migration test.

### Windows WinUI file-flow validation isolation

This separate x64 WinUI build uses the production `.fca` page, system pickers,
planner, atomic store and receipt query, but does not load the production shell
or production DI. It starts with an empty Schema 17 database for each new run.
There is no automatic seeding, login, credential or production storage binding,
legacy-directory takeover, or classification-package/UIAF entry point. This
unpackaged build has its own PE assembly identity and PRI resource map, not an
AppExecutionAlias or an installer identity.

From the repository root, build both entries in separate artifacts roots. Use
`mt.exe` to extract the actual EXE manifest and `makepri.exe dump` to check
the host's `FurinaChronicle.Windows*.pri`; record the product version, commit,
dirty state, and file hashes.
The validation identity is `FurinaChronicle.Windows.FileFlowValidation.app`, with
PRI map `FurinaChronicle.Windows.FileFlowValidation`. Production remains
`FurinaChronicle.Windows.app`, PRI map `FurinaChronicle.Windows`, with its existing
Importer entry point. This procedure builds only; it does not sign or install.

```powershell
dotnet build .\src\FurinaChronicle.Windows.FileFlowValidation\FurinaChronicle.Windows.FileFlowValidation.csproj `
  -c Release --artifacts-path .\artifacts\phase8c-winui-validation
dotnet build .\src\FurinaChronicle.Windows\FurinaChronicle.Windows.csproj `
  -c Release -r win-x64 --artifacts-path .\artifacts\phase8c-winui-production
```

For **authorized interactive validation only**, set a new run GUID before
launching the validation EXE in the same PowerShell session. Record it for the
cold reopen. Close the app before reopening it with the same GUID; use a fresh
GUID for every independent source, blank recipient, or destructive test.

```powershell
$env:FURINA_PHASE8C6_WINUI_RUN = ([guid]::NewGuid()).ToString('D')
$runRoot = Join-Path $env:LOCALAPPDATA "FurinaChronicle.Phase8C6.WinUI\$env:FURINA_PHASE8C6_WINUI_RUN"
& .\artifacts\phase8c-winui-validation\bin\FurinaChronicle.Windows.FileFlowValidation\release_win-x64\FurinaChronicle.Windows.FileFlowValidation.exe
```

After initialization, manually copy only the required synthetic packages into
that run's `exchange` directory. Open and save directly there: use names such
as `windows-origin.fca` (ASCII letter/digit first; then ASCII letters, digits,
hyphens, underscores or dots). The picker can browse elsewhere, but the host
rejects selections outside this directory, nested paths, device names,
alternate streams, links, and placeholders. SQLite/runtime files, staging, and
logs are separate from `exchange` and remain under the run root. Do not point
at a production folder or reuse UI1's pre-seeded preview data. This is test
isolation, not a security sandbox against another process with the same rights.

After a confirmed Apply, record its `OperationId` and `ReceiptId`. With the same
GUID after a normal close and cold launch, expand **Find the same operation after reopening**,
enter the original operation GUID, and choose **Find persisted receipt**. Check the original receipt ID and status **before** testing
a new Apply expected to be NoOp. A new NoOp receipt is not proof the original
Apply survived reopening. See the [retest guide](../../docs/development/PHASE_8C6_RETEST_GUIDE.md#phase-12-winui-与双向文件流程补测).

Static identity checks and SQLite service tests are engineering evidence only.
Even an interactive run of this unsigned host does not replace the signed
artifact required for exit acceptance. See the [pending maintainer decision](../../docs/project/OPEN_QUESTIONS.md#当前待定规则)
on signed portable coverage; installation, upgrade, uninstall/reinstall and
legacy-data takeover remain separate signed-installer tests.

### Android file-flow validation isolation

The Phase 8C package keeps non-secret Preferences and its database in package-private
storage. The database uses `AppDataDirectory/phase8c6-validation` and does not honor
`FURINA_PHASE8C6_DIRECTORY` on Android. Phase 8C replaces MAUI's real `ISecureStorage`:
reads return no values and writes fail without a fallback. Use synthetic files only;
this flavor still declares Internet access and is not a network sandbox.

The validation APK declares `allowBackup=false` and `fullBackupContent=false`; its
Android 12+ `dataExtractionRules` exclude the full root of each documented domain from
cloud backup and Android device-to-device transfer. This leaves explicit `.fca` file
transfer intact. The default Android flavor retains its previous backup declaration and
storage bindings. These are package configuration checks, not a device restore test or
a claim about OEM-specific or Android-to-iOS migration. See [Android Auto Backup](https://developer.android.com/identity/data/autobackup).

Use separate Android artifacts roots for validation and production work. Before
installing a validation APK, verify its exact package ID, ABI, signing certificate,
and backup declarations. Never install a default-ID comparison APK for this exercise.
With Android SDK Command-line Tools (`latest`), Build Tools and PowerShell, inspect the
signed APK without installing it:

```powershell
.\eng\phase8c\Test-AndroidFileFlowApk.ps1 -ApkPath $validationApk `
  -AndroidSdkDirectory E:\AndroidSDK -BuildToolsVersion 36.0.0
```

Use `-Mode Default` to check a separately built default APK. For an incremental regression,
use one disposable artifacts root and build default → validation → default without cleaning;
keep and inspect each APK before the next build. The checker does not exercise runtime
credential storage, system restore, or the file picker.

### Windows MAUI build identity

When changing `Phase8CValidationMode`, `Phase8BValidationMode` or `Ui1PreviewMode`,
`build/FurinaMauiIdentity.targets` invalidates the generated Windows manifest when
identity inputs change and rejects a mismatched package identity/title. Older revisions
need a clean of the matching TFM/configuration/RID before switching modes. For every
acceptance build, still verify the generated AssemblyInfo and actual DLL identity before
launch; changing only the database path does not establish storage isolation.

The incremental regression deliberately skips cleaning and launches no application:

```powershell
.\eng\ui1\Test-MauiBuildIdentity.ps1 -EvidenceDirectory .\artifacts\ui1\identity-check
```

Use a separate `BaseOutputPath` for validation artifacts so the existing production
binaries remain intact. Do not infer application identity from the apphost EXE hash:
the identity metadata is in `FurinaChronicle.App.dll`.

## Phase 8C.7 process interruption probe

The probe uses the same staged package, planner, atomic store, and Receipt query
as the application. A new run creates its own synthetic database. It adds one
target-only Gacha record, then plans a Gacha-domain Scoped Replace to remove it.
Use one run GUID for all five commands, in order.

| Command | Observable marker and driver action |
|---|---|
| prepare | Wait for PREPARED and allow normal completion. |
| before | Wait for BEFORE_COMMIT and forcibly terminate that process. The transaction has written the facts and Receipt. |
| recover | Wait for ROLLED_BACK and allow completion. It checks the original state token, retained record, absent Receipt, integrity, and orphan cleanup. |
| after | Wait for AFTER_COMMIT and forcibly terminate that process. Apply has returned an Applied Receipt. |
| check | Wait for REOPENED and allow completion. It checks the original Receipt, fingerprints, mappings, recovery point, and idempotent replay. |

On Windows, with PowerShell 7.2+ and the repository's .NET SDK, run:

```powershell
.\eng\phase8c\Test-WindowsRestoreInterruption.ps1 -EvidenceDirectory .\artifacts\phase12\interruption
```

The driver creates a fresh run directory under the evidence directory, builds
its own Release console probe there, and starts a new process for each command.
It only kills the child it started, after observing a marker with the current
run GUID and that child's PID. Every step has a deadline (60 seconds by default);
a timeout or failure stops the sequence and leaves the synthetic files and logs
for inspection. Use a short evidence path so native SQLite can create its
staging and journal files. A successful run writes `result.json` with the
checkout identity, probe binary and package fingerprints, and the five markers
and exit codes (including observed Schema and `.fca` version in `PREPARED`).
This is a host process-termination test, not a power-loss, WinUI file-picker,
or Android device test.

For manual use of the CLI, each invocation is
`interruption <command> <absolute-evidence-directory> <run-guid-N>`.
Use a new run GUID for `prepare`; never target an existing application database.

On Android, build the isolated package with the connected device ABI:

```powershell
dotnet build .\eng\phase8c\FurinaChronicle.Phase8CAndroidProbe -c Debug -r android-arm64 -p:AndroidSdkDirectory=E:\AndroidSDK
```

Verify the APK application ID `com.companyname.furinachronicle.validation.phase8c7probe`
before installing. The ADB shell launches its DUMP-protected activity with
`am start -W -n com.companyname.furinachronicle.validation.phase8c7probe/.ProbeActivity --es command <command> --es run <run-guid-N>`.
Filter logcat by tag `Furina8C7Probe`, run GUID and PID. For the three normal
commands, wait for `COMPLETE` before restarting. At the two hold markers,
use `am force-stop` on the exact probe package and verify its PID disappears.
Start each subsequent command in a new process. The probe data stays in
the package-private synthetic directory.
