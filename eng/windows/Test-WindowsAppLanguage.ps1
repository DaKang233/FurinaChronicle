# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
using namespace System.Globalization
using namespace System.Windows.Automation

[CmdletBinding()]
param([Parameter(Mandatory)][string] $Executable)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$exe = (Resolve-Path -LiteralPath $Executable).ProviderPath
$sandbox = [IO.Directory]::CreateTempSubdirectory('FurinaLanguage-').FullName
$preferenceFile = Join-Path $sandbox 'UI4/WinUI/settings/app-language.txt'
$launch = @{
    FilePath = $exe
    WorkingDirectory = Split-Path -Parent $exe
    Environment = @{ FURINA_UI1_DIRECTORY = $sandbox; FURINA_UI6_PRODUCTION_DIRECTORY = $null }
    WindowStyle = 'Hidden'
    PassThru = $true
}

$systemLanguage = 'en'
for ($culture = [CultureInfo]::CurrentUICulture; $culture.Name; $culture = $culture.Parent) {
    if ($culture.Name -in 'zh-Hans', 'zh-CN', 'zh-SG', 'zh') {
        $systemLanguage = 'zh-Hans'
        break
    }
    if ($culture.Name -in 'en', 'zh-Hant') { break }
}

function Wait-LanguageCondition([string] $Description, [scriptblock] $Check) {
    $deadline = [DateTime]::UtcNow.AddSeconds(25)
    do {
        if ($app.HasExited) { throw "Preview exited while waiting for $Description ($($app.ExitCode))." }
        try {
            $result = & $Check
            if ($result) { return $result }
        } catch [ElementNotAvailableException] {
            # The popup may disappear while automation switches the selected item.
        }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Timeout waiting for $Description."
}

function Get-LanguageControl([string] $Id) {
    $condition = [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, $Id)
    Wait-LanguageCondition $Id { $window.FindFirst([TreeScope]::Descendants, $condition) }
}

function Get-LanguageOption([string] $Label) {
    $condition = [AndCondition]::new(
        [PropertyCondition]::new([AutomationElement]::NameProperty, $Label),
        [PropertyCondition]::new([AutomationElement]::ControlTypeProperty, [ControlType]::ListItem))
    $process = [PropertyCondition]::new([AutomationElement]::ProcessIdProperty, [int]$app.Id)
    Wait-LanguageCondition $Label {
        foreach ($top in [AutomationElement]::RootElement.FindAll([TreeScope]::Children, $process)) {
            $item = $top.FindFirst([TreeScope]::Descendants, $condition)
            if ($item -and !$item.Current.IsOffscreen) { return $item }
        }
    }
}

function Assert-LanguageSelection([AutomationElement] $Combo, [string] $Label) {
    $null = Wait-LanguageCondition "selected language $Label" {
        $selection = $Combo.GetCurrentPattern([SelectionPattern]::Pattern).Current.GetSelection()
        $selection.Count -eq 1 -and $selection[0].Current.Name -ceq $Label
    }
}

$cases = @(
    @{ Description = 'First start'; Language = $systemLanguage; Selected = 'system'; Select = 'en' },
    @{ Description = 'Restart with English'; Language = 'en'; Selected = 'en'; Select = 'zh-Hans' },
    @{ Description = 'Restart with Simplified Chinese'; Language = 'zh-Hans'; Selected = 'zh-Hans'; Select = 'system' },
    @{ Description = 'Restart with System default'; Language = $systemLanguage; Selected = 'system' },
    @{ Description = 'Unsupported preference falls back to English'; Language = 'en'; Selected = 'en'; Seed = 'fr-FR' }
)

try {
    foreach ($case in $cases) {
        if ($case.Seed) { [IO.File]::WriteAllText($preferenceFile, $case.Seed) }
        $chinese = $case.Language -eq 'zh-Hans'
        $settingsLabel = if ($chinese) { '设置' } else { 'Settings' }
        $languageLabel = if ($chinese) { '应用语言' } else { 'App language' }
        $systemLabel = if ($chinese) { '跟随系统' } else { 'System default' }
        $options = @{ system = $systemLabel; en = 'English'; 'zh-Hans' = '简体中文' }

        $app = Start-Process @launch
        try {
            $hwnd = Wait-LanguageCondition 'main window' {
                $app.Refresh()
                if ($app.MainWindowHandle -ne [IntPtr]::Zero) { return $app.MainWindowHandle }
            }
            $window = [AutomationElement]::FromHandle($hwnd)
            if ($window.Current.ProcessId -ne $app.Id) { throw 'Unexpected UI Automation process.' }
            $nav = Get-LanguageControl 'Ui4NavigationSettings'
            $null = Get-LanguageControl 'Ui4OverviewArchiveCount'
            $null = Wait-LanguageCondition 'enabled Settings navigation' { $nav.Current.IsEnabled }
            if ($nav.Current.Name -cne $settingsLabel) {
                throw "Expected navigation label '$settingsLabel', found '$($nav.Current.Name)'."
            }

            $pattern = $null
            if ($nav.TryGetCurrentPattern([SelectionItemPattern]::Pattern, [ref]$pattern)) {
                $pattern.Select()
            } else {
                $nav.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
            }
            $combo = Get-LanguageControl 'SettingsLanguage'
            if ($combo.Current.Name -cne $languageLabel) {
                throw "Expected language field '$languageLabel', found '$($combo.Current.Name)'."
            }
            Assert-LanguageSelection $combo $options[$case.Selected]
            if ($case.Description -eq 'First start' -and [IO.File]::Exists($preferenceFile)) {
                throw 'Opening Settings created a language override.'
            }
            if ($case.Select) {
                $expand = $combo.GetCurrentPattern([ExpandCollapsePattern]::Pattern)
                $expand.Expand()
                foreach ($label in $options.Values) { $null = Get-LanguageOption $label }
                $item = Get-LanguageOption $options[$case.Select]
                try { $item.GetCurrentPattern([SelectionItemPattern]::Pattern).Select() }
                catch [ElementNotAvailableException] {}
                if ($expand.Current.ExpandCollapseState -eq [ExpandCollapseState]::Expanded) { $expand.Collapse() }
                Assert-LanguageSelection $combo $options[$case.Select]
                $null = Wait-LanguageCondition "stored preference $($case.Select)" {
                    [IO.File]::Exists($preferenceFile) -and [IO.File]::ReadAllText($preferenceFile) -ceq $case.Select
                }
                $restartHint = Get-LanguageControl 'SettingsLanguageStatus'
                if ($restartHint.Current.Name -notmatch 'Restart FurinaChronicle|重启 FurinaChronicle') {
                    throw "Restart hint missing after save: '$($restartHint.Current.Name)'."
                }
            }
            if (![IO.File]::Exists((Join-Path $sandbox 'UI1/WinUI/ui1-preview.db3'))) {
                throw 'Isolated preview database missing.'
            }
            $app.Refresh()
            if (!$app.CloseMainWindow()) { throw 'Preview window is unavailable.' }
            if (!$app.WaitForExit(1200)) { $null = $app.CloseMainWindow() }
            if (!$app.WaitForExit(15000) -or $app.ExitCode -ne 0) { throw 'Preview did not exit cleanly.' }
            Write-Output "PASS $($case.Description)"
        } finally {
            if (!$app.HasExited) { $app.Kill(); $app.WaitForExit() }
            $app.Dispose()
        }
    }
} finally {
    $target = (Resolve-Path -LiteralPath $sandbox).ProviderPath
    $temp = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())
    if ($target -ceq $sandbox -and (Split-Path -Parent $target) -ceq $temp -and
        (Split-Path -Leaf $target) -match '^FurinaLanguage-[a-z0-9]{8}\.[a-z0-9]{3}$') {
        $entries = @(Get-ChildItem -LiteralPath $target -Recurse -Force)
        if (($entries + (Get-Item -LiteralPath $target)) | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) {
            throw 'Unexpected link in the isolated language fixture.'
        }
        foreach ($file in $entries | Where-Object { !$_.PSIsContainer }) {
            Remove-Item -LiteralPath $file.FullName
        }
        foreach ($directory in $entries | Where-Object PSIsContainer | Sort-Object { $_.FullName.Length } -Descending) {
            $directory.Delete($false)
        }
        (Get-Item -LiteralPath $target).Delete($false)
    }
}
