# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$SourceArchive
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$standalone = Test-Path -LiteralPath (Join-Path $PSScriptRoot 'upstream.zip')
$repository = if ($standalone) { $PSScriptRoot } else { (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path }
if ($standalone -and !$SourceArchive) { $SourceArchive = Join-Path $PSScriptRoot 'upstream.zip' }
$commit = '143b0827e017974491f8521799e0c267eab25a6f'
$digest = '99C0411A8A618A1339C802DDB9F91318F93FE67AC658220F7B6CFCBFE7ED02F9'
$libraryDigest = 'F8D2B54206B67B874B7A45D2DEEB699551D57C7057E26D437A01CDC861EBB635'
$output = [IO.Path]::GetFullPath($OutputDirectory)
$cache = [IO.Directory]::CreateDirectory((Join-Path $repository 'artifacts/embedded-yae')).FullName
if (!$SourceArchive) {
    $SourceArchive = Join-Path $cache "Yae-$commit.zip"
    if (!(Test-Path -LiteralPath $SourceArchive)) {
        $temporary = Join-Path $cache "$([guid]::NewGuid().ToString('N')).zip"
        try {
            Invoke-WebRequest -Uri "https://codeload.github.com/HolographicHat/Yae/zip/$commit" -OutFile $temporary -TimeoutSec 90 -MaximumRetryCount 2
            if ((Get-FileHash -LiteralPath $temporary).Hash -ne $digest) { throw 'The Yae source archive has changed.' }
            [IO.File]::Copy($temporary, $SourceArchive, $true)
        }
        finally { if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary } }
    }
}
if ((Get-FileHash -LiteralPath $SourceArchive).Hash -ne $digest) { throw 'Unrecognized Yae source archive.' }

# Work only in a new directory. Never patch a checkout, installed program or system-wide Yae cache.
$work = Join-Path $cache ([guid]::NewGuid().ToString('N'))
$tree = Join-Path $work "Yae-$commit"
$project = Join-Path $tree 'YaeAchievement'
$utf8 = [Text.UTF8Encoding]::new($false)
function Edit-EmbeddedSource([string]$file, [string]$pattern, [string]$replacement) {
    $path = Join-Path $project $file
    $body = [IO.File]::ReadAllText($path).Replace("`r`n", "`n")
    $match = [regex]::new($pattern, [Text.RegularExpressions.RegexOptions]::Singleline)
    if ($match.Matches($body).Count -ne 1) { throw "The pinned Yae source does not match $file." }
    [IO.File]::WriteAllText($path, $match.Replace($body, [Text.RegularExpressions.MatchEvaluator]{ param($m) $replacement }), $utf8)
}
function Set-EmbeddedLiteral([string]$file, [string]$before, [string]$after) {
    Edit-EmbeddedSource $file ([regex]::Escape($before)) $after
}

