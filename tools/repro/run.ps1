# Windows PowerShell 5.1: starts the app and serves its screenshot and click requests.
param($Exe, $Out)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null
$env:BSH_REPRO_DIR = $Out
$p = Start-Process $Exe -PassThru
$request = Join-Path $Out 'request.txt'
$end = (Get-Date).AddMinutes(12)
while ((Get-Date) -lt $end -and -not (Test-Path "$Out\done")) {
  if ($p.HasExited) { "APP EXITED $($p.ExitCode)" | Add-Content "$Out\log.txt"; break }
  if (Test-Path $request) {
    try {
      $a = (Get-Content $request -Raw).Trim().Split('|')
      if ($a[0] -eq 'shot') {
        $b = [Windows.Forms.SystemInformation]::VirtualScreen
        $bmp = New-Object Drawing.Bitmap $b.Width, $b.Height
        [Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size)
        $bmp.Save("$Out\$($a[1]).png")
      } else {
        $A1 = [Windows.Automation.AutomationElement]; $tree = [Windows.Automation.TreeScope]
        $byPid = New-Object Windows.Automation.PropertyCondition $A1::ProcessIdProperty, $p.Id
        $byName = New-Object Windows.Automation.PropertyCondition $A1::NameProperty, $a[2]
        $byType = New-Object Windows.Automation.PropertyCondition $A1::ControlTypeProperty, ([Windows.Automation.ControlType]::Button)
        $button = $null
        $roots = @($A1::RootElement.FindAll($tree::Children, $byPid))
        foreach ($w in $roots) {
          foreach ($c in @($w) + @($w.FindAll($tree::Descendants, (New-Object Windows.Automation.PropertyCondition $A1::ControlTypeProperty, ([Windows.Automation.ControlType]::Window))))) {
            if ($c.Current.Name -eq $a[1]) {
              $x = $c.FindFirst($tree::Descendants, (New-Object Windows.Automation.AndCondition $byName, $byType))
              if ($x) { $button = $x }
            }
          }
        }
        if ($button) { $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); "   clicked $($a[1])/$($a[2])" | Add-Content "$Out\clicks.txt" }
        else { "   NOT FOUND $($a[1])/$($a[2])" | Add-Content "$Out\clicks.txt" }
      }
    } catch { "   REQUEST FAILED $_" | Add-Content "$Out\clicks.txt" }
    Remove-Item $request -Force
  }
  Start-Sleep -Milliseconds 50
}
if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }
Copy-Item "$env:APPDATA\Alexosoft\Backup Service Home 3\*.log*" $Out -ErrorAction SilentlyContinue
Remove-Item "$Out\data", "$Out\target" -Recurse -Force -ErrorAction SilentlyContinue
