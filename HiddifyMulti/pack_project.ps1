param(
    [string]$ProjectDir = $PSScriptRoot,
    [int]$MaxFileSizeKB = 200 # Игнорировать файлы тяжелее 200 КБ (мусор/генерация)
)

if ([string]::IsNullOrWhiteSpace($ProjectDir)) {
    $ProjectDir = (Get-Location).Path
}

$folderName = Split-Path -Path $ProjectDir -Leaf
$baseName   = "${folderName}_src"

$outTxt  = Join-Path $ProjectDir "$baseName.txt"
$outHtml = Join-Path $ProjectDir "$baseName.html"
$outPdf  = Join-Path $ProjectDir "$baseName.pdf"

# Исключаем папки сборки, кэша, зависимостей и git (но оставляем .vscode)
$excludeRegex = '\\(bin|obj|Debug|Release|x64|x86|AnyCPU|Publish|\.vs|\.git|packages|node_modules|logs|TestResults|\.idea)\\'

# Только исходный код и конфиги проекта (никаких .exe, .dll, .xml и .txt логов)
$includeExts = @('.cs', '.xaml', '.csproj', '.sln', '.ini', '.json', '.config', '.ahk', '.ps1', '.py', '.md', '.razor', '.css', '.js', '.ts')

# Имена автогенерируемых файлов, которые не нужны
$excludeFiles = @('package-lock.json', 'packages.lock.json', 'project.assets.json', 'appsettings.Development.json')

$files = Get-ChildItem -Path $ProjectDir -Recurse -File | Where-Object {
    $full = $_.FullName
    $ext = $_.Extension.ToLower()
    
    # Пропускаем выходные файлы и скрипты упаковщика
    if ($_.Name -like "*_bundle.*" -or $_.Name -like "*_src.*" -or $_.Name -eq "pack_project.ps1" -or $_.Name -eq "unpack_project.ps1") { return $false }
    if ($excludeFiles -contains $_.Name) { return $false }
    if ($includeExts -notcontains $ext) { return $false }
    if ($_.Length -gt ($MaxFileSizeKB * 1024)) { return $false }
    if ($full -match $excludeRegex) { return $false }
    
    return $true
} | Sort-Object FullName

$genDate = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
$sbTxt   = [System.Text.StringBuilder]::new()
$sbHtml  = [System.Text.StringBuilder]::new()

# Шапка TXT
$null = $sbTxt.AppendLine("================================================================================")
$null = $sbTxt.AppendLine("SOURCE BUNDLE: $folderName ($ProjectDir)")
$null = $sbTxt.AppendLine("GENERATED: $genDate | TOTAL FILES: $($files.Count)")
$null = $sbTxt.AppendLine("================================================================================")
$null = $sbTxt.AppendLine("")

# Шапка HTML
$htmlHeader = @"
<!DOCTYPE html>
<html lang="ru">
<head>
<meta charset="UTF-8">
<title>Source Code: $folderName</title>
<style>
    body { font-family: 'Segoe UI', Tahoma, sans-serif; margin: 15px; background: #fff; color: #222; }
    .meta { background: #2d2d2d; color: #fff; padding: 12px 16px; border-radius: 4px; margin-bottom: 15px; }
    .meta h1 { margin: 0 0 5px 0; font-size: 18px; }
    .meta p { margin: 2px 0; font-size: 12px; color: #ccc; }
    .file-block { border: 1px solid #ccc; border-radius: 4px; margin-bottom: 14px; }
    .file-header { background: #eef2f5; padding: 6px 12px; font-weight: bold; font-family: Consolas, monospace; border-bottom: 1px solid #ccc; font-size: 12px; color: #005a9e; page-break-after: avoid; }
    pre { margin: 0; padding: 10px 12px; font-family: Consolas, monospace; font-size: 11px; line-height: 1.35; white-space: pre-wrap; word-wrap: break-word; }
</style>
</head>
<body>
<div class="meta">
    <h1>SOURCE CODE: $folderName</h1>
    <p>Generated: $genDate | Files: $($files.Count)</p>
</div>
"@
$null = $sbHtml.AppendLine($htmlHeader)

foreach ($f in $files) {
    $relPath = $f.FullName.Substring($ProjectDir.Length).TrimStart('\', '/')
    Write-Host "  + $relPath ($([math]::Round($f.Length / 1KB, 1)) KB)" -ForegroundColor Gray

    try {
        $content = [System.IO.File]::ReadAllText($f.FullName, [System.Text.Encoding]::UTF8)
    } catch {
        $content = "// [ERROR READING FILE: $($_.Exception.Message)]"
    }

    # Запись в TXT
    $null = $sbTxt.AppendLine("==================== [FILE_START: $relPath] ====================")
    $null = $sbTxt.AppendLine($content)
    $null = $sbTxt.AppendLine("==================== [FILE_END: $relPath] ====================")
    $null = $sbTxt.AppendLine("")

    # Запись в HTML
    $encodedPath    = [System.Net.WebUtility]::HtmlEncode($relPath)
    $encodedContent = [System.Net.WebUtility]::HtmlEncode($content)

    $null = $sbHtml.AppendLine("<div class='file-block'>")
    $null = $sbHtml.AppendLine("  <div class='file-header'>$encodedPath</div>")
    $null = $sbHtml.AppendLine("  <pre><code>$encodedContent</code></pre>")
    $null = $sbHtml.AppendLine("</div>")
}

$null = $sbHtml.AppendLine("</body></html>")

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($outTxt,  $sbTxt.ToString(),  $utf8NoBom)
[System.IO.File]::WriteAllText($outHtml, $sbHtml.ToString(), $utf8NoBom)

# Конвертация HTML в PDF через Edge или Chrome
$browserPaths = @(
    "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
    "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe",
    "$env:ProgramFiles\Google\Chrome\Application\chrome.exe",
    "${env:ProgramFiles(x86)}\Google\Chrome\Application\chrome.exe"
)
$browser = $browserPaths | Where-Object { Test-Path $_ } | Select-Object -First 1

if ($browser) {
    $htmlUri = ([System.Uri]$outHtml).AbsoluteUri
    $argsList = @(
        "--headless=new",
        "--disable-gpu",
        "--disable-extensions",
        "--log-level=3",
        "--no-pdf-header-footer",
        "--print-to-pdf=`"$outPdf`"",
        "`"$htmlUri`""
    )
    Start-Process -FilePath $browser -ArgumentList $argsList -Wait -NoNewWindow -RedirectStandardError "NUL"
}

Write-Host "`nГотово! Собрано файлов исходного кода: $($files.Count)" -ForegroundColor Cyan
Write-Host " -> TXT : $outTxt ($([math]::Round((Get-Item $outTxt).Length / 1KB, 1)) KB)" -ForegroundColor Green
Write-Host " -> HTML: $outHtml ($([math]::Round((Get-Item $outHtml).Length / 1KB, 1)) KB)" -ForegroundColor Green
if (Test-Path $outPdf) {
    Write-Host " -> PDF : $outPdf ($([math]::Round((Get-Item $outPdf).Length / 1KB, 1)) KB)" -ForegroundColor Green
}
