# Builds Snapback and puts a finished installer in ..\release\<version>\.
#   Write what changed in notes.txt, one line each, then run .\build.ps1
# Set the version in ..\src\Snapback.csproj first. -Out and -Repo are for tests.
param([string[]]$Notes = @(Get-Content "$PSScriptRoot\notes.txt" | Where-Object { $_.Trim() }), [string]$Out = "", [string]$Repo = "", [string]$Version = "")
$ErrorActionPreference = 'Stop'; $here = $PSScriptRoot; $root = Split-Path $here; $dotnet = 'C:\Program Files\dotnet'
[xml]$proj = Get-Content "$root\src\Snapback.csproj"; $pg = $proj.Project.PropertyGroup | Select-Object -First 1
if (!$Version) { $Version = "$($pg.Version)".Trim() }; if (!$Repo) { $Repo = "$($pg.UpdateRepo)".Trim() }; if (!$Out) { $Out = "$root\release\$Version" }
if (Test-Path "$Out\SnapbackSetup.exe") { throw "Version $Version is already built in $Out. Raise the version first." }
$work = Join-Path ([IO.Path]::GetTempPath()) ("snapback-build-" + [Guid]::NewGuid().ToString('N')); $app = "$work\app"; New-Item -ItemType Directory $app, $Out -Force | Out-Null
try {
  & "$dotnet\dotnet.exe" publish "$root\src\Snapback.csproj" -c Release -r win-x64 --self-contained false -p:DebugType=none "-p:Version=$Version" "-p:UpdateRepo=$Repo" -o $app -v q --nologo; if ($LASTEXITCODE) { throw 'The build failed.' }
  $own = Get-ChildItem $app -Recurse -File | Where-Object { $_.Length -lt 25MB } | ForEach-Object { $_.FullName.Substring($app.Length + 1) }
  # .NET and FFmpeg go in the same folder, so nothing has to be installed first.
  $need = (Get-Content "$app\Snapback.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.frameworks[0].version; $mm = ($need -split '\.')[0..1] -join '.'
  $v = Get-ChildItem "$dotnet\shared\Microsoft.WindowsDesktop.App" -Directory | Where-Object { $_.Name -match "^$([regex]::Escape($mm))\.\d+$" } | Sort-Object { [version]$_.Name } | Select-Object -Last 1 -ExpandProperty Name
  foreach ($d in "shared\Microsoft.NETCore.App\$v", "shared\Microsoft.WindowsDesktop.App\$v", "host\fxr\$v") { New-Item -ItemType Directory "$app\dotnet\$d" -Force | Out-Null; Copy-Item "$dotnet\$d\*" "$app\dotnet\$d" -Recurse }
  $ff = 'C:\ProgramData\chocolatey\lib\ffmpeg-full'; Copy-Item "$ff\tools\ffmpeg\bin\ffmpeg.exe", "$ff\tools\ffmpeg\bin\ffprobe.exe" $app
  New-Item -ItemType Directory "$app\licenses" | Out-Null; Copy-Item "$ff\legal\LICENSE.txt" "$app\licenses\FFmpeg and mpv (GPL 3).txt"; Copy-Item "$dotnet\LICENSE.txt" "$app\licenses\NET.txt"; Copy-Item "$dotnet\ThirdPartyNotices.txt" "$app\licenses\NET third party.txt"
  Copy-Item "$here\licenses-readme.txt" "$app\licenses\Read me.txt"
  $csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"; $wpf = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF"
  Set-Content "$work\ver.cs" "[assembly: System.Reflection.AssemblyVersion(`"$Version.0`")]"
  & $csc -nologo -optimize -target:winexe -platform:x64 "-out:$work\stub.exe" "-win32icon:$root\src\app.ico" "-win32manifest:$here\setup.manifest" "-resource:$root\src\app.ico,app.ico" "-resource:$root\src\logo.png,logo.png" "-lib:$wpf" -r:PresentationFramework.dll -r:PresentationCore.dll -r:WindowsBase.dll -r:System.Xaml.dll -r:System.Windows.Forms.dll "$here\Setup.cs" "$here\Lz.cs" "$work\ver.cs"; if ($LASTEXITCODE) { throw 'The installer did not compile.' }
  & $csc -nologo -optimize -platform:x64 "-out:$work\pack.exe" "$here\Pack.cs" "$here\Lz.cs"; if ($LASTEXITCODE) { throw 'The packer did not compile.' }
  $setup = "$Out\SnapbackSetup.exe"; & "$work\pack.exe" "$work\stub.exe" $app $Version $setup; if ($LASTEXITCODE) { throw 'Packing failed.' }
  # What the app reads to find out about this version. Small files are listed one by one so most updates are only a few MB.
  $base = "https://github.com/$Repo/releases/download/v$Version"; $files = @()
  foreach ($f in Get-ChildItem $app -Recurse -File) { $rel = $f.FullName.Substring($app.Length + 1); $url = ''; if ($own -contains $rel) { $asset = 'part-' + ($rel -replace '[^A-Za-z0-9.\-]', '-'); Copy-Item $f.FullName "$Out\$asset"; $url = "$base/$asset" }; $files += [ordered]@{ Path = $rel; Sha = (Get-FileHash $f.FullName).Hash; Size = $f.Length; Url = $url } }
  $m = [ordered]@{ Version = $Version; Notes = @($Notes); Setup = [ordered]@{ Path = 'SnapbackSetup.exe'; Sha = (Get-FileHash $setup).Hash; Size = (Get-Item $setup).Length; Url = "$base/SnapbackSetup.exe" }; Files = $files }
  [IO.File]::WriteAllText("$Out\update.json", ($m | ConvertTo-Json -Depth 5)); Get-ChildItem $Out | Select-Object Name, @{n = 'MB'; e = { [math]::Round($_.Length / 1MB, 2) } }
} finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
