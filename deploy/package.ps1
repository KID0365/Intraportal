# PowerShell 7. Run after pnpm install and dotnet restore --locked-mode.
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
if (Test-Path .tools/dotnet/dotnet.exe) {
    $env:DOTNET_ROOT = "$PWD\.tools\dotnet"
    $env:DOTNET_CLI_HOME = "$PWD\.tools"
    $env:Path = "$env:DOTNET_ROOT;$env:Path"
    $env:NUGET_PACKAGES = "$PWD\.tools\nuget"
}
$stage = (New-Item -ItemType Directory -Path (Join-Path .work ("dist-" + [guid]::NewGuid().ToString('N'))) -Force).FullName
$app = Join-Path $stage 'app'
$version = ([xml](Get-Content src/Portal/Portal.csproj -Raw)).Project.PropertyGroup.Version
$dest = (New-Item -ItemType Directory -Path "artifacts/$version" -Force).FullName
Get-Content docker-compose.yml | ForEach-Object { $_ -replace '^    build:.*$', '    pull_policy: never' } | Set-Content "$dest/docker-compose.offline.yml" -Encoding utf8NoBOM
Copy-Item .env.example "$dest/.env.example" -Force
Push-Location src/Web
try {
    node node_modules/vue-tsc/bin/vue-tsc.js --noEmit
    if ($LASTEXITCODE) { throw 'Vue type check failed' }
    node node_modules/vite/bin/vite.js build
    if ($LASTEXITCODE) { throw 'Vite failed' }
} finally { Pop-Location }
dotnet publish src/Portal/Portal.csproj --no-restore -c Release -o "$stage/backend" -p:UseAppHost=false -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE) { throw 'Publish failed' }
New-Item -Path "$app/runtimes", "$stage/deploy", "$stage/tests/Sso" -ItemType Directory -Force | Out-Null
Get-ChildItem "$stage/backend" -File | Where-Object Extension -ne '.pdb' | Copy-Item -Destination $app
foreach ($rid in 'win-x64','win-arm64','osx-arm64','osx-x64','linux-x64','linux-arm64') {
    Copy-Item "$stage/backend/runtimes/$rid" "$app/runtimes/" -Recurse
}
Copy-Item src/Web/dist "$app/wwwroot" -Recurse
Copy-Item LICENSE,docs/THIRD-PARTY-NOTICES.txt $app
Copy-Item docs,README.md,CHANGELOG.md,LICENSE,start.cmd,.env.example,docker-compose.yml $stage -Recurse
Copy-Item "$dest/docker-compose.offline.yml" $stage
Copy-Item deploy/portal.nginx.conf,deploy/settings.example.json "$stage/deploy/"
Copy-Item deploy/Dockerfile.release "$stage/Dockerfile"
Copy-Item tests/*.mjs,tests/browser.cjs "$stage/tests/"
New-Item "$stage/tests/Policy" -ItemType Directory | Out-Null
Copy-Item tests/Policy/Program.cs "$stage/tests/Policy/"
Copy-Item tests/Sso/smoke.mjs "$stage/tests/Sso/"
Set-Content "$stage/.dockerignore" -Value @('**','!app/','!app/**','**/*.db*','**/*.pfx') -Encoding utf8NoBOM
$zip = Join-Path $dest "Intraportal-$version.zip"
# A fixed allow-list keeps local instances and the SDK out of the archive.
$items = 'app','deploy','docs','tests','Dockerfile','README.md','CHANGELOG.md','LICENSE','start.cmd','docker-compose.yml','docker-compose.offline.yml','.env.example','.dockerignore'
$release = (New-Item -Path "$stage/release" -ItemType Directory).FullName
foreach ($item in $items) { Copy-Item -LiteralPath "$stage/$item" -Destination $release -Recurse -Force }
[System.IO.Compression.ZipFile]::CreateFromDirectory($release,"$stage/release.zip")
Copy-Item -LiteralPath "$stage/release.zip" -Destination $zip -Force
Copy-Item -LiteralPath $app -Destination $dest -Recurse -Force
Get-FileHash -LiteralPath $zip | Format-List
