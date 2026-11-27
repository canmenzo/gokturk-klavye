$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /target:winexe /codepage:65001 /optimize+ `
    /reference:System.Windows.Forms.dll /reference:System.Drawing.dll `
    "/out:$PSScriptRoot\GokturkKlavye.exe" "$PSScriptRoot\GokturkKlavye.cs"
exit $LASTEXITCODE
