<#
.SYNOPSIS
Puts back one of Taskel's daily backups, on Windows. Run it in PowerShell as administrator:

  powershell -ExecutionPolicy Bypass -File taskel-restore.ps1 D:\Backup\Taskel\taskel-2026-12-25_02-00-04

.DESCRIPTION
The copy is checked and restored beside the current database first. Only then do the two change places, and the
current one is kept under another name, so nothing is lost if the wrong copy was chosen.
#>
param(
    [Parameter(Mandatory = $true, Position = 0)][string]$Copy,
    [string]$Database = 'taskel',
    # Taskel's own PostgreSQL account.
    [string]$Owner = 'taskel',
    [string]$Attachments = 'C:\TaskelData\attachments',
    # The IIS application pool; empty if you stop and start Taskel yourself.
    [string]$AppPool = 'Taskel',
    [string]$PgHost = 'localhost',
    [int]$PgPort = 5432,
    # The PostgreSQL account that creates databases.
    [string]$PgUser = 'postgres',
    # The folder with pg_restore.exe; empty: the newest version installed.
    [string]$PgBin = '',
    # Do not ask for confirmation.
    [switch]$Yes
)

$ErrorActionPreference = 'Stop'

function Stop-WithError([string]$Message) { throw $Message }

function Find-PgBin {
    if ($PgBin) { return $PgBin }
    $parent = Join-Path $env:ProgramFiles 'PostgreSQL'
    if (Test-Path -LiteralPath $parent) {
        $newest = Get-ChildItem -LiteralPath $parent -Directory | Where-Object { $_.Name -match '^\d+$' } |
            Sort-Object { [int]$_.Name } -Descending |
            ForEach-Object { Join-Path $_.FullName 'bin' } |
            Where-Object { Test-Path -LiteralPath (Join-Path $_ 'pg_restore.exe') } | Select-Object -First 1
        if ($newest) { return $newest }
    }
    Stop-WithError 'Nu găsesc programele PostgreSQL. Dă folderul lor cu -PgBin.'
}

# The programs' own messages go to the console; only the exit code says whether they worked.
function Invoke-Pg([string]$Tool, [string[]]$Arguments) {
    & (Join-Path $bin $Tool) @Arguments
    if ($LASTEXITCODE -ne 0) { Stop-WithError "$Tool s-a încheiat cu eroarea $LASTEXITCODE." }
}

# From a file: Windows PowerShell loses the quotes inside an argument.
function Invoke-Sql([string]$Sql) {
    $file = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllText($file, $Sql)
        Invoke-Pg 'psql' @('-X', '-q', '-A', '-t', '-v', 'ON_ERROR_STOP=1', '-d', 'postgres', '-f', $file)
    }
    finally { Remove-Item -LiteralPath $file }
}

