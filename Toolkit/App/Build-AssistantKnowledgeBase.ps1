<#
.SYNOPSIS
    Builds App\ToolkitGUI\Data\Assistant\cde_kb.json from Docs\UserGuide\*.md.
#>
param(
    [string]$ToolkitRoot = ''
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($ToolkitRoot)) {
    $ToolkitRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
}

$docsDir = Join-Path $ToolkitRoot 'Docs\UserGuide'
$outputPath = Join-Path $ToolkitRoot 'App\ToolkitGUI\Data\Assistant\cde_kb.json'

if (-not (Test-Path -LiteralPath $docsDir)) {
    throw "UserGuide docs directory not found: $docsDir"
}

$outputDir = Split-Path $outputPath -Parent
if (-not (Test-Path -LiteralPath $outputDir)) {
    New-Item -ItemType Directory -Path $outputDir -Force | Out-Null
}

function Format-ChapterName([string]$fileStem) {
    $parts = $fileStem -split '_', 2
    if ($parts.Length -eq 2 -and ($parts[0] -match '^\d+$')) {
        return ($parts[1] -replace '_', ' ')
    }
    return ($fileStem -replace '_', ' ')
}

function Clean-MarkdownLine([string]$line) {
    $cleaned = [System.Text.RegularExpressions.Regex]::Replace($line, '[`*_>#\[\]]', ' ').Trim()
    if ($cleaned.Contains('|')) {
        $cells = $cleaned.Split('|', [System.StringSplitOptions]::RemoveEmptyEntries) |
            ForEach-Object { $_.Trim() } |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
        $cleaned = ($cells -join ' — ')
    }
    return $cleaned
}

$articles = New-Object 'System.Collections.Generic.List[object]'
$tableDividerRegex = [System.Text.RegularExpressions.Regex]::new('^\|?[\s:\-]+\|[\s:\-\|]*$')
$multiSpaceRegex = [System.Text.RegularExpressions.Regex]::new('\s{2,}')

foreach ($file in (Get-ChildItem -LiteralPath $docsDir -Filter '*.md' | Sort-Object Name)) {
    if ($file.Name.Equals('00_Cover.md', [System.StringComparison]::OrdinalIgnoreCase)) {
        continue
    }

    $chapter = Format-ChapterName $file.BaseName
    $currentHeading = $chapter
    $bodyLines = New-Object 'System.Collections.Generic.List[string]'

    $flushSection = {
        $cleaned = foreach ($l in $bodyLines) {
            if (-not $tableDividerRegex.IsMatch($l.Trim())) {
                $c = Clean-MarkdownLine $l
                if (-not [string]::IsNullOrWhiteSpace($c)) { $c }
            }
        }
        $body = $multiSpaceRegex.Replace((($cleaned) -join ' '), ' ').Trim()
        if (-not [string]::IsNullOrWhiteSpace($body) -and $body.Length -ge 25) {
            $articles.Add([PSCustomObject]@{
                chapter = $chapter
                heading = $currentHeading
                body    = $body
            })
        }
        $bodyLines.Clear()
    }

    foreach ($rawLine in (Get-Content -LiteralPath $file.FullName -Encoding UTF8)) {
        $line = $rawLine.Trim()
        if ($line.StartsWith('#')) {
            & $flushSection
            $heading = $line.TrimStart('#').Trim()
            $currentHeading = if ([string]::IsNullOrWhiteSpace($heading)) { $chapter } else { $heading }
        }
        else {
            $bodyLines.Add($line)
        }
    }

    & $flushSection
}

$json = $articles | ConvertTo-Json -Depth 4
[System.IO.File]::WriteAllText($outputPath, $json, (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("Built Assistant KB: {0} articles -> {1}" -f $articles.Count, $outputPath) -ForegroundColor Cyan
