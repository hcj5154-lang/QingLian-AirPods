param([switch]$Test)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
  $fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
  $wm="$env:WINDIR\System32\WinMetadata"
  $flags=@('/nologo','/utf8output','/codepage:65001','/platform:x64','/optimize+','/langversion:5',
    "/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\WPF\WindowsBase.dll",
    "/r:$fx\System.Xaml.dll","/r:$fx\System.Drawing.dll","/r:$fx\System.Windows.Forms.dll")
  & "$fx\csc.exe" @flags /t:exe /out:IconBuilder.exe IconBuilder.cs
  if($LASTEXITCODE -ne 0){throw 'Failed to compile icon tool.'}
  & .\IconBuilder.exe
  if($LASTEXITCODE -ne 0){throw 'Failed to create icon.'}
  $flags += @("/r:$fx\System.Runtime.dll","/r:$fx\System.Runtime.WindowsRuntime.dll","/r:$fx\System.Runtime.InteropServices.WindowsRuntime.dll",
    "/r:$wm\Windows.Foundation.winmd","/r:$wm\Windows.Devices.winmd",
    '/win32manifest:app.manifest','/win32icon:QingLian.ico','/resource:Shell.xaml','/resource:Case.xaml','/resource:Logo.xaml',
    'App.cs','Flow.cs','Pairing.cs','Classic.cs','Audio.cs')
  if($Test){
    & "$fx\csc.exe" /target:exe /main:EarLink.ShellTest /out:Test.exe @flags Test.cs
  } else {
    & "$fx\csc.exe" /target:winexe /out:QingLian.exe @flags
  }
  if($LASTEXITCODE -ne 0){throw 'Build failed.'}
} finally { Pop-Location }
