# Puts the version in ..\src\Snapback.csproj online: the source code, then the finished installer from ..\release\<version>\.
# It stays a draft until every file is there, so nobody can get half an update. -DryRun only shows what it would do.
param([switch]$DryRun)
$ErrorActionPreference = 'Stop'; [Net.ServicePointManager]::SecurityProtocol = 'Tls12'; $ProgressPreference = 'SilentlyContinue'; $root = Split-Path $PSScriptRoot
[xml]$proj = Get-Content "$root\src\Snapback.csproj"; $pg = $proj.Project.PropertyGroup | Select-Object -First 1; $ver = "$($pg.Version)".Trim(); $repo = "$($pg.UpdateRepo)".Trim(); $dir = "$root\release\$ver"
$m = Get-Content "$dir\update.json" -Raw -Encoding UTF8 | ConvertFrom-Json; if ($m.Version -ne $ver) { throw 'update.json is for another version.' }
foreach ($f in @($m.Setup) + @($m.Files | Where-Object Url)) { $p = "$dir\" + ($f.Url -split '/')[-1]; if (!$f.Url.StartsWith("https://github.com/$repo/releases/download/v$ver/") -or (Get-FileHash $p).Hash -ne $f.Sha) { throw "$p doesn't match update.json. Build again." } }
if (git -C $root status --porcelain) { throw 'Some source changes are not committed yet.' }
$files = Get-ChildItem $dir -File | Sort-Object { $_.Name -eq 'update.json' }; "Version $ver to $repo"; $files | ForEach-Object { "  {0}  {1:0.0} MB" -f $_.Name, ($_.Length / 1MB) }; if ($DryRun) { return }
git -C $root push -u origin main; if ($LASTEXITCODE) { throw 'The source could not be uploaded.' }
# The sign-in Git already keeps for GitHub. It is only used here and never shown.
$c = "protocol=https`nhost=github.com`n`n" | git credential fill; $token = ($c | Where-Object { $_ -like 'password=*' }) -replace '^password=', ''; if (!$token) { throw 'Not signed in to GitHub.' }
$h = @{ Authorization = "Bearer $token"; Accept = 'application/vnd.github+json'; 'User-Agent' = 'Snapback' }; $api = "https://api.github.com/repos/$repo/releases"
$body = @{ tag_name = "v$ver"; target_commitish = 'main'; name = "Snapback $ver"; body = (@($m.Notes) | ForEach-Object { "- $_" }) -join "`n"; draft = $true } | ConvertTo-Json
$r = Invoke-RestMethod $api -Method Post -Headers $h -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body))
foreach ($f in $files) { $a = Invoke-RestMethod "https://uploads.github.com/repos/$repo/releases/$($r.id)/assets?name=$($f.Name)" -Method Post -Headers $h -ContentType 'application/octet-stream' -InFile $f.FullName -TimeoutSec 3600; if ($a.name -ne $f.Name -or $a.size -ne $f.Length) { throw "$($f.Name) did not upload properly. The draft is not public." } }
$done = Invoke-RestMethod "$api/$($r.id)" -Method Patch -Headers $h -ContentType 'application/json' -Body '{"draft":false,"make_latest":"true"}'; "Online: $($done.html_url)"
