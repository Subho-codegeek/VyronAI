<#
.SYNOPSIS
    Development helper: invokes a UI element (button, navigation item, toggle) in a running app by its
    accessible name using Windows UI Automation. Used for smoke-testing the WinUI interface.
.EXAMPLE
    ./scripts/ui-invoke.ps1 -ProcessName Vyron -Name "Scan System"
#>
param(
    [Parameter(Mandatory = $true)][string]$ProcessName,
    [Parameter(Mandatory = $true)][string]$Name,
    [int]$TimeoutSeconds = 10
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$process = Get-Process -Name $ProcessName | Select-Object -First 1
if (-not $process) { throw "Process '$ProcessName' is not running." }
# Process.MainWindowHandle can point at a tooltip/popup; find the largest top-level window of the process instead.
$pidCondition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
$root = [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $pidCondition) |
    Sort-Object { $_.Current.BoundingRectangle.Width * $_.Current.BoundingRectangle.Height } -Descending | Select-Object -First 1
if (-not $root) { throw "No window found for process '$ProcessName'." }
$condition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Name)

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$element = $null
while (-not $element -and (Get-Date) -lt $deadline) {
    $element = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
    if (-not $element) { Start-Sleep -Milliseconds 300 }
}
if (-not $element) { throw "Element '$Name' not found." }

# Text inside a composite button is not invokable itself; walk up to the nearest control that is.
$walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
$candidate = $element
for ($i = 0; $i -lt 4 -and $candidate; $i++) {
    $probe = $null
    if ($candidate.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$probe) -or
        $candidate.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$probe) -or
        $candidate.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$probe)) {
        $element = $candidate
        break
    }
    $candidate = $walker.GetParent($candidate)
}

$pattern = $null
if ($element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) {
    $pattern.Invoke()
} elseif ($element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) {
    $pattern.Select()
} elseif ($element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) {
    $pattern.Toggle()
} elseif ($element.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$pattern)) {
    $pattern.Expand()
} else {
    throw "Element '$Name' does not support invoke, select, toggle or expand."
}
Write-Output "Invoked '$Name'"
