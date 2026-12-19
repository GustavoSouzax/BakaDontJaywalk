#Requires -Version 7.2
# After a Release build, package the staged mod without changing the local playset.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
[xml]$project = Get-Content -Raw -LiteralPath "$root\BakaDontJaywalk.csproj"
[xml]$publication = Get-Content -Raw -LiteralPath "$root\Properties\PublishConfiguration.xml"
$version = $project.SelectSingleNode('//Version').InnerText
$dist = Join-Path $root 'distribution'
$stage = Join-Path $root 'staging\BakaDontJaywalk'
$null = New-Item -ItemType Directory -Path $dist -Force
$assembly = [Reflection.AssemblyName]::GetAssemblyName("$stage\BakaDontJaywalk.dll")
if ($assembly.Version.ToString(3) -ne $version -or $publication.Publish.ModVersion.Value -ne $version -or
    !(Select-String -LiteralPath "$stage\BakaDontJaywalk.mjs" -SimpleMatch "Version: $version")) {
    throw 'O projeto, o painel, o pacote de publicação e a DLL precisam ter a mesma versão.'
}
foreach ($item in @($publication.Publish.Thumbnail) + @($publication.Publish.Screenshot)) {
    if (!(Test-Path -LiteralPath (Join-Path $root $item.Value) -PathType Leaf)) { throw "Imagem ausente em $($item.Value)" }
}
foreach ($pair in @(
    @('UI\BakaDontJaywalk.mjs','BakaDontJaywalk.mjs'),
    @('images\BakaDontJaywalk-Pedestre.svg','images\BakaDontJaywalk-Pedestre.svg'),
    @('bin\Release\net48\BakaDontJaywalk.dll','BakaDontJaywalk.dll')
)) {
    $source = Get-FileHash -LiteralPath (Join-Path $root $pair[0])
    $compiled = Get-FileHash -LiteralPath (Join-Path $stage $pair[1])
    if ($source.Hash -ne $compiled.Hash) { throw "Recompile antes de empacotar $($pair[0])" }
}

# Verify the embedded translations without loading or running the game assembly.
$reader = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead("$stage\BakaDontJaywalk.dll"))
try {
    $meta = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($reader)
    $section = $reader.GetSectionData($reader.PEHeaders.CorHeader.ResourcesDirectory.RelativeVirtualAddress)
    $files = @(Get-ChildItem -File -LiteralPath "$root\src\Localization" -Filter '*.json')
    $hashes = @{}
    foreach ($handle in $meta.ManifestResources) {
        $res = $meta.GetManifestResource($handle)
        $name = $meta.GetString($res.Name)
        if ($name -notlike 'BakaDontJaywalk.Localization.*.json') { continue }
        $length = [BitConverter]::ToInt32([byte[]]$section.GetContent($res.Offset, 4), 0)
        $data = [byte[]]$section.GetContent($res.Offset + 4, $length)
        $hashes[$name] = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($data))
    }
    if ($files.Count -ne 12 -or $hashes.Count -ne 12) { throw 'São esperados 12 idiomas no projeto e na DLL.' }
    foreach ($file in $files) {
        if ($hashes["BakaDontJaywalk.Localization.$($file.Name)"] -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
            throw "Recompile antes de empacotar a tradução $($file.Name)"
        }
    }
} finally { $reader.Dispose() }

function Write-ModArchive([string]$variant, [string]$baseDir, [string[]]$files) {
    $path = Join-Path $dist "BakaDontJaywalk-$version-$variant.zip"
    $stream = [IO.File]::Open($path, [IO.FileMode]::Create)
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($name in $files) {
                $file = Join-Path $baseDir $name
                $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file, $name.Replace('\','/'))
            }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }
    $check = [IO.Compression.ZipFile]::OpenRead($path)
    try {
        if ($check.Entries.Count -ne $files.Count) { throw "Quantidade inesperada em $path" }
        foreach ($name in $files) {
            $inputStream = $check.GetEntry($name.Replace('\','/')).Open()
            try {
                if ((Get-FileHash -InputStream $inputStream).Hash -ne (Get-FileHash -LiteralPath (Join-Path $baseDir $name)).Hash) {
                    throw "Falha ao verificar $name"
                }
            } finally { $inputStream.Dispose() }
        }
        Write-Output "$variant $version - $($files.Count) arquivos verificados"
    } finally { $check.Dispose() }
}

function Get-ProjectFiles([string[]]$folders) {
    foreach ($folder in $folders) {
        Get-ChildItem -LiteralPath (Join-Path $root $folder) -File -Recurse |
            Sort-Object FullName | ForEach-Object { [IO.Path]::GetRelativePath($root, $_.FullName) }
    }
}

$projectFiles = @('BakaDontJaywalk.csproj') + @(Get-ProjectFiles @('src','UI','images','Properties'))
$windows = @('BakaDontJaywalk.dll','BakaDontJaywalk_win_x86_64.dll','0Harmony.dll',
             'BakaDontJaywalk.mjs','images\BakaDontJaywalk-Pedestre.svg')
$windowsFiles = @($windows | ForEach-Object { "BakaDontJaywalk\$_" })
$source = $projectFiles + @('README.md','.gitignore','package.ps1') + @(Get-ProjectFiles @('docs','tests'))
$publish = $projectFiles + @($windowsFiles | ForEach-Object { "staging\$_" }) +
    @('staging\BakaDontJaywalk\BakaDontJaywalk_linux_x86_64.so','staging\BakaDontJaywalk\BakaDontJaywalk_mac_x86_64.bundle')
Write-ModArchive 'Windows' "$root\staging" $windowsFiles
Write-ModArchive 'GitHub' $root $source
Write-ModArchive 'Paradox' $root $publish
