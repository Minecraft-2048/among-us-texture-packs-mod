# Compile l'installateur (C# vers .NET Framework 4.8, present dans Windows 10 et 11). Compilateur Roslyn du SDK .NET.
#   .\compiler.ps1            -> bin\InstallateurPacks.exe
#   .\compiler.ps1 -Tests     -> bin\TestsInstallateur.exe (memes sources, sans fenetre, adresses locales)
param([switch]$Tests)
$ErrorActionPreference = "Stop"
$ici = $PSScriptRoot
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc = Get-ChildItem "$env:ProgramFiles\dotnet\sdk" -Directory | Sort-Object { [version]($_.Name -replace '-.*', '') } -Descending |
    ForEach-Object { Join-Path $_.FullName "Roslyn\bincore\csc.dll" } | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) { throw "SDK .NET introuvable (Roslyn)" }
New-Item -ItemType Directory -Force "$ici\bin" | Out-Null
$refs = "mscorlib", "System", "System.Core", "System.Drawing", "System.Windows.Forms", "System.IO.Compression", "System.IO.Compression.FileSystem",
        "System.Net.Http", "System.Web.Extensions" | ForEach-Object { "/r:$fw\$_.dll" }
$args2 = @("/nologo", "/nostdlib+", "/noconfig", "/langversion:latest", "/optimize+", "/deterministic+", "/platform:anycpu", "/codepage:65001")
if ($Tests) {
    $sortie = "$ici\bin\TestsInstallateur.exe"
    $args2 += "/target:exe", "/define:TESTS", "/main:AmongUsPacksInstaller.Tests", "$ici\Installateur.cs", "$ici\Tests.cs"
} else {
    $sortie = "$ici\bin\InstallateurPacks.exe"
    $args2 += "/target:winexe", "/win32manifest:$ici\app.manifest"
    if (Test-Path "$ici\icone.ico") { $args2 += "/win32icon:$ici\icone.ico" }
    $args2 += "$ici\Installateur.cs"
}
& dotnet $csc @args2 $refs "/out:$sortie"
if ($LASTEXITCODE -ne 0) { throw "compilation ratee" }
"$sortie ($((Get-Item $sortie).Length) octets)"