Push-Location -LiteralPath $repository
try {
    Expand-Archive -LiteralPath $SourceArchive -DestinationPath $work
    $projectFile = 'YaeAchievement.csproj'
    # Use the upstream SDK in this build only. FC itself stays on its repository global.json.
    [IO.File]::WriteAllText((Join-Path $work 'global.json'),
        '{"sdk":{"version":"11.0.101","rollForward":"latestFeature","allowPrerelease":false}}', $utf8)
    Set-EmbeddedLiteral $projectFile '<DefineConstants>$(DefineConstants);ENABLE_SENTRY</DefineConstants>' @'
<DefineConstants>$(DefineConstants);STORE_DATA</DefineConstants>
        <RootNamespace>YaeAchievement</RootNamespace>
        <AssemblyName>FurinaChronicle.Yae</AssemblyName>
        <Version>5.9.3</Version>
        <Product>FurinaChronicle Embedded Yae</Product>
        <Description>FurinaChronicle Embedded Yae</Description>
'@
    Set-EmbeddedLiteral $projectFile '<PackageReference Include="SharpPcap"' @'
<PackageReference Include="Yae.Lib" Version="[5.6.1]" GeneratePathProperty="true" ExcludeAssets="all" />
        <None Include="$(PkgYae_Lib)/runtimes/win-x64/native/YaeAchievementLib.dll" Link="YaeAchievementLib.dll" CopyToPublishDirectory="Always" />
        <PackageReference Include="SharpPcap"
'@
    $program = 'src/Program.cs'
    Set-EmbeddedLiteral $program 'public static async Task<int> Main(string[] args) {' @'
public static async Task<int> Main(string[] args) {
        var command = EmbeddedExport.Initialize(args);
        if (command is null) return 30;
        args = command;
'@
    Edit-EmbeddedSource $program '        SentrySdk\.Init\(options => \{.*?\n        \}\);' ''
    Edit-EmbeddedSource $program '        SentrySdk\.AddBreadcrumb\("", "Arguments".*?await CheckUpdate\(captureMethod == CaptureMethod\.NativeLibrary\);' '        await CheckUpdate(false);'
    Edit-EmbeddedSource $program '        AchievementAllDataNotify\? data = null;.*?(?=        StartAndWaitResult\()' ''
    # Keep the version/configuration check. An update requires a new FC build, never a self-replacing executable.
    Edit-EmbeddedSource 'src/Utils.cs' '                if \(versionInfo\.EnableAutoUpdate\).*?(?=\n            \}\n            if \(versionInfo.EnableLibDownload)' '                Environment.Exit(35);'
    Edit-EmbeddedSource 'src/Utils.cs' '#if STORE_DATA && !PUBLISH_AOT.*?AchievementAllDataNotify\.OnFinish\(\);' @'
                if (EmbeddedExport.InventoryRequested) EmbeddedExport.SendBag();
                else AchievementAllDataNotify.OnFinish();
'@
    # Never fall back to a different client, persisted user data, or an interactive console prompt.
    Edit-EmbeddedSource 'src/AppConfig.cs' '        if \(argumentPath != "auto".*?(?=\n    \})' @'
        if (!File.Exists(argumentPath)) Environment.Exit(30);
        GamePath = argumentPath;
'@
    Edit-EmbeddedSource 'src/Utilities/Log.cs' '            WriteLog\("Error occurred, press enter key to exit".*?Console\.ReadLine\(\);' '            Environment.Exit(36);'
    # CacheFile's static constructor enumerates the disk cache. Use the upstream no-cache mode for all requests.
    Set-EmbeddedLiteral 'src/Utils.cs' "        Environment.Exit(-1);`n        throw new UnreachableException();" "        Environment.Exit(37);`n        throw new UnreachableException();"
    Set-EmbeddedLiteral 'src/Utils.cs' 'GetBucketFile(string path, bool useCache = true)' 'GetBucketFile(string path, bool useCache = false)'
    Edit-EmbeddedSource 'src/Utils.cs' '            var tag = response\.Headers\.ETag;.*?(?=            return bytes;)' ''
    Set-EmbeddedLiteral 'src/GlobalVars.cs' 'Path.Combine(CommonData, "Yae")' 'Path.Combine(Path.GetTempPath(), "FurinaChronicle-Yae-" + Guid.NewGuid().ToString("N"))'
    Set-EmbeddedLiteral 'src/GlobalVars.cs' 'Directory.CreateDirectory(DataPath);' ''
    Set-EmbeddedLiteral 'src/GlobalVars.cs' 'Directory.CreateDirectory(CachePath);' ''
    Set-EmbeddedLiteral 'src/GlobalVars.cs' 'Path.Combine(DataPath, "YaeAchievement.dll")' 'Path.Combine(AppContext.BaseDirectory, "YaeAchievementLib.dll")'
    Set-EmbeddedLiteral 'src/Parsers/AchievementAllDataNotify.cs' 'Export.Choose(_instance);' 'EmbeddedExport.SendAchievements(_instance);'
    Set-EmbeddedLiteral 'src/Parsers/AchievementAllDataNotify.cs' 'File.WriteAllBytes("achievement_raw_data.bin", bytes);' ''
    Set-EmbeddedLiteral 'src/Parsers/AchievementAllDataNotify.cs' 'CacheFile.Write("achievement_data", bytes);' ''
    Set-EmbeddedLiteral 'src/Parsers/PlayerStoreNotify.cs' 'File.WriteAllBytes("store_raw_data.bin", bytes);' ''


    $additions = if ($standalone) { (Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.cs').FullName } else { @(
        (Join-Path $PSScriptRoot 'EmbeddedExport.cs'),
        (Join-Path $PSScriptRoot 'GamePublisher.cs'),
        (Join-Path $repository 'src/Shared/Inventory/EmbeddedYaeResponse.cs'),
        (Join-Path $repository 'src/Shared/Inventory/EmbeddedBagPayload.cs'),
        (Join-Path $repository 'src/FurinaChronicle.Core/Inventory/BagEntry.cs')
    ) }
    foreach ($file in $additions) { Copy-Item -LiteralPath $file -Destination $project }

    $publish = Join-Path $work 'publish'
    Push-Location -LiteralPath $work
    try {
        $sdk = Join-Path $cache 'sdk/dotnet.exe'
        if (!(Test-Path -LiteralPath $sdk)) { $sdk = (Get-Command -Name dotnet -CommandType Application | Select-Object -First 1).Source }
        # MSBuild starts this script with its own SDK paths. Keep them out of the .NET 11 build.
        $start = [Diagnostics.ProcessStartInfo]::new($sdk)
        $start.WorkingDirectory = $work
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        foreach ($key in @($start.Environment.Keys)) {
            if ($key -match '^(MSBuild|DOTNET_MSBUILD_SDK_RESOLVER_|DOTNET_HOST_PATH|DOTNET_ROOT)') {
                $null = $start.Environment.Remove($key)
            }
        }
        foreach ($argument in @('publish', (Join-Path $project $projectFile), '-c', 'Release', '-r', 'win-x64',
            '--self-contained', 'true', '-o', $publish, '-v:q', '-p:PublishAot=true', '-p:EnableSourceLink=false')) {
            $start.ArgumentList.Add($argument)
        }
        $process = [Diagnostics.Process]::Start($start)
        try {
            $process.WaitForExit()
            if ($process.ExitCode) { throw 'Failed to publish Embedded Yae.' }
        }
        finally { $process.Dispose() }
    }
    finally { Pop-Location }
    $library = Join-Path $publish 'YaeAchievementLib.dll'
    if ((Get-FileHash -LiteralPath $library).Hash -ne $libraryDigest) { throw 'The Yae.Lib package has changed.' }

    [IO.Directory]::CreateDirectory($output) | Out-Null
    Copy-Item -LiteralPath $library,(Join-Path $publish 'FurinaChronicle.Yae.exe'),(Join-Path $tree 'LICENSE') -Destination $output -Force
    $source = Join-Path $work 'source'
    [IO.Directory]::CreateDirectory($source) | Out-Null
    Copy-Item -LiteralPath $SourceArchive -Destination (Join-Path $source 'upstream.zip')
    Copy-Item -LiteralPath $PSCommandPath -Destination $source
    foreach ($file in $additions) { Copy-Item -LiteralPath $file -Destination $source }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README.md') -Destination $source
    Compress-Archive -LiteralPath $source -DestinationPath (Join-Path $output 'Yae-source.zip') -Force
}
finally {
    Pop-Location
    $absolute = [IO.Path]::GetFullPath($work)
    if ((Split-Path -Parent $absolute) -eq $cache -and (Split-Path -Leaf $absolute) -match '^[0-9a-f]{32}$' -and
        (Test-Path -LiteralPath $absolute)) {
        Remove-Item -LiteralPath $absolute -Recurse -Force
    }
}
