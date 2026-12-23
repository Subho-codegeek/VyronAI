#Requires -Version 5.1
<#
.SYNOPSIS
    Development helper: lists interactive UI elements without an accessible name on each Vyron page.
.EXAMPLE
    ./scripts/a11y-audit.ps1
#>
param(
    [string]$ProcessName = 'Vyron',
    [string[]]$Pages = @('Dashboard', 'System Scan', 'Processes', 'Startup Apps', 'Services', 'AI Assistant', 'Optimization History', 'AI Model Manager', 'Settings')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$ae = [System.Windows.Automation.AutomationElement]
$ct = [System.Windows.Automation.ControlType]
$interactive = @($ct::Button, $ct::CheckBox, $ct::ComboBox, $ct::Edit, $ct::Hyperlink, $ct::RadioButton, $ct::Slider, $ct::Spinner, $ct::SplitButton, $ct::ListItem, $ct::MenuItem, $ct::Tab, $ct::TabItem)

$process = Get-Process $ProcessName | Select-Object -First 1
$condition = New-Object System.Windows.Automation.PropertyCondition($ae::ProcessIdProperty, $process.Id)
$window = $ae::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $condition)
$total = 0
foreach ($page in $Pages) {
    & (Join-Path $PSScriptRoot 'ui-invoke.ps1') -ProcessName $ProcessName -Name $page | Out-Null
    Start-Sleep -Seconds 3
    $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    $unnamed = foreach ($element in $all) {
        $info = $element.Current
        if ($interactive -contains $info.ControlType -and [string]::IsNullOrWhiteSpace($info.Name) -and -not $info.IsOffscreen) {
            '{0} [{1}] id={2} class={3}' -f $info.ControlType.ProgrammaticName, $info.LocalizedControlType, $info.AutomationId, $info.ClassName
        }
    }
    $unnamed = @($unnamed | Sort-Object -Unique)
    $total += $unnamed.Count
    Write-Host ("{0}: {1} unnamed interactive element(s)" -f $page, $unnamed.Count)
    $unnamed | ForEach-Object { Write-Host "    $_" }
}
Write-Host "Total: $total"
