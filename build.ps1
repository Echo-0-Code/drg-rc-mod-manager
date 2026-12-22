# Runs the tests, then builds bin\RogueCoreModManager.exe. You only need Windows.
# To also list the mods of a real game folder, add: -ReadGame "C:\path\to\game"
# This only reads the folder.
# To also test with the real UE4SS from the internet, add: -Online
param([switch]$Online, [string]$TestDir = (Join-Path $env:TEMP ('rcmm-' + [guid]::NewGuid())), [string]$ReadGame)
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = @('PresentationFramework', 'PresentationCore', 'WindowsBase', 'UIAutomationTypes' | ForEach-Object { "/r:$fw\WPF\$_.dll" })
$refs += 'System.Xaml', 'System.Windows.Forms', 'System.IO.Compression', 'System.IO.Compression.FileSystem', 'System.Web.Extensions', 'System.Security' | ForEach-Object { "/r:$fw\$_.dll" }
$sources = 'Core.cs', 'Ue4ss.cs', 'Logins.cs', 'Updates.cs', 'ModList.cs', 'App.cs', 'UpdatesWindow.cs' | ForEach-Object { "$PSScriptRoot\$_" }
$common = @('/nologo', '/warn:4', '/platform:x64', '/optimize+', "/win32manifest:$PSScriptRoot\app.manifest", "/win32icon:$PSScriptRoot\icon.ico", "/resource:$PSScriptRoot\Window.xaml,Window.xaml", "/resource:$PSScriptRoot\UpdatesWindow.xaml,UpdatesWindow.xaml") + $refs
New-Item -ItemType Directory -Force $TestDir, "$PSScriptRoot\bin" | Out-Null
& "$fw\csc.exe" @common /target:exe /main:RogueCoreModManager.Tests "/out:$TestDir\tests.exe" @sources "$PSScriptRoot\Tests.cs"
if ($LASTEXITCODE) { exit 1 }
$testArgs = @($TestDir)
if ($Online) { $testArgs += '-Online' }
if ($ReadGame) { $testArgs += $ReadGame }
& "$TestDir\tests.exe" @testArgs
if ($LASTEXITCODE) { exit 1 }
& "$fw\csc.exe" @common /target:winexe /main:RogueCoreModManager.Program "/out:$PSScriptRoot\bin\RogueCoreModManager.exe" @sources
if ($LASTEXITCODE) { exit 1 }
'Built bin\RogueCoreModManager.exe'
