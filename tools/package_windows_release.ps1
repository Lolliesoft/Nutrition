param(
    [Parameter(Mandatory = $true)]
    [string] $PublishedDirectory
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).ProviderPath
$source = (Resolve-Path -LiteralPath $PublishedDirectory).ProviderPath
$project = [xml](Get-Content -LiteralPath (Join-Path $root 'src/NutritionDiary.Wpf/CalorieContext.Wpf.csproj') -Raw)
$version = [version]$project.Project.PropertyGroup.Version
$tag = 'v' + $version.ToString(3)
$executable = Get-Item -LiteralPath (Join-Path $source 'CalorieContext.exe')
if ($executable.VersionInfo.ProductName -ne 'CalorieContext' -or
    ([version]$executable.VersionInfo.FileVersion).ToString(3) -ne $version.ToString(3)) {
    throw "The publish folder must contain the CalorieContext $tag build."
}
foreach ($file in @('CalorieContext.dll', 'CalorieContext.deps.json', 'CalorieContext.runtimeconfig.json', 'Data/catalog.sqlite')) {
    if (!(Test-Path -LiteralPath (Join-Path $source $file) -PathType Leaf)) { throw "The publish folder is missing $file." }
}

$publish = Join-Path $root 'publish'
New-Item -ItemType Directory -Path $publish -Force | Out-Null
$destination = Join-Path $publish "CalorieContext_${tag}_Windows-x64.zip"
$temporary = $destination + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
try {
    [IO.Compression.ZipFile]::CreateFromDirectory($source, $temporary, [IO.Compression.CompressionLevel]::Optimal, $false)
    $archive = [IO.Compression.ZipFile]::Open($temporary, [IO.Compression.ZipArchiveMode]::Update)
    try {
        if (!$archive.GetEntry('DEPENDENCY_NOTICES.txt')) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive, (Join-Path $root 'docs/DEPENDENCY_NOTICES.txt'), 'DEPENDENCY_NOTICES.txt') | Out-Null
        }
    }
    finally { $archive.Dispose() }
    [IO.File]::Move($temporary, $destination, $true)
    Get-FileHash -LiteralPath $destination -Algorithm SHA256
}
finally {
    if (Test-Path -LiteralPath $temporary -PathType Leaf) { Remove-Item -LiteralPath $temporary }
}