$code = 0
$askedPassword = $false
$stopped = $false
$created = $false
$moved = $false
$switched = $false
$new = $null
$variables = 'PGHOST', 'PGPORT', 'PGUSER'
$before = @{}
foreach ($name in $variables) { $before[$name] = [Environment]::GetEnvironmentVariable($name) }
try {
    # They become part of SQL commands.
    foreach ($name in $Database, $Owner) {
        if ($name -notmatch '^[A-Za-z_][A-Za-z0-9_-]{0,39}$') { Stop-WithError "Nume nepermis: $name" }
    }
    $bin = Find-PgBin
    $env:PGHOST = $PgHost
    $env:PGPORT = "$PgPort"
    $env:PGUSER = $PgUser

    # --- Is the copy whole? ---
    if (-not (Test-Path -LiteralPath $Attachments -PathType Container)) {
        Stop-WithError "Folderul fișierelor atașate, $Attachments, nu există; dați-l pe cel corect cu -Attachments sau creați-l întâi."
    }
    if (-not (Test-Path -LiteralPath $Copy -PathType Container)) { Stop-WithError "Folderul $Copy nu există sau nu poate fi citit." }
    $Copy = (Get-Item -LiteralPath $Copy).FullName
    $copyName = Split-Path $Copy -Leaf
    if ($copyName -like '*.partial') { Stop-WithError 'Copia aceasta nu a fost terminată; alegeți alta.' }
    foreach ($file in 'database.dump', 'files.txt', 'backup.json') {
        if (-not (Test-Path -LiteralPath (Join-Path $Copy $file) -PathType Leaf)) {
            Stop-WithError "În $Copy lipsește $file; nu este o copie Taskel întreagă."
        }
    }
    $dump = Join-Path $Copy 'database.dump'
    $filesFolder = Join-Path (Split-Path $Copy -Parent) 'files'
    Write-Host "Verific copia $copyName..."
    $nowhere = if ($env:OS -eq 'Windows_NT') { 'NUL' } else { '/dev/null' }
    Invoke-Pg 'pg_restore' @("--file=$nowhere", $dump)
    $files = @(Get-Content -LiteralPath (Join-Path $Copy 'files.txt') | Where-Object { $_ })
    foreach ($file in $files) {
        if ($file -notmatch '^[0-9a-fA-F]{32}$') { Stop-WithError "files.txt conține un nume neașteptat: $file" }
        if (-not (Test-Path -LiteralPath (Join-Path $filesFolder $file) -PathType Leaf)) {
            Stop-WithError "Lipsește fișierul $file din $filesFolder; alegeți altă copie."
        }
    }
    Write-Host "Copia este întreagă. Fișiere atașate: $($files.Count)."

    if (-not $env:PGPASSWORD) {
        $secret = Read-Host "Parola contului PostgreSQL $PgUser" -AsSecureString
        $env:PGPASSWORD = (New-Object System.Net.NetworkCredential('', $secret)).Password
        $askedPassword = $true
    }
    if ("$(Invoke-Sql "SELECT count(*) FROM pg_roles WHERE rolname = '$Owner'")".Trim() -ne '1') {
        Stop-WithError "Contul PostgreSQL $Owner nu există; creați-l întâi (vezi ghidul de instalare)."
    }
    $exists = "$(Invoke-Sql "SELECT count(*) FROM pg_database WHERE datname = '$Database'")".Trim() -ne '0'

    $stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
    $new = "${Database}_nou_$stamp"
    $old = "${Database}_inainte_$stamp"

    Write-Host ''
    Write-Host "Datele din Taskel se înlocuiesc cu cele din copia $copyName."
    Write-Host 'Ce s-a lucrat după acea copie nu va mai apărea în aplicație.'
    if ($exists) { Write-Host "Baza de acum se păstrează cu numele $old." }
    if (-not $Yes -and (Read-Host 'Scrieți DA ca să continuați') -cne 'DA') { Stop-WithError 'Oprit la cerere.' }

    # --- Restore beside, then change places ---
    if ($AppPool) { Import-Module WebAdministration }
    Write-Host 'Restaurez baza de date...'
    Invoke-Sql "CREATE DATABASE ""$new"" OWNER ""$Owner"" TEMPLATE template0"
    $created = $true
    Invoke-Pg 'pg_restore' @('--exit-on-error', '--no-owner', "--role=$Owner", '-d', $new, $dump)

    if ($AppPool -and (Get-WebAppPoolState -Name $AppPool).Value -ne 'Stopped') {
        Write-Host "Opresc grupul de aplicații $AppPool..."
        $stopped = $true
        Stop-WebAppPool -Name $AppPool
        # It returns before the application has ended.
        for ($i = 0; $i -lt 60 -and (Get-WebAppPoolState -Name $AppPool).Value -ne 'Stopped'; $i++) { Start-Sleep -Seconds 1 }
    }

    Write-Host 'Copiez fișierele...'
    foreach ($file in $files) {
        # Under another name until it is whole. A file never changes, so one with the same size is the same.
        $source = Get-Item -LiteralPath (Join-Path $filesFolder $file)
        $target = Join-Path $Attachments $file
        if (-not (Test-Path -LiteralPath $target) -or (Get-Item -LiteralPath $target).Length -ne $source.Length) {
            Copy-Item -LiteralPath $source.FullName -Destination "$target.partial" -Force
            Move-Item -LiteralPath "$target.partial" -Destination $target -Force
        }
    }

    if ($exists) {
        try { Invoke-Sql "ALTER DATABASE ""$Database"" RENAME TO ""$old""" }
        catch { Stop-WithError 'Baza de date este încă folosită; opriți Taskel și încercați din nou.' }
        $moved = $true
    }
    try { Invoke-Sql "ALTER DATABASE ""$new"" RENAME TO ""$Database""" }
    catch { Stop-WithError 'Baza restaurată nu a putut lua locul celei vechi.' }
    $switched = $true

    Write-Host ''
    Write-Host "Gata: Taskel are datele din copia $copyName."
    if ($exists) {
        Write-Host 'După ce verificați aplicația, puteți șterge baza veche:'
        Write-Host "  & ""$(Join-Path $bin 'dropdb')"" -h $PgHost -p $PgPort -U $PgUser $old"
    }
}
catch {
    $code = 1
    Write-Host "EROARE: $($_.Exception.Message)" -ForegroundColor Red
    if (-not $switched) {
        Write-Host 'Restaurarea nu s-a făcut; datele din Taskel au rămas cum erau.'
        if ($moved) {
            try { Invoke-Sql "ALTER DATABASE ""$old"" RENAME TO ""$Database""" }
            catch { Write-Host "Baza de date a rămas cu numele $old; redenumiți-o în $Database." -ForegroundColor Red }
        }
        if ($created) { try { Invoke-Sql "DROP DATABASE IF EXISTS ""$new""" } catch { Write-Host "Baza $new a rămas; o puteți șterge." } }
    }
}
finally {
    if ($stopped) {
        Write-Host "Pornesc grupul de aplicații $AppPool..."
        try { Start-WebAppPool -Name $AppPool }
        catch { $code = 1; Write-Host "Nu a pornit: $($_.Exception.Message)" -ForegroundColor Red }
    }
    if ($askedPassword) { Remove-Item Env:PGPASSWORD }
    foreach ($name in $variables) { [Environment]::SetEnvironmentVariable($name, $before[$name]) }
}
exit $code
