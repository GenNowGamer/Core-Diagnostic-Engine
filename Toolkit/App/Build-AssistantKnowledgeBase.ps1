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
        $cleaned = ($cells -join (" $([char]0x2014) "))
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

# 2. Index XAML UI Views & Tooltips (App\ToolkitGUI\Views\*View.xaml)
$viewsDir = Join-Path $ToolkitRoot 'App\ToolkitGUI\Views'
if (Test-Path -LiteralPath $viewsDir) {
    $emDash = [char]0x2014
    $controlTags = @('Button', 'CheckBox', 'ToggleButton', 'MenuItem')
    foreach ($xamlFile in (Get-ChildItem -LiteralPath $viewsDir -Filter '*View.xaml' | Sort-Object Name)) {
        try {
            [xml]$doc = Get-Content -LiteralPath $xamlFile.FullName -Encoding UTF8 -Raw
        }
        catch {
            continue
        }

        $viewStem = $xamlFile.BaseName -replace 'View$', ''
        $viewTitle = [System.Text.RegularExpressions.Regex]::Replace($viewStem, '([a-z])([A-Z])', '$1 $2')
        $entries = New-Object 'System.Collections.Generic.List[string]'
        $seenLabels = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

        foreach ($tag in $controlTags) {
            foreach ($node in $doc.GetElementsByTagName($tag)) {
                $label = $null
                foreach ($attrName in @('Content', 'Header')) {
                    $attr = $node.Attributes[$attrName]
                    if ($attr -and -not [string]::IsNullOrWhiteSpace($attr.Value)) {
                        $val = $attr.Value.Trim()
                        if (-not $val.StartsWith('{')) {
                            $label = $val
                            break
                        }
                    }
                }
                if ([string]::IsNullOrWhiteSpace($label)) { continue }

                $tooltip = $null
                $ttAttr = $node.Attributes['ToolTip']
                if ($ttAttr -and -not [string]::IsNullOrWhiteSpace($ttAttr.Value)) {
                    $ttVal = $ttAttr.Value.Trim()
                    if (-not $ttVal.StartsWith('{')) {
                        $tooltip = $ttVal
                    }
                }

                $cleanLabel = $label.Replace('_', '')
                if ($seenLabels.Add($cleanLabel)) {
                    if ($tooltip) {
                        $entries.Add("$cleanLabel ($tooltip)")
                    }
                    else {
                        $entries.Add($cleanLabel)
                    }
                }
            }
        }

        if ($entries.Count -gt 0) {
            $bodyText = "Controls and actions available in ${viewTitle}: " + ($entries -join '; ') + '.'
            $articles.Add([PSCustomObject]@{
                chapter = 'UI Controls & Actions'
                heading = "$viewTitle $emDash Buttons & Controls"
                body    = $bodyText
            })
        }
    }
}

# 3. Index CHU Hardware Test Catalog (Config\HardwareTestCatalog.json)
$chuCatalogPath = Join-Path $ToolkitRoot 'Config\HardwareTestCatalog.json'
if (Test-Path -LiteralPath $chuCatalogPath) {
    try {
        $chuJson = Get-Content -LiteralPath $chuCatalogPath -Encoding UTF8 -Raw | ConvertFrom-Json
        if ($chuJson -and $chuJson.tests) {
            $emDash = [char]0x2014
            $byCat = $chuJson.tests | Group-Object -Property category
            foreach ($grp in $byCat) {
                $catName = if ([string]::IsNullOrWhiteSpace($grp.Name)) { 'General' } else { $grp.Name }
                $testDescs = New-Object 'System.Collections.Generic.List[string]'
                foreach ($t in ($grp.Group | Sort-Object order)) {
                    $modes = @()
                    if ($t.profiles -and $t.profiles.quick) { $modes += 'Quick' }
                    if ($t.profiles -and $t.profiles.extended) { $modes += 'Extended' }
                    $platforms = @()
                    if ($t.implementations -and $t.implementations.windows) { $platforms += 'Windows' }
                    if ($t.implementations -and $t.implementations.uefi) { $platforms += 'UEFI' }
                    $metaParts = @()
                    if ($modes.Count -gt 0) { $metaParts += ($modes -join '/') }
                    if ($platforms.Count -gt 0) { $metaParts += ($platforms -join '+') }
                    $meta = if ($metaParts.Count -gt 0) { " [" + ($metaParts -join ', ') + "]" } else { '' }
                    $testDescs.Add("$($t.displayName) ($($t.id))$meta")
                }
                if ($testDescs.Count -gt 0) {
                    $articles.Add([PSCustomObject]@{
                        chapter = 'Hardware Test Catalog (CHU)'
                        heading = "CHU $catName Tests"
                        body    = "Core Hardware Utility (CHU) $catName diagnostic tests: " + ($testDescs -join '; ') + '.'
                    })
                }
            }
        }
    }
    catch {
        Write-Warning "Failed to index CHU HardwareTestCatalog.json: $($_.Exception.Message)"
    }
}

$json = $articles | ConvertTo-Json -Depth 4
[System.IO.File]::WriteAllText($outputPath, $json, (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("Built Assistant KB: {0} articles -> {1}" -f $articles.Count, $outputPath) -ForegroundColor Cyan

# 4. Build precomputed semantic vector index if ONNX model and indexer project exist
$modelPath = Join-Path $ToolkitRoot 'App\ToolkitGUI\Data\Assistant\Embeddings\model_quantized.onnx'
$indexerProj = Join-Path $ToolkitRoot 'App\CdeKbIndexer\CdeKbIndexer.csproj'
if ((Test-Path -LiteralPath $modelPath) -and (Test-Path -LiteralPath $indexerProj)) {
    dotnet run --project $indexerProj -c Release -- $ToolkitRoot | Out-Host
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "CdeKbIndexer exited with code $LASTEXITCODE (semantic index not updated)."
    }
}
