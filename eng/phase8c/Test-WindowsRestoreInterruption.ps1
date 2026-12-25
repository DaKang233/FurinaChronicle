# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT
#Requires -Version 7.2

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $EvidenceDirectory,
    [ValidateRange(1, 600)][int] $StepTimeoutSeconds = 60
)

$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'This driver runs the Windows host probe only.' }
$repository = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$runId = [guid]::NewGuid().ToString('N')
$evidenceParent = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($EvidenceDirectory)
$evidenceRoot = Join-Path $evidenceParent "windows-$runId"
# Native SQLite must be able to create sidecars below the probe's nested working paths.
$snapshotJournal = Join-Path $evidenceRoot "phase8c7-$runId\snapshots\$runId\archive-snapshot.db-journal"
if ($snapshotJournal.Length -ge 260) { throw 'Choose a shorter evidence directory for Windows SQLite files.' }
New-Item -ItemType Directory -Path $evidenceRoot | Out-Null
$buildRoot = Join-Path $evidenceRoot 'build'
$buildLog = Join-Path $evidenceRoot 'build.log'
$project = Join-Path $PSScriptRoot 'FurinaChronicle.Phase8CValidation\FurinaChronicle.Phase8CValidation.csproj'
$probe = Join-Path $buildRoot 'FurinaChronicle.Phase8CValidation.exe'
$commit = git -C $repository rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw 'Could not identify the checkout.' }
$workingTree = @(git -C $repository status --short)
if ($LASTEXITCODE -ne 0) { throw 'Could not inspect the checkout status.' }
Write-Host "Evidence: $evidenceRoot"
dotnet build $project -c Release -o $buildRoot -v:minimal *> $buildLog
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $probe -PathType Leaf)) {
    throw "Could not build the Windows probe. See $buildLog."
}

function Invoke-ProbeStep([string] $Command, [string] $Marker, [bool] $Interrupt) {
    $log = Join-Path $evidenceRoot "$Command.log"
    $startInfo = [Diagnostics.ProcessStartInfo]::new($probe)
    $startInfo.WorkingDirectory = $evidenceRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in @('interruption', $Command, $evidenceRoot, $runId)) {
        $startInfo.ArgumentList.Add($argument)
    }

    $timeout = [TimeSpan]::FromSeconds($StepTimeoutSeconds)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $child = [Diagnostics.Process]::Start($startInfo)
    $markerTask = $null
    $remainingOutput = $null
    $errors = $null
    $stepFailed = $false
    try {
        $markerTask = $child.StandardOutput.ReadLineAsync()
        $errors = $child.StandardError.ReadToEndAsync()
        $line = $markerTask.WaitAsync($timeout).GetAwaiter().GetResult()
        $remainingOutput = $child.StandardOutput.ReadToEndAsync()
        $prefix = "run=$runId pid=$($child.Id) $Marker"
        if ($null -eq $line -or ($line -cne $prefix -and -not $line.StartsWith("$prefix ", [StringComparison]::Ordinal))) {
            throw "The expected $Marker marker was not emitted by the launched probe."
        }
        if ($Interrupt) {
            if ($child.HasExited) { throw "Probe exited instead of waiting at $Marker." }
            # Only terminate the process this invocation started, never a PID from output.
            $child.Kill()
        }
        $remaining = [Math]::Max(0, ($timeout - $timer.Elapsed).TotalMilliseconds)
        if (-not $child.WaitForExit([int]$remaining)) { throw 'The probe did not exit before the step deadline.' }
        if (($Interrupt -and $child.ExitCode -eq 0) -or (-not $Interrupt -and $child.ExitCode -ne 0)) {
            throw "Unexpected probe exit code: $($child.ExitCode)."
        }
        Write-Host "$Command`: $line"
        [pscustomobject]@{ command = $Command; marker = $line; pid = $child.Id; interrupted = $Interrupt; exitCode = $child.ExitCode }
    }
    catch {
        $stepFailed = $true
        throw "Probe step '$Command' failed. See $log. $($_.Exception.Message)"
    }
    finally {
        try {
            if (-not $child.HasExited) {
                # Failure/timeout cleanup is not recorded as a successful fault injection.
                $child.Kill()
                if (-not $child.WaitForExit(5000)) { throw "Could not stop the launched probe; PID $($child.Id)." }
            }
            "command=$Command run=$runId pid=$($child.Id) exit=$($child.ExitCode)" |
                Set-Content -LiteralPath $log -Encoding utf8
            $drainTimeout = [TimeSpan]::FromSeconds(5)
            if ($null -ne $markerTask) {
                $markerTask.WaitAsync($drainTimeout).GetAwaiter().GetResult() |
                    Add-Content -LiteralPath $log -Encoding utf8
                if ($null -eq $remainingOutput) { $remainingOutput = $child.StandardOutput.ReadToEndAsync() }
                $remainingOutput.WaitAsync($drainTimeout).GetAwaiter().GetResult() |
                    Add-Content -LiteralPath $log -Encoding utf8
            }
            if ($null -ne $errors) {
                $errors.WaitAsync($drainTimeout).GetAwaiter().GetResult() |
                    Add-Content -LiteralPath $log -Encoding utf8
            }
        }
        catch {
            if (-not $stepFailed) { throw }
            Write-Warning "Probe cleanup or logging also failed. See $log. $($_.Exception.Message)"
        }
        finally {
            $child.Dispose()
        }
    }
}

$steps = @(
    Invoke-ProbeStep prepare PREPARED $false
    Invoke-ProbeStep before BEFORE_COMMIT $true
    Invoke-ProbeStep recover ROLLED_BACK $false
    Invoke-ProbeStep after AFTER_COMMIT $true
    Invoke-ProbeStep check REOPENED $false
)
$package = Join-Path $evidenceRoot "phase8c7-$runId\source.fca"
$hashes = Get-ChildItem -LiteralPath $buildRoot -File | Where-Object {
    $_.FullName -eq $probe -or $_.Name -like 'FurinaChronicle.*.dll'
} | Sort-Object Name | ForEach-Object {
    [pscustomobject]@{ file = $_.Name; sha256 = (Get-FileHash -LiteralPath $_.FullName).Hash }
}
[pscustomobject]@{
    result = 'passed'
    scope = 'Windows synthetic host process termination, not a device file-picker test'
    run = $runId
    commit = $commit
    dirty = $workingTree.Count -gt 0
    os = [Runtime.InteropServices.RuntimeInformation]::OSDescription
    packageSha256 = (Get-FileHash -LiteralPath $package).Hash
    binarySha256 = @($hashes)
    steps = $steps
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $evidenceRoot 'result.json') -Encoding utf8
Write-Host 'Windows restore interruption regression passed.'
