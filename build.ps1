$d = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $d
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
Get-Process HeyClaudio -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 700
& "$fw\csc.exe" /nologo /target:winexe /optimize+ /out:HeyClaudio.exe /lib:"$fw\WPF" /r:System.Speech.dll /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll HeyClaudio.cs Mic.cs Wake.cs Topics.cs
"compile exit $LASTEXITCODE"
