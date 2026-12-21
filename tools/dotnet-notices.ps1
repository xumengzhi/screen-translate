# Both publish scripts set $projectName to their application assembly name.
function Copy-DotNetNotices([string]$Published, [string]$AssetsManifest) {
    $dependenciesPath = Join-Path $Published "$projectName.deps.json"
    $dependencies = Get-Content -LiteralPath $dependenciesPath -Raw | ConvertFrom-Json
    $assets = Get-Content -LiteralPath $AssetsManifest -Raw | ConvertFrom-Json
    $packageFolders = $assets.packageFolders.PSObject.Properties.Name
    $runtimePacks = $dependencies.libraries.PSObject.Properties.Name |
        Where-Object { $_ -like 'runtimepack.*' }

    if (!$runtimePacks) { throw 'Published app has no self-contained .NET runtime packs.' }

    foreach ($runtimePack in $runtimePacks) {
        $name, $version = ($runtimePack -replace '^runtimepack\.', '').Split('/')
        $relativePath = Join-Path $name.ToLowerInvariant() $version
        $package = $packageFolders |
            ForEach-Object { Join-Path $_ $relativePath } |
            Where-Object { Test-Path -LiteralPath $_ -PathType Container } |
            Select-Object -First 1
        if (!$package) { throw "Could not locate the restored $name runtime pack." }

        $notices = Get-ChildItem -LiteralPath $package -File |
            Where-Object { $_.Name -match '^(LICENSE|THIRD[-_ ]?PARTY[-_ ]?NOTICES)' }
        if (!$notices) { throw "The $name runtime pack has no license or notice files." }

        $noticeDirectory = Join-Path $Published "licenses\$name"
        [void][IO.Directory]::CreateDirectory($noticeDirectory)
        foreach ($notice in $notices) {
            Copy-Item -LiteralPath $notice.FullName -Destination $noticeDirectory
        }
    }
}
